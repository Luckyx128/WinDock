using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WinDock.Services;

[Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioMeterInformation
{
    [PreserveSig] int GetPeakValue(out float pfPeak);
}

/// <summary>
/// System output level (0..1) from the default playback device's peak meter, the same meter the Windows volume
/// mixer shows. Unlike a WASAPI loopback capture it copies no audio and needs no FFT, so reading it ~20-30 times a
/// second costs next to nothing, and it reads exactly 0 in silence. The device is looked up again every few
/// seconds so switching headphones/speakers is followed.
/// </summary>
public static class AudioLevelMeter
{
    private static IAudioMeterInformation? _meter;
    private static readonly Stopwatch _sinceLookup = new();

    public static float Peak()
    {
        try
        {
            if (_meter == null || _sinceLookup.Elapsed.TotalSeconds > 5)
            {
                _meter = Lookup();
                _sinceLookup.Restart();
            }
            if (_meter != null && _meter.GetPeakValue(out float peak) == 0) return Math.Clamp(peak, 0f, 1f);
        }
        catch { _meter = null; }
        return 0f;
    }

    private static IAudioMeterInformation? Lookup()
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out IMMDevice endpoint) == 0 && endpoint != null)
            {
                var iid = typeof(IAudioMeterInformation).GUID;
                if (endpoint.Activate(ref iid, 1 /* CLSCTX_INPROC_SERVER */, IntPtr.Zero, out object obj) == 0)
                    return obj as IAudioMeterInformation;
            }
        }
        catch { }
        return null;
    }
}
