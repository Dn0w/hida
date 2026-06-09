using BtKma.Core.Mic;
using Concentus;
using Concentus.Enums;

namespace BtKma.Windows.Platform;

/// <summary>
/// Opus encoder for the mic stream (FUNCTION-SPEC.md §4 — "recommended for quality") using the
/// managed Concentus library, so no native libopus is required. Mono, 16 kHz, 20 ms frames.
/// </summary>
public sealed class OpusAudioEncoder : IAudioEncoder
{
    private readonly IOpusEncoder _encoder;
    private readonly byte[] _out = new byte[4000];

    public OpusAudioEncoder(int sampleRate = 16000, int frameSize = 320, int bitrate = 32000)
    {
        FrameSize = frameSize;
        _encoder = OpusCodecFactory.CreateEncoder(sampleRate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
        _encoder.Bitrate = bitrate;
    }

    /// <summary>Dynamic RTP payload type for Opus (RFC 7587 uses a dynamic PT; 96 by convention).</summary>
    public byte PayloadType => 96;

    public int FrameSize { get; }

    public byte[] Encode(ReadOnlySpan<short> pcmFrame)
    {
        int len = _encoder.Encode(pcmFrame, pcmFrame.Length, _out, _out.Length);
        return _out.AsSpan(0, len).ToArray();
    }
}
