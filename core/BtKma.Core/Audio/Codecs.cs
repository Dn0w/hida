namespace BtKma.Core.Audio;

/// <summary>Negotiated audio codec configuration for an A2DP stream (FUNCTION-SPEC.md §3).</summary>
public readonly record struct CodecConfig(
    string Codec, int SampleRate, int Channels, int Bitpool)
{
    public static readonly CodecConfig SbcDefault = new("SBC", 44100, 2, 53);
}

/// <summary>
/// Platform/native abstraction for SBC decoding (libsbc). Converts an A2DP media payload
/// (SBC frames, RTP header already stripped) into interleaved PCM.
/// </summary>
public interface ISbcDecoder
{
    /// <summary>Configures the decoder for a negotiated stream.</summary>
    void Configure(CodecConfig config);

    /// <summary>Decodes one media payload's SBC frames to PCM. False if the payload can't be decoded.</summary>
    bool TryDecode(ReadOnlySpan<byte> sbcMediaPayload, out PcmBuffer pcm);
}

/// <summary>
/// Platform abstraction for the A2DP/AVDTP transport over L2CAP (Win32 AF_BTH / IOBluetooth).
/// The core <see cref="A2dpModule"/> drives signaling through this and receives media packets.
/// </summary>
public interface IA2dpTransport
{
    void Start();
    void Stop();

    /// <summary>Registers the A2DP Sink + AVRCP SDP records.</summary>
    void RegisterSdp();

    /// <summary>Sends an AVDTP signaling message to a connected source.</summary>
    void SendSignal(int handle, AvdtpMessage message);

    /// <summary>Fired when a source opens an AVDTP signaling connection (handle + BD_ADDR).</summary>
    event EventHandler<(int Handle, string BdAddr)> AvdtpConnected;

    /// <summary>Fired when a source disconnects.</summary>
    event EventHandler<int> AvdtpDisconnected;

    /// <summary>Fired with an inbound AVDTP signaling message.</summary>
    event EventHandler<(int Handle, AvdtpMessage Message)> SignalReceived;

    /// <summary>Fired with an inbound media packet (full RTP-framed SBC payload).</summary>
    event EventHandler<(int Handle, byte[] MediaPacket)> MediaReceived;
}
