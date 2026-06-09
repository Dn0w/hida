using BtKma.Core.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace BtKma.Windows.Platform;

/// <summary>
/// Renders decoded A2DP PCM to a Windows output device via WASAPI shared mode (NAudio)
/// (FUNCTION-SPEC.md §9). A buffered provider absorbs jitter; concurrent device streams in
/// Mix mode are summed by the shared buffer.
/// </summary>
public sealed class WasapiAudioSink : IAudioSink, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private WasapiOut? _output;
    private BufferedWaveProvider? _buffer;
    private string? _deviceId;
    private int _sampleRate = 48000;
    private int _channels = 2;

    public void Start(int sampleRate, int channels)
    {
        _sampleRate = sampleRate;
        _channels = channels;
        StartOutput();
    }

    public void Stop()
    {
        _output?.Stop();
        _output?.Dispose();
        _output = null;
        _buffer = null;
    }

    public void SetOutputDevice(string deviceId)
    {
        _deviceId = deviceId;
        if (_output is not null) { Stop(); StartOutput(); } // restart on the new device
    }

    public void Write(PcmBuffer buffer)
    {
        if (_buffer is null) return;
        var bytes = new byte[buffer.Samples.Length * 2];
        Buffer.BlockCopy(buffer.Samples, 0, bytes, 0, bytes.Length);
        // Drop if the buffer is backed up to bound latency.
        if (_buffer.BufferedDuration.TotalMilliseconds < 200)
            _buffer.AddSamples(bytes, 0, bytes.Length);
    }

    public IReadOnlyList<AudioDeviceInfo> GetOutputDevices()
    {
        var list = new List<AudioDeviceInfo>();
        foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            list.Add(new AudioDeviceInfo(d.ID, d.FriendlyName, false, true));
        return list;
    }

    private void StartOutput()
    {
        var device = _deviceId is not null
            ? _enumerator.GetDevice(_deviceId)
            : _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

        _buffer = new BufferedWaveProvider(new WaveFormat(_sampleRate, 16, _channels))
        {
            DiscardOnBufferOverflow = true,
            BufferDuration = TimeSpan.FromMilliseconds(500),
        };
        _output = new WasapiOut(device, AudioClientShareMode.Shared, true, 50);
        _output.Init(_buffer);
        _output.Play();
    }

    public void Dispose()
    {
        Stop();
        _enumerator.Dispose();
    }
}
