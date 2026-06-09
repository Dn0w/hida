namespace BtKma.Core.Audio;

/// <summary>AVDTP signal identifiers (AVDTP 1.3 §8.5).</summary>
public enum AvdtpSignal : byte
{
    Discover = 0x01,
    GetCapabilities = 0x02,
    SetConfiguration = 0x03,
    GetConfiguration = 0x04,
    Reconfigure = 0x05,
    Open = 0x06,
    Start = 0x07,
    Close = 0x08,
    Suspend = 0x09,
    Abort = 0x0A,
    SecurityControl = 0x0B,
    GetAllCapabilities = 0x0C,
    DelayReport = 0x0D,
}

/// <summary>AVDTP message type (2-bit field).</summary>
public enum AvdtpMessageType : byte
{
    Command = 0x00,
    GeneralReject = 0x01,
    ResponseAccept = 0x02,
    ResponseReject = 0x03,
}

/// <summary>
/// A single-packet AVDTP signaling message (AVDTP 1.3 §8.4). Encodes/decodes the 2-byte
/// header (transaction label + packet type + message type, then signal id) plus payload.
/// Pure/testable — the platform L2CAP transport moves the bytes. Fragmentation (multi-packet
/// signaling) is not handled here; A2DP SBC signaling fits in single packets in practice.
/// </summary>
public readonly record struct AvdtpMessage(
    byte TransactionLabel, AvdtpMessageType MessageType, AvdtpSignal Signal, byte[] Payload)
{
    private const byte SinglePacket = 0x00; // packet type bits (1..0 of nibble) = 00

    /// <summary>Serializes to the on-wire AVDTP signaling form.</summary>
    public byte[] Encode()
    {
        var payload = Payload ?? Array.Empty<byte>();
        var buf = new byte[2 + payload.Length];
        // byte0: label(7..4) | packetType(3..2)=single | messageType(1..0)
        buf[0] = (byte)(((TransactionLabel & 0x0F) << 4) | (SinglePacket << 2) | ((byte)MessageType & 0x03));
        buf[1] = (byte)((byte)Signal & 0x3F);
        payload.CopyTo(buf, 2);
        return buf;
    }

    /// <summary>Parses a single-packet AVDTP signaling message. False if malformed/fragmented.</summary>
    public static bool TryParse(ReadOnlySpan<byte> data, out AvdtpMessage message)
    {
        message = default;
        if (data.Length < 2) return false;

        int packetType = (data[0] >> 2) & 0x03;
        if (packetType != SinglePacket) return false; // only single-packet supported

        message = new AvdtpMessage(
            TransactionLabel: (byte)(data[0] >> 4),
            MessageType: (AvdtpMessageType)(data[0] & 0x03),
            Signal: (AvdtpSignal)(data[1] & 0x3F),
            Payload: data.Slice(2).ToArray());
        return true;
    }

    /// <summary>Builds a command for a signal with optional payload.</summary>
    public static AvdtpMessage Command(byte label, AvdtpSignal signal, byte[]? payload = null) =>
        new(label, AvdtpMessageType.Command, signal, payload ?? Array.Empty<byte>());

    /// <summary>Builds an accept response mirroring a command's label + signal.</summary>
    public AvdtpMessage AcceptResponse(byte[]? payload = null) =>
        new(TransactionLabel, AvdtpMessageType.ResponseAccept, Signal, payload ?? Array.Empty<byte>());

    /// <summary>Builds a reject response with an error code.</summary>
    public AvdtpMessage RejectResponse(byte errorCode) =>
        new(TransactionLabel, AvdtpMessageType.ResponseReject, Signal, new[] { errorCode });
}
