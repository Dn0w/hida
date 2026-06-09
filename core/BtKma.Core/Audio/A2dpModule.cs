using BtKma.Core.Mic;

namespace BtKma.Core.Audio;

/// <summary>Live stats for an A2DP stream (FUNCTION-SPEC.md §3).</summary>
public readonly record struct StreamStats(
    string Codec, int SampleRate, int Channels, long PacketsReceived, long PacketsLost);

/// <summary>
/// A2DP Sink module (FUNCTION-SPEC.md §3): makes the PC appear as Bluetooth headphones.
/// Drives AVDTP signaling as the SINK (responds to a source's configure/open/start), decodes
/// inbound SBC media via <see cref="ISbcDecoder"/>, and routes PCM to the <see cref="AudioRouter"/>.
/// Transport + decode are platform/native; the orchestration here is platform-agnostic.
/// </summary>
public sealed class A2dpModule : IDisposable
{
    private readonly IA2dpTransport _transport;
    private readonly ISbcDecoder _decoder;
    private readonly AudioRouter _router;
    private readonly Func<string, Guid?> _resolveDevice;

    private sealed class Stream
    {
        public Guid DeviceId;
        public string BdAddr = "";
        public CodecConfig Config = CodecConfig.SbcDefault;
        public bool Streaming;
        public long PacketsReceived;
        public ushort LastSeq;
        public bool HaveSeq;
        public long PacketsLost;
    }

    private readonly Dictionary<int, Stream> _streams = new();

    /// <param name="resolveDevice">Maps a source BD_ADDR to a known device id (from DeviceManager).</param>
    public A2dpModule(IA2dpTransport transport, ISbcDecoder decoder, AudioRouter router,
        Func<string, Guid?> resolveDevice)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _decoder = decoder ?? throw new ArgumentNullException(nameof(decoder));
        _router = router ?? throw new ArgumentNullException(nameof(router));
        _resolveDevice = resolveDevice ?? throw new ArgumentNullException(nameof(resolveDevice));
    }

    public event EventHandler<Guid>? StreamStarted;
    public event EventHandler<Guid>? StreamSuspended;

    public void Start()
    {
        _transport.AvdtpConnected += OnConnected;
        _transport.AvdtpDisconnected += OnDisconnected;
        _transport.SignalReceived += OnSignal;
        _transport.MediaReceived += OnMedia;
        _transport.RegisterSdp();
        _transport.Start();
    }

    public void Stop()
    {
        _transport.AvdtpConnected -= OnConnected;
        _transport.AvdtpDisconnected -= OnDisconnected;
        _transport.SignalReceived -= OnSignal;
        _transport.MediaReceived -= OnMedia;
        _transport.Stop();
        _streams.Clear();
    }

    /// <summary>Sends AVDTP SUSPEND to a device's source (quick-switch away). Target &lt; 100ms.</summary>
    public void SuspendStream(Guid deviceId)
    {
        if (TryFind(deviceId, out var handle, out var s) && s.Streaming)
        {
            _transport.SendSignal(handle, AvdtpMessage.Command(NextLabel(), AvdtpSignal.Suspend));
            s.Streaming = false;
            StreamSuspended?.Invoke(this, deviceId);
        }
    }

    /// <summary>Sends AVDTP START to a device's source (quick-switch to). Target &lt; 200ms.</summary>
    public void ResumeStream(Guid deviceId)
    {
        if (TryFind(deviceId, out var handle, out var s) && !s.Streaming)
        {
            _transport.SendSignal(handle, AvdtpMessage.Command(NextLabel(), AvdtpSignal.Start));
            s.Streaming = true;
            StreamStarted?.Invoke(this, deviceId);
        }
    }

    public StreamStats? GetStreamStats(Guid deviceId) =>
        TryFind(deviceId, out _, out var s)
            ? new StreamStats(s.Config.Codec, s.Config.SampleRate, s.Config.Channels, s.PacketsReceived, s.PacketsLost)
            : null;

    private void OnConnected(object? sender, (int Handle, string BdAddr) e)
    {
        var deviceId = _resolveDevice(e.BdAddr);
        _streams[e.Handle] = new Stream
        {
            DeviceId = deviceId ?? Guid.Empty,
            BdAddr = e.BdAddr,
        };
    }

    private void OnDisconnected(object? sender, int handle) => _streams.Remove(handle);

    private void OnSignal(object? sender, (int Handle, AvdtpMessage Message) e)
    {
        if (!_streams.TryGetValue(e.Handle, out var s)) return;
        var msg = e.Message;
        if (msg.MessageType != AvdtpMessageType.Command) return; // we only respond to commands here

        switch (msg.Signal)
        {
            case AvdtpSignal.SetConfiguration:
            case AvdtpSignal.Reconfigure:
                s.Config = NegotiateCodec(msg.Payload);
                _decoder.Configure(s.Config);
                _transport.SendSignal(e.Handle, msg.AcceptResponse());
                break;

            case AvdtpSignal.Open:
                _transport.SendSignal(e.Handle, msg.AcceptResponse());
                break;

            case AvdtpSignal.Start:
                s.Streaming = true;
                _transport.SendSignal(e.Handle, msg.AcceptResponse());
                StreamStarted?.Invoke(this, s.DeviceId);
                break;

            case AvdtpSignal.Suspend:
                s.Streaming = false;
                _transport.SendSignal(e.Handle, msg.AcceptResponse());
                StreamSuspended?.Invoke(this, s.DeviceId);
                break;

            case AvdtpSignal.Close:
            case AvdtpSignal.Abort:
                s.Streaming = false;
                _transport.SendSignal(e.Handle, msg.AcceptResponse());
                break;

            default:
                // Discover/GetCapabilities/etc. are answered by the transport's SDP/caps layer.
                _transport.SendSignal(e.Handle, msg.AcceptResponse());
                break;
        }
    }

    private void OnMedia(object? sender, (int Handle, byte[] MediaPacket) e)
    {
        if (!_streams.TryGetValue(e.Handle, out var s) || !s.Streaming) return;
        if (!RtpPacketizer.TryParse(e.MediaPacket, out var rtp)) return;

        // Track simple sequence-gap loss stats.
        if (s.HaveSeq)
        {
            ushort expected = (ushort)(s.LastSeq + 1);
            if (rtp.SequenceNumber != expected)
                s.PacketsLost += (ushort)(rtp.SequenceNumber - expected);
        }
        s.LastSeq = rtp.SequenceNumber;
        s.HaveSeq = true;
        s.PacketsReceived++;

        if (_decoder.TryDecode(rtp.Payload, out var pcm))
            _router.EnqueueBuffer(s.DeviceId, pcm);
    }

    /// <summary>Selects a codec from the source's capabilities. SBC only in v1 (AAC future).</summary>
    public static CodecConfig NegotiateCodec(byte[] capabilities) => CodecConfig.SbcDefault;

    private bool TryFind(Guid deviceId, out int handle, out Stream stream)
    {
        foreach (var kv in _streams)
        {
            if (kv.Value.DeviceId == deviceId)
            {
                handle = kv.Key;
                stream = kv.Value;
                return true;
            }
        }
        handle = -1;
        stream = null!;
        return false;
    }

    private byte _label;
    private byte NextLabel() => _label = (byte)((_label + 1) & 0x0F);

    public void Dispose() => Stop();
}
