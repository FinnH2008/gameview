using System.Runtime.InteropServices;

namespace Gameview.Core.Host;

/// <summary>Temperatur und Auslastung der Grafikkarte, ohne Adminrechte. Dieselbe Quelle wie im Task-Manager.</summary>
public static partial class Hardware
{
    [StructLayout(LayoutKind.Sequential)]
    private struct OpenFromLuid { public long Luid; public uint Adapter; }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct Query { public uint Adapter; public int Type; public void* Data; public uint Size; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Performance
    {
        public uint Index;
        public ulong MemoryFrequency, MaxMemoryFrequency, MaxMemoryFrequencyOc, MemoryBandwidth, PcieBandwidth;
        public uint FanRpm, Power, Temperature;
        public byte PowerStateOverride;
    }

    /// <param name="luid">Kennung der Grafikkarte aus DXGI.</param>
    /// <returns>Grad Celsius, null wenn der Treiber nichts meldet.</returns>
    public static unsafe double? GpuTemperature(long luid)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var open = new OpenFromLuid { Luid = luid };
        if (D3DKMTOpenAdapterFromLuid(ref open) != 0) return null;
        try
        {
            var data = new Performance();
            var query = new Query { Adapter = open.Adapter, Type = 62, Data = &data, Size = (uint)sizeof(Performance) };
            return D3DKMTQueryAdapterInfo(ref query) == 0 && data.Temperature is > 0 and < 1500 ? data.Temperature / 10.0 : null;
        }
        finally { var adapter = open.Adapter; D3DKMTCloseAdapter(ref adapter); }
    }

    private static nint _query, _counter;
    private static bool _failed;

    /// <summary>Auslastung in Prozent seit dem letzten Aufruf, beim ersten Mal null.</summary>
    public static unsafe double? GpuUsage()
    {
        if (!OperatingSystem.IsWindows() || _failed) return null;
        if (_query == 0)
        {
            _failed = PdhOpenQuery(null, 0, out _query) != 0 || PdhAddEnglishCounter(_query, @"\GPU Engine(*engtype_3D)\Utilization Percentage", 0, out _counter) != 0;
            if (!_failed) PdhCollectQueryData(_query);
            return null;
        }
        if (PdhCollectQueryData(_query) != 0) return null;
        uint size = 0, count = 0;
        PdhGetFormattedCounterArray(_counter, 0x200, ref size, ref count, null);
        if (size == 0) return null;
        var buffer = new byte[size];
        fixed (byte* p = buffer)
        {
            if (PdhGetFormattedCounterArray(_counter, 0x200, ref size, ref count, p) != 0) return null;
            var sum = 0.0;
            // Eintrag: Zeiger auf den Namen, Status, Wert als double
            for (var i = 0; i < count; i++) if (*(uint*)(p + i * 24 + 8) is 0 or 1) sum += *(double*)(p + i * 24 + 16);
            return Math.Clamp(sum, 0, 100);
        }
    }

    [LibraryImport("gdi32.dll")] private static partial int D3DKMTOpenAdapterFromLuid(ref OpenFromLuid open);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTQueryAdapterInfo(ref Query query);
    [LibraryImport("gdi32.dll")] private static partial int D3DKMTCloseAdapter(ref uint adapter);
    [LibraryImport("pdh.dll", EntryPoint = "PdhOpenQueryW", StringMarshalling = StringMarshalling.Utf16)] private static partial int PdhOpenQuery(string? source, nint user, out nint query);
    [LibraryImport("pdh.dll", EntryPoint = "PdhAddEnglishCounterW", StringMarshalling = StringMarshalling.Utf16)] private static partial int PdhAddEnglishCounter(nint query, string path, nint user, out nint counter);
    [LibraryImport("pdh.dll")] private static partial int PdhCollectQueryData(nint query);
    [LibraryImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")] private static unsafe partial int PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, ref uint count, byte* items);
}
