using System.Runtime.InteropServices;
using BtKma.Core.Audio;

namespace BtKma.Windows.Platform;

/// <summary>
/// SBC decoder backed by the native bluez <c>libsbc</c> (FUNCTION-SPEC.md §3). The native
/// <c>sbc.dll</c> must be present alongside the app (build of git.kernel.org/.../sbc.git).
/// If the library is missing or a payload can't be decoded, <see cref="TryDecode"/> returns
/// false and the A2DP module simply drops that media packet — so the app still runs without
/// the codec, just with no audio output.
/// </summary>
/// <remarks>
/// This path is the one piece of the audio stack that genuinely cannot be exercised in this
/// dev environment: it needs the native codec binary plus a real A2DP source. Treat as
/// unverified until tested on hardware.
/// </remarks>
public sealed class NativeSbcDecoder : ISbcDecoder, IDisposable
{
    // sbc_struct is opaque; over-allocate to safely hold it across libsbc versions.
    private readonly byte[] _state = new byte[1024];
    private GCHandle _handle;
    private bool _initialized;
    private bool _available = true;
    private CodecConfig _config = CodecConfig.SbcDefault;

    public void Configure(CodecConfig config)
    {
        _config = config;
        EnsureInit();
    }

    public bool TryDecode(ReadOnlySpan<byte> sbcMediaPayload, out PcmBuffer pcm)
    {
        pcm = default;
        if (!_available || sbcMediaPayload.IsEmpty) return false;
        EnsureInit();
        if (!_initialized) return false;

        // The A2DP media payload starts with a 1-byte SBC header (frame count); skip it.
        int offset = sbcMediaPayload.Length > 0 ? 1 : 0;
        var input = sbcMediaPayload.Slice(Math.Min(offset, sbcMediaPayload.Length));
        var output = new byte[8192];

        try
        {
            unsafe
            {
                fixed (byte* state = _state)
                fixed (byte* inPtr = input)
                fixed (byte* outPtr = output)
                {
                    UIntPtr written;
                    long consumed = sbc_decode((IntPtr)state, (IntPtr)inPtr, (UIntPtr)input.Length,
                        (IntPtr)outPtr, (UIntPtr)output.Length, out written);
                    if (consumed <= 0 || (ulong)written == 0) return false;

                    int sampleCount = (int)((ulong)written / 2);
                    var samples = new short[sampleCount];
                    Buffer.BlockCopy(output, 0, samples, 0, sampleCount * 2);
                    pcm = new PcmBuffer(samples, _config.SampleRate, _config.Channels);
                    return true;
                }
            }
        }
        catch (DllNotFoundException)
        {
            _available = false; // libsbc not deployed — stop trying
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            _available = false;
            return false;
        }
    }

    private void EnsureInit()
    {
        if (_initialized || !_available) return;
        try
        {
            if (!_handle.IsAllocated)
                _handle = GCHandle.Alloc(_state, GCHandleType.Pinned);
            sbc_init(_handle.AddrOfPinnedObject(), 0);
            _initialized = true;
        }
        catch (DllNotFoundException) { _available = false; }
        catch (EntryPointNotFoundException) { _available = false; }
    }

    public void Dispose()
    {
        if (_initialized)
        {
            try { sbc_finish(_handle.AddrOfPinnedObject()); } catch { /* ignore */ }
        }
        if (_handle.IsAllocated) _handle.Free();
    }

    // ---- libsbc P/Invoke ----
    [DllImport("sbc", CallingConvention = CallingConvention.Cdecl)]
    private static extern int sbc_init(IntPtr sbc, ulong flags);

    [DllImport("sbc", CallingConvention = CallingConvention.Cdecl)]
    private static extern long sbc_decode(IntPtr sbc, IntPtr input, UIntPtr inputLen,
        IntPtr output, UIntPtr outputLen, out UIntPtr written);

    [DllImport("sbc", CallingConvention = CallingConvention.Cdecl)]
    private static extern void sbc_finish(IntPtr sbc);
}
