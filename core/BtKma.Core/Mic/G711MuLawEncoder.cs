namespace BtKma.Core.Mic;

/// <summary>
/// G.711 μ-law encoder (FUNCTION-SPEC.md §4 — "maximum compatibility"). Pure managed code,
/// fully testable. Uses the canonical CCITT/Sun segment-search algorithm, so silence encodes
/// to 0xFF as expected by μ-law decoders.
/// </summary>
public sealed class G711MuLawEncoder : IAudioEncoder
{
    private const int Bias = 0x84;   // 132
    private const int Clip = 32635;

    // Segment end points for the μ-law companding curve.
    private static readonly int[] SegEnd = { 0xFF, 0x1FF, 0x3FF, 0x7FF, 0xFFF, 0x1FFF, 0x3FFF, 0x7FFF };

    /// <summary>RTP payload type 0 = PCMU (G.711 μ-law), per RFC 3551.</summary>
    public byte PayloadType => 0;

    public int FrameSize { get; }

    public G711MuLawEncoder(int frameSize = 160) => FrameSize = frameSize;

    public byte[] Encode(ReadOnlySpan<short> pcmFrame)
    {
        var outBytes = new byte[pcmFrame.Length];
        for (int i = 0; i < pcmFrame.Length; i++)
            outBytes[i] = EncodeSample(pcmFrame[i]);
        return outBytes;
    }

    /// <summary>Encodes a single 16-bit sample to μ-law (canonical algorithm).</summary>
    public static byte EncodeSample(short pcm)
    {
        int sign = (pcm >> 8) & 0x80;
        int sample = sign != 0 ? -pcm : pcm;
        if (sample > Clip) sample = Clip;
        sample += Bias;

        int segment = FindSegment(sample);
        // If out of range (shouldn't happen after clipping), return max magnitude.
        if (segment >= 8) return (byte)(0x7F ^ (sign != 0 ? 0x80 : 0x00));

        int mantissa = (sample >> (segment + 3)) & 0x0F;
        int muLaw = (segment << 4) | mantissa;
        return (byte)(~(sign | muLaw));
    }

    private static int FindSegment(int value)
    {
        for (int i = 0; i < SegEnd.Length; i++)
            if (value <= SegEnd[i]) return i;
        return SegEnd.Length;
    }
}
