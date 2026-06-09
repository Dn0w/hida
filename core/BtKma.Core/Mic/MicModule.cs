namespace BtKma.Core.Mic;

/// <summary>A UDP destination for the mic RTP stream.</summary>
public readonly record struct UdpEndpoint(string Host, int Port);

/// <summary>Encoder abstraction for the mic stream. G.711 is implemented in-core; Opus is platform.</summary>
public interface IAudioEncoder
{
    /// <summary>RTP payload type for this codec.</summary>
    byte PayloadType { get; }

    /// <summary>Samples per encoded frame (per channel).</summary>
    int FrameSize { get; }

    /// <summary>Encodes one PCM frame (interleaved, but mic is mono) to codec bytes.</summary>
    byte[] Encode(ReadOnlySpan<short> pcmFrame);
}

/// <summary>Platform mic capture (WASAPI / CoreAudio). Emits fixed-size mono PCM frames.</summary>
public interface IMicCapture
{
    void Start(int sampleRate, int frameSamples);
    void Stop();
    void SetDevice(string deviceId);
    IReadOnlyList<(string Id, string Name)> GetMicDevices();
    float GetLevel();
    event EventHandler<short[]> FrameCaptured;
}

/// <summary>Platform UDP transport for sending RTP mic packets.</summary>
public interface IMicTransport
{
    void Open(int localPort);
    void Close();
    void Send(UdpEndpoint endpoint, byte[] data);
}

/// <summary>
/// Captures the PC mic and streams it to paired devices as RTP/UDP (FUNCTION-SPEC.md §4).
/// Operates concurrently with A2DP (full duplex). Capture/encode/transport are injected;
/// gain, codec selection, RTP sequencing and the broadcast/active routing live here.
/// </summary>
public sealed class MicModule : IDisposable
{
    private const int SampleRate = 16000;
    private const int FrameMs = 20;
    private const int FrameSamples = SampleRate * FrameMs / 1000; // 320

    private readonly IMicCapture _capture;
    private readonly IMicTransport _transport;
    private readonly Func<MicCodec, IAudioEncoder> _encoderFactory;

    private readonly Dictionary<Guid, UdpEndpoint> _devices = new();
    private IAudioEncoder _encoder;
    private RtpPacketizer _rtp;
    private uint _timestamp;
    private float _gain = 1.0f;
    private bool _started;
    private int _port = 5004;

    private Guid? _activeDevice;
    private bool _followActive;

    public MicModule(IMicCapture capture, IMicTransport transport,
        Func<MicCodec, IAudioEncoder> encoderFactory, MicCodec codec = MicCodec.Opus)
    {
        _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _encoderFactory = encoderFactory ?? throw new ArgumentNullException(nameof(encoderFactory));
        _encoder = _encoderFactory(codec);
        _rtp = new RtpPacketizer(_encoder.PayloadType, ssrc: (uint)Random.Shared.Next());
    }

    public void Start()
    {
        if (_started) return;
        _capture.FrameCaptured += OnFrame;
        _transport.Open(_port);
        _capture.Start(SampleRate, FrameSamples);
        _started = true;
    }

    public void Stop()
    {
        if (!_started) return;
        _capture.FrameCaptured -= OnFrame;
        _capture.Stop();
        _transport.Close();
        _started = false;
    }

    public void SetPort(int port) => _port = port;
    public void SetMicDevice(string deviceId) => _capture.SetDevice(deviceId);
    public void SetGain(float level) => _gain = Math.Clamp(level, 0f, 2f);
    public float GetMicLevel() => _capture.GetLevel();
    public IReadOnlyList<(string Id, string Name)> GetMicDevices() => _capture.GetMicDevices();

    /// <summary>Estimated end-to-end latency: capture frame + ~network RTT estimate.</summary>
    public int GetLatency() => FrameMs + 10;

    public void SetCodec(MicCodec codec)
    {
        _encoder = _encoderFactory(codec);
        _rtp = new RtpPacketizer(_encoder.PayloadType, ssrc: (uint)Random.Shared.Next(), _rtp.NextSequence);
    }

    /// <summary>Adds a device to the mic broadcast list with its UDP endpoint.</summary>
    public void EnableDevice(Guid deviceId, UdpEndpoint endpoint) => _devices[deviceId] = endpoint;

    public void DisableDevice(Guid deviceId) => _devices.Remove(deviceId);

    /// <summary>When following active device, only the active device receives the stream.</summary>
    public void SetActiveDevice(Guid deviceId) => _activeDevice = deviceId;
    public void SetFollowActiveDevice(bool follow) => _followActive = follow;

    /// <summary>True if the stream goes to all enabled devices (not just the active one).</summary>
    public bool BroadcastEnabled() => !_followActive;

    private void OnFrame(object? sender, short[] frame)
    {
        var processed = _gain == 1.0f ? frame : ApplyGain(frame, _gain);
        var encoded = _encoder.Encode(processed);
        var packet = _rtp.Packetize(encoded, _timestamp);
        _timestamp += (uint)FrameSamples;

        foreach (var (deviceId, endpoint) in _devices)
        {
            if (_followActive && _activeDevice != deviceId) continue;
            _transport.Send(endpoint, packet);
        }
    }

    /// <summary>Applies software gain to a PCM frame (clamped). Pure/testable.</summary>
    public static short[] ApplyGain(ReadOnlySpan<short> pcm, float gain)
    {
        var dst = new short[pcm.Length];
        for (int i = 0; i < pcm.Length; i++)
            dst[i] = (short)Math.Clamp((int)MathF.Round(pcm[i] * gain), short.MinValue, short.MaxValue);
        return dst;
    }

    public void Dispose() => Stop();
}
