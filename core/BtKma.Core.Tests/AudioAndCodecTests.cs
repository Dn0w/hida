using BtKma.Core.Audio;
using BtKma.Core.Mic;
using Xunit;

namespace BtKma.Core.Tests;

public class AudioRouterTests
{
    private sealed class FakeSink : IAudioSink
    {
        public List<PcmBuffer> Written { get; } = new();
        public string? Device;
        public bool Started;
        public void Start(int sampleRate, int channels) => Started = true;
        public void Stop() => Started = false;
        public void SetOutputDevice(string deviceId) => Device = deviceId;
        public void Write(PcmBuffer buffer) => Written.Add(buffer);
        public IReadOnlyList<AudioDeviceInfo> GetOutputDevices() => Array.Empty<AudioDeviceInfo>();
    }

    private static PcmBuffer Buf(params short[] s) => new(s, 48000, 2);

    [Fact]
    public void SingleSource_OnlyActiveDeviceRendered()
    {
        var sink = new FakeSink();
        var r = new AudioRouter(sink);
        r.Init();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        r.SetMixMode(MixMode.SingleSource);
        r.SetActiveDevice(a);

        r.EnqueueBuffer(a, Buf(100, 100));
        r.EnqueueBuffer(b, Buf(200, 200)); // dropped

        Assert.Single(sink.Written);
    }

    [Fact]
    public void MixMode_AllDevicesRendered()
    {
        var sink = new FakeSink();
        var r = new AudioRouter(sink);
        r.Init();
        r.SetMixMode(MixMode.Mix);

        r.EnqueueBuffer(Guid.NewGuid(), Buf(1, 1));
        r.EnqueueBuffer(Guid.NewGuid(), Buf(2, 2));

        Assert.Equal(2, sink.Written.Count);
    }

    [Fact]
    public void PerDeviceAndMasterVolume_ScaleSamples()
    {
        var sink = new FakeSink();
        var r = new AudioRouter(sink);
        r.Init();
        var a = Guid.NewGuid();
        r.SetActiveDevice(a);
        r.SetVolume(a, 0.5f);
        r.SetMasterVolume(0.5f); // combined 0.25

        r.EnqueueBuffer(a, Buf(1000, -1000));

        Assert.Equal(new short[] { 250, -250 }, sink.Written.Single().Samples);
    }

    [Fact]
    public void ApplyGain_ClampsToInt16Range()
    {
        var outBuf = AudioRouter.ApplyGain(new PcmBuffer(new short[] { 30000, -30000 }, 48000, 2), 2.0f);
        Assert.Equal(short.MaxValue, outBuf.Samples[0]);
        Assert.Equal(short.MinValue, outBuf.Samples[1]);
    }
}

public class RtpTests
{
    [Fact]
    public void Packetize_ThenParse_RoundTrips()
    {
        var p = new RtpPacketizer(payloadType: 96, ssrc: 0xDEADBEEF, initialSequence: 7);
        var payload = new byte[] { 1, 2, 3, 4 };

        var packet = p.Packetize(payload, timestamp: 1000, marker: true);
        Assert.True(RtpPacketizer.TryParse(packet, out var parsed));

        Assert.Equal(96, parsed.PayloadType);
        Assert.Equal(7, parsed.SequenceNumber);
        Assert.Equal(1000u, parsed.Timestamp);
        Assert.Equal(0xDEADBEEFu, parsed.Ssrc);
        Assert.True(parsed.Marker);
        Assert.Equal(payload, parsed.Payload);
    }

    [Fact]
    public void SequenceNumber_Increments()
    {
        var p = new RtpPacketizer(96, 1);
        RtpPacketizer.TryParse(p.Packetize(Array.Empty<byte>(), 0), out var a);
        RtpPacketizer.TryParse(p.Packetize(Array.Empty<byte>(), 0), out var b);
        Assert.Equal((ushort)(a.SequenceNumber + 1), b.SequenceNumber);
    }

    [Fact]
    public void TryParse_TooShort_ReturnsFalse()
    {
        Assert.False(RtpPacketizer.TryParse(new byte[] { 0x80, 0x60 }, out _));
    }
}

public class AvdtpTests
{
    [Fact]
    public void Command_EncodeThenParse_RoundTrips()
    {
        var msg = AvdtpMessage.Command(label: 5, AvdtpSignal.SetConfiguration, new byte[] { 0xAA, 0xBB });

        Assert.True(AvdtpMessage.TryParse(msg.Encode(), out var parsed));
        Assert.Equal(5, parsed.TransactionLabel);
        Assert.Equal(AvdtpMessageType.Command, parsed.MessageType);
        Assert.Equal(AvdtpSignal.SetConfiguration, parsed.Signal);
        Assert.Equal(new byte[] { 0xAA, 0xBB }, parsed.Payload);
    }

    [Fact]
    public void AcceptResponse_PreservesLabelAndSignal()
    {
        var cmd = AvdtpMessage.Command(9, AvdtpSignal.Start);
        var resp = cmd.AcceptResponse();

        Assert.True(AvdtpMessage.TryParse(resp.Encode(), out var parsed));
        Assert.Equal(9, parsed.TransactionLabel);
        Assert.Equal(AvdtpMessageType.ResponseAccept, parsed.MessageType);
        Assert.Equal(AvdtpSignal.Start, parsed.Signal);
    }

    [Fact]
    public void RejectResponse_CarriesErrorCode()
    {
        var resp = AvdtpMessage.Command(1, AvdtpSignal.Open).RejectResponse(0x31);
        Assert.True(AvdtpMessage.TryParse(resp.Encode(), out var parsed));
        Assert.Equal(AvdtpMessageType.ResponseReject, parsed.MessageType);
        Assert.Equal(0x31, parsed.Payload[0]);
    }
}

public class G711Tests
{
    [Fact]
    public void Silence_EncodesToMuLawZeroByte()
    {
        // μ-law of 0 is 0xFF (all bits inverted).
        Assert.Equal(0xFF, G711MuLawEncoder.EncodeSample(0));
    }

    [Fact]
    public void Encode_ProducesOneBytePerSample()
    {
        var enc = new G711MuLawEncoder();
        var outBytes = enc.Encode(new short[] { 0, 1000, -1000, 32000 });
        Assert.Equal(4, outBytes.Length);
    }

    [Fact]
    public void PositiveAndNegative_DifferInSignBit()
    {
        byte pos = G711MuLawEncoder.EncodeSample(5000);
        byte neg = G711MuLawEncoder.EncodeSample(-5000);
        Assert.NotEqual(pos & 0x80, neg & 0x80);
    }
}
