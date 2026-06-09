using System.Diagnostics;
using BtKma.Core.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace BtKma.Windows.Platform;

/// <summary>A detected virtual audio driver usable as a mic bridge target.</summary>
public readonly record struct VirtualAudioDriver(string Id, string Name, int Priority);

/// <summary>
/// Bridges PCM (e.g. a phone's mic received over RTP) into a Windows virtual audio input device
/// so the PC presents it as a standard microphone to any app (FUNCTION-SPEC.md §10). Windows-only.
/// Detection is real; routing writes PCM into the virtual device's render endpoint via WASAPI.
/// </summary>
public sealed class VirtualMicBridge : IDisposable
{
    private const string DownloadUrl = "https://vb-audio.com/Cable/";

    private readonly MMDeviceEnumerator _enumerator = new();
    private WasapiOut? _out;
    private BufferedWaveProvider? _buffer;

    public event EventHandler? DriverNotFound;

    /// <summary>Scans render endpoints for known virtual-cable drivers.</summary>
    public IReadOnlyList<VirtualAudioDriver> DetectInstalledDrivers()
    {
        var found = new List<VirtualAudioDriver>();
        foreach (var d in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            var name = d.FriendlyName;
            int priority = name.Contains("CABLE", StringComparison.OrdinalIgnoreCase) ? 0
                : name.Contains("Voicemeeter", StringComparison.OrdinalIgnoreCase) ? 1
                : name.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ? 2
                : -1;
            if (priority >= 0)
                found.Add(new VirtualAudioDriver(d.ID, name, priority));
        }
        return found;
    }

    /// <summary>Best available virtual driver (VB-Audio &gt; Voicemeeter &gt; other), or null.</summary>
    public VirtualAudioDriver? GetRecommendedDriver()
    {
        var drivers = DetectInstalledDrivers().OrderBy(d => d.Priority).ToList();
        if (drivers.Count == 0)
        {
            DriverNotFound?.Invoke(this, EventArgs.Empty);
            return null;
        }
        return drivers[0];
    }

    /// <summary>Begins routing PCM into the given virtual device's render endpoint.</summary>
    public void StartRoute(string driverId, int sampleRate = 16000, int channels = 1)
    {
        Unroute();
        var device = _enumerator.GetDevice(driverId);
        _buffer = new BufferedWaveProvider(new WaveFormat(sampleRate, 16, channels))
        {
            DiscardOnBufferOverflow = true,
        };
        _out = new WasapiOut(device, AudioClientShareMode.Shared, true, 50);
        _out.Init(_buffer);
        _out.Play();
    }

    /// <summary>Feeds decoded PCM (from a device's mic) into the virtual cable.</summary>
    public void Route(PcmBuffer pcm)
    {
        if (_buffer is null) return;
        var bytes = new byte[pcm.Samples.Length * 2];
        Buffer.BlockCopy(pcm.Samples, 0, bytes, 0, bytes.Length);
        _buffer.AddSamples(bytes, 0, bytes.Length);
    }

    public void Unroute()
    {
        _out?.Stop();
        _out?.Dispose();
        _out = null;
        _buffer = null;
    }

    public void OpenDriverDownloadPage() =>
        Process.Start(new ProcessStartInfo(DownloadUrl) { UseShellExecute = true });

    public void Dispose()
    {
        Unroute();
        _enumerator.Dispose();
    }
}
