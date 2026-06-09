using BtKma.Core.Mic;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace BtKma.Windows.Platform;

/// <summary>
/// Captures the PC microphone via WASAPI (NAudio) and emits fixed-size mono 16-bit PCM frames
/// for the Mic Share module (FUNCTION-SPEC.md §4). Resamples/rebuffers the device stream into
/// the requested frame size.
/// </summary>
public sealed class WasapiMicCapture : IMicCapture, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private WasapiCapture? _capture;
    private string? _deviceId;
    private int _sampleRate = 16000;
    private int _frameSamples = 320;
    private readonly List<short> _accum = new();
    private float _level;

    public event EventHandler<short[]>? FrameCaptured;

    public void Start(int sampleRate, int frameSamples)
    {
        _sampleRate = sampleRate;
        _frameSamples = frameSamples;

        var device = _deviceId is not null
            ? _enumerator.GetDevice(_deviceId)
            : _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);

        _capture = new WasapiCapture(device)
        {
            WaveFormat = new WaveFormat(sampleRate, 16, 1),
        };
        _capture.DataAvailable += OnData;
        _capture.StartRecording();
    }

    public void Stop()
    {
        if (_capture is null) return;
        _capture.DataAvailable -= OnData;
        _capture.StopRecording();
        _capture.Dispose();
        _capture = null;
        _accum.Clear();
    }

    public void SetDevice(string deviceId)
    {
        _deviceId = deviceId;
        if (_capture is not null) { Stop(); Start(_sampleRate, _frameSamples); }
    }

    public IReadOnlyList<(string Id, string Name)> GetMicDevices()
    {
        var list = new List<(string, string)>();
        foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
            list.Add((d.ID, d.FriendlyName));
        return list;
    }

    public float GetLevel() => _level;

    private void OnData(object? sender, WaveInEventArgs e)
    {
        // Incoming is 16-bit mono PCM; slice into frame-sized chunks.
        int sampleCount = e.BytesRecorded / 2;
        double sumSq = 0;
        for (int i = 0; i < sampleCount; i++)
        {
            short s = BitConverter.ToInt16(e.Buffer, i * 2);
            _accum.Add(s);
            sumSq += (double)s * s;
        }
        if (sampleCount > 0)
            _level = (float)(Math.Sqrt(sumSq / sampleCount) / short.MaxValue);

        while (_accum.Count >= _frameSamples)
        {
            var frame = _accum.GetRange(0, _frameSamples).ToArray();
            _accum.RemoveRange(0, _frameSamples);
            FrameCaptured?.Invoke(this, frame);
        }
    }

    public void Dispose()
    {
        Stop();
        _enumerator.Dispose();
    }
}
