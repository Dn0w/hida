using System.Buffers.Binary;

namespace BtKma.Core.Mic;

/// <summary>Mic-share encoding codec (FUNCTION-SPEC.md §4).</summary>
public enum MicCodec
{
    G711_ULAW,
    Opus,
}

/// <summary>A parsed RTP packet (RFC 3550) — header fields + payload.</summary>
public readonly record struct RtpPacket(
    byte PayloadType, ushort SequenceNumber, uint Timestamp, uint Ssrc, bool Marker, byte[] Payload);

/// <summary>
/// Builds and parses RTP packets for the mic stream (FUNCTION-SPEC.md §4). Pure/testable:
/// no sockets here — the platform transport sends the produced bytes over UDP.
/// </summary>
public sealed class RtpPacketizer
{
    public const int HeaderSize = 12;
    private const byte Version = 2;

    private readonly byte _payloadType;
    private readonly uint _ssrc;
    private ushort _sequence;

    public RtpPacketizer(byte payloadType, uint ssrc, ushort initialSequence = 0)
    {
        _payloadType = (byte)(payloadType & 0x7F);
        _ssrc = ssrc;
        _sequence = initialSequence;
    }

    /// <summary>Current sequence number (next packet uses this value, then increments).</summary>
    public ushort NextSequence => _sequence;

    /// <summary>Wraps a payload in an RTP packet with the next sequence number.</summary>
    public byte[] Packetize(ReadOnlySpan<byte> payload, uint timestamp, bool marker = false)
    {
        var packet = new byte[HeaderSize + payload.Length];
        packet[0] = Version << 6;                         // V=2, no padding/extension/CSRC
        packet[1] = (byte)((marker ? 0x80 : 0) | _payloadType);
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), _sequence);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(4), timestamp);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(8), _ssrc);
        payload.CopyTo(packet.AsSpan(HeaderSize));
        _sequence++;
        return packet;
    }

    /// <summary>Parses an RTP packet. Returns false if the buffer is too short or not RTP v2.</summary>
    public static bool TryParse(ReadOnlySpan<byte> data, out RtpPacket packet)
    {
        packet = default;
        if (data.Length < HeaderSize) return false;
        if ((data[0] >> 6) != Version) return false;

        int csrcCount = data[0] & 0x0F;
        int headerLen = HeaderSize + csrcCount * 4;
        if (data.Length < headerLen) return false;

        packet = new RtpPacket(
            PayloadType: (byte)(data[1] & 0x7F),
            SequenceNumber: BinaryPrimitives.ReadUInt16BigEndian(data.Slice(2)),
            Timestamp: BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4)),
            Ssrc: BinaryPrimitives.ReadUInt32BigEndian(data.Slice(8)),
            Marker: (data[1] & 0x80) != 0,
            Payload: data.Slice(headerLen).ToArray());
        return true;
    }
}
