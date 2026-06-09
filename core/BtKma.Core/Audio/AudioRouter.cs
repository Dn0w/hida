namespace BtKma.Core.Audio;

/// <summary>Interleaved 16-bit PCM audio.</summary>
public readonly record struct PcmBuffer(short[] Samples, int SampleRate, int Channels)
{
    public int FrameCount => Channels == 0 ? 0 : Samples.Length / Channels;
}

/// <summary>A system audio endpoint.</summary>
public readonly record struct AudioDeviceInfo(string Id, string Name, bool IsInput, bool IsOutput);

/// <summary>How decoded device streams are combined to the output (FUNCTION-SPEC.md §9).</summary>
public enum MixMode
{
    SingleSource,
    Mix,
}

/// <summary>
/// Platform abstraction for PCM rendering to an output device (WASAPI / CoreAudio).
/// </summary>
public interface IAudioSink
{
    void Start(int sampleRate, int channels);
    void Stop();
    void SetOutputDevice(string deviceId);

    /// <summary>Renders a buffer of already-gain-applied PCM. Implementations mix concurrent writes.</summary>
    void Write(PcmBuffer buffer);

    IReadOnlyList<AudioDeviceInfo> GetOutputDevices();
}

/// <summary>
/// Routes decoded A2DP PCM from devices to the output sink with per-device + master volume,
/// single-source gating, and mix mode (FUNCTION-SPEC.md §9). Gain math is pure/testable;
/// rendering is delegated to <see cref="IAudioSink"/>.
/// </summary>
public sealed class AudioRouter
{
    private readonly IAudioSink _sink;
    private readonly Dictionary<Guid, float> _volumes = new();
    private float _master = 1.0f;
    private MixMode _mode = MixMode.SingleSource;
    private Guid? _activeDevice;
    private bool _started;

    public AudioRouter(IAudioSink sink) => _sink = sink ?? throw new ArgumentNullException(nameof(sink));

    public MixMode MixMode => _mode;

    public void Init(int sampleRate = 48000, int channels = 2)
    {
        if (_started) return;
        _sink.Start(sampleRate, channels);
        _started = true;
    }

    public void Stop()
    {
        if (!_started) return;
        _sink.Stop();
        _started = false;
    }

    public void SetOutputDevice(string deviceId) => _sink.SetOutputDevice(deviceId);
    public void SetMixMode(MixMode mode) => _mode = mode;
    public void SetActiveDevice(Guid deviceId) => _activeDevice = deviceId;
    public void SetVolume(Guid deviceId, float level) => _volumes[deviceId] = Math.Clamp(level, 0f, 1f);
    public void SetMasterVolume(float level) => _master = Math.Clamp(level, 0f, 1f);
    public IReadOnlyList<AudioDeviceInfo> GetOutputDevices() => _sink.GetOutputDevices();

    /// <summary>
    /// Accepts decoded PCM for a device. In SingleSource mode only the active device is
    /// rendered; in Mix mode every device is rendered (the sink mixes). Per-device × master
    /// gain is applied before rendering.
    /// </summary>
    public void EnqueueBuffer(Guid deviceId, PcmBuffer buffer)
    {
        if (!_started) return;
        if (_mode == MixMode.SingleSource && _activeDevice != deviceId) return;

        float gain = EffectiveGain(deviceId);
        var outBuf = gain >= 0.999f ? buffer : ApplyGain(buffer, gain);
        _sink.Write(outBuf);
    }

    /// <summary>Combined per-device × master gain for a device.</summary>
    public float EffectiveGain(Guid deviceId) =>
        (_volumes.TryGetValue(deviceId, out var v) ? v : 1.0f) * _master;

    /// <summary>Returns a new buffer with each sample scaled by <paramref name="gain"/> (clamped).</summary>
    public static PcmBuffer ApplyGain(PcmBuffer buffer, float gain)
    {
        var src = buffer.Samples;
        var dst = new short[src.Length];
        for (int i = 0; i < src.Length; i++)
            dst[i] = (short)Math.Clamp((int)MathF.Round(src[i] * gain), short.MinValue, short.MaxValue);
        return buffer with { Samples = dst };
    }
}
