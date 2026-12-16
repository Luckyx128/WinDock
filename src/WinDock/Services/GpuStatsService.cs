using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace WinDock.Services;

public sealed record GpuStats(string Name, double UsagePercent, double TemperatureC, double VramUsedGb, double VramTotalGb);

/// <summary>
/// Main GPU (the adapter with the most dedicated memory) without extra drivers: temperature from the kernel graphics
/// adapter perf data (what Task Manager shows), memory from DXGI + the "GPU Adapter Memory" counters, usage as the
/// busiest engine of that adapter ("GPU Engine" counters, like Task Manager). Call from a background thread.
/// </summary>
public sealed class GpuStatsService
{
    private Adapter? _main;
    private bool _probed;

    private sealed record Adapter(string Name, uint LuidLow, int LuidHigh, ulong DedicatedBytes)
    {
        public string LuidToken => $"luid_0x{LuidHigh:X8}_0x{LuidLow:X8}";
    }

    public async Task<GpuStats?> SampleAsync()
    {
        if (!_probed) { _probed = true; try { _main = FindMainAdapter(); } catch (Exception ex) { Debug.WriteLine("[Gpu] dxgi: " + ex.Message); } }
        if (_main == null) return null;

        double temp = 0;
        try { temp = QueryTemperature(_main.LuidLow, _main.LuidHigh); } catch { }
        double usedGb = 0;
        try { usedGb = QueryDedicatedUsageBytes(_main.LuidToken) / (1024.0 * 1024 * 1024); } catch { }
        double usage = 0;
        try { usage = await QueryUsageAsync(_main.LuidToken).ConfigureAwait(false); } catch { }
        return new GpuStats(_main.Name, usage, temp, usedGb, _main.DedicatedBytes / (1024.0 * 1024 * 1024));
    }

    // ---------------- usage ----------------

    /// <summary>Busiest engine of the adapter: sum of every process on each engine, then the max (Task Manager's GPU %).</summary>
    private static async Task<double> QueryUsageAsync(string luidToken)
    {
        if (!PerformanceCounterCategory.Exists("GPU Engine")) return 0;
        var names = new PerformanceCounterCategory("GPU Engine").GetInstanceNames()
            .Where(n => n.Contains(luidToken, StringComparison.OrdinalIgnoreCase)).ToArray();
        var counters = new List<(string Engine, PerformanceCounter C)>();
        try
        {
            foreach (string n in names)
            {
                int at = n.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
                int type = n.IndexOf("_engtype_", StringComparison.OrdinalIgnoreCase);
                if (at < 0 || type < at) continue;
                try
                {
                    var c = new PerformanceCounter("GPU Engine", "Utilization Percentage", n, readOnly: true);
                    _ = c.NextValue();
                    counters.Add((n[at..type], c));
                }
                catch { }
            }
            if (counters.Count == 0) return 0;
            await Task.Delay(150).ConfigureAwait(false);
            var perEngine = new Dictionary<string, double>();
            foreach (var (engine, c) in counters)
            {
                double v = 0;
                try { v = c.NextValue(); } catch { }
                perEngine[engine] = perEngine.GetValueOrDefault(engine) + v;
            }
            return Math.Clamp(perEngine.Values.DefaultIfEmpty(0).Max(), 0, 100);
        }
        finally { foreach (var (_, c) in counters) c.Dispose(); }
    }

    private static double QueryDedicatedUsageBytes(string luidToken)
    {
        if (!PerformanceCounterCategory.Exists("GPU Adapter Memory")) return 0;
        double total = 0;
        foreach (string n in new PerformanceCounterCategory("GPU Adapter Memory").GetInstanceNames())
        {
            if (!n.Contains(luidToken, StringComparison.OrdinalIgnoreCase)) continue;
            using var c = new PerformanceCounter("GPU Adapter Memory", "Dedicated Usage", n, readOnly: true);
            total += c.NextValue();
        }
        return total;
    }

    // ---------------- temperature (D3DKMT) ----------------

    private static double QueryTemperature(uint luidLow, int luidHigh)
    {
        var open = new D3DKMT_OPENADAPTERFROMLUID { AdapterLuid = new LUID { LowPart = luidLow, HighPart = luidHigh } };
        if (D3DKMTOpenAdapterFromLuid(ref open) != 0) return 0;
        IntPtr buf = IntPtr.Zero;
        try
        {
            int size = Marshal.SizeOf<D3DKMT_ADAPTER_PERFDATA>();
            buf = Marshal.AllocHGlobal(size);
            Marshal.StructureToPtr(new D3DKMT_ADAPTER_PERFDATA(), buf, false);
            var q = new D3DKMT_QUERYADAPTERINFO { hAdapter = open.hAdapter, Type = KMTQAITYPE_ADAPTERPERFDATA, pPrivateDriverData = buf, PrivateDriverDataSize = (uint)size };
            if (D3DKMTQueryAdapterInfo(ref q) != 0) return 0;
            var perf = Marshal.PtrToStructure<D3DKMT_ADAPTER_PERFDATA>(buf);
            return perf.Temperature / 10.0; // deci-Celsius
        }
        finally
        {
            if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            var close = new D3DKMT_CLOSEADAPTER { hAdapter = open.hAdapter };
            D3DKMTCloseAdapter(ref close);
        }
    }

    // ---------------- adapter (DXGI) ----------------

    private static Adapter? FindMainAdapter()
    {
        Guid iid = typeof(IDXGIFactory1).GUID;
        if (CreateDXGIFactory1(ref iid, out var factoryObj) != 0) return null;
        var factory = (IDXGIFactory1)factoryObj;
        Adapter? best = null;
        try
        {
            for (uint i = 0; factory.EnumAdapters1(i, out var adapter) == 0; i++)
            {
                try
                {
                    if (adapter.GetDesc1(out var d) != 0) continue;
                    if ((d.Flags & 2) != 0) continue; // DXGI_ADAPTER_FLAG_SOFTWARE
                    ulong dedicated = (ulong)d.DedicatedVideoMemory;
                    if (best == null || dedicated > best.DedicatedBytes)
                        best = new Adapter(d.Description.TrimEnd('\0'), d.AdapterLuid.LowPart, d.AdapterLuid.HighPart, dedicated);
                }
                finally { Marshal.ReleaseComObject(adapter); }
            }
        }
        finally { Marshal.ReleaseComObject(factory); }
        return best;
    }

    private const int KMTQAITYPE_ADAPTERPERFDATA = 62;

    [StructLayout(LayoutKind.Sequential)] private struct LUID { public uint LowPart; public int HighPart; }
    [StructLayout(LayoutKind.Sequential)] private struct D3DKMT_OPENADAPTERFROMLUID { public LUID AdapterLuid; public uint hAdapter; }
    [StructLayout(LayoutKind.Sequential)] private struct D3DKMT_CLOSEADAPTER { public uint hAdapter; }
    [StructLayout(LayoutKind.Sequential)] private struct D3DKMT_QUERYADAPTERINFO { public uint hAdapter; public int Type; public IntPtr pPrivateDriverData; public uint PrivateDriverDataSize; }
    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ADAPTER_PERFDATA
    {
        public uint PhysicalAdapterIndex;
        public ulong MemoryFrequency, MaxMemoryFrequency, MaxMemoryFrequencyOC, MemoryBandwidth, PCIEBandwidth;
        public uint FanRPM, Power, Temperature;
        public byte PowerStateOverride;
    }

    [DllImport("gdi32.dll")] private static extern int D3DKMTOpenAdapterFromLuid(ref D3DKMT_OPENADAPTERFROMLUID p);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER p);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO p);

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object factory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public LUID AdapterLuid;
        public uint Flags;
    }

    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        // IDXGIObject
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        // IDXGIFactory
        void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
        // IDXGIFactory1
        [PreserveSig] int EnumAdapters1(uint index, out IDXGIAdapter1 adapter);
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
        [PreserveSig] int GetDesc1(out DXGI_ADAPTER_DESC1 desc);
    }
}
