using System.Runtime.InteropServices;
using SharpGen.Runtime;
using SkiaSharp;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Gameview.Capture;

/// <summary>Liest das fertige Bild eines Monitors mit, so wie Windows es ausgibt. Greift nicht ins Spiel ein.</summary>
internal sealed partial class ScreenGrab : IDisposable
{
    private readonly IDXGIOutputDuplication _output;
    private ID3D11Texture2D? _last, _staging;
    public ID3D11Device Device { get; }
    public int Width { get; }
    public int Height { get; }
    public bool HasImage { get; private set; }

    private ScreenGrab(ID3D11Device device, IDXGIOutputDuplication output, int width, int height) => (Device, _output, Width, Height) = (device, output, width, height);

    public static ID3D11Device NewDevice(IDXGIAdapter? adapter)
    {
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1];
        ID3D11Device? device = null;
        foreach (var flags in new[] { DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport, DeviceCreationFlags.BgraSupport })
            if (D3D11.D3D11CreateDevice(adapter, adapter is null ? DriverType.Warp : DriverType.Unknown, flags, levels, out device).Success && device is not null) break;
        if (device is null) throw new InvalidOperationException(T("Keine passende Grafikkarte"));
        using var threads = device.QueryInterfaceOrNull<ID3D11Multithread>();
        threads?.SetMultithreadProtected(true); // der Videokodierer arbeitet auf eigenen Threads mit
        return device;
    }

    /// <summary>Monitor, auf dem das Fenster liegt, oder null, wenn Windows das Mitlesen gerade nicht erlaubt.</summary>
    public static ScreenGrab? Open(nint window)
    {
        var monitor = MonitorFromWindow(window, 1);
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
                using (adapter)
                    for (uint o = 0; adapter.EnumOutputs(o, out var output).Success; o++)
                        using (output)
                        {
                            if (output.Description.Monitor != monitor) continue;
                            var device = NewDevice(adapter);
                            try
                            {
                                using var output1 = output.QueryInterface<IDXGIOutput1>();
                                var duplication = output1.DuplicateOutput(device);
                                var mode = duplication.Description.ModeDescription;
                                return new ScreenGrab(device, duplication, (int)mode.Width, (int)mode.Height);
                            }
                            catch { device.Dispose(); throw; }
                        }
        }
        catch (Exception e) when (e is SharpGenException or InvalidOperationException or DllNotFoundException) { }
        return null;
    }

    /// <summary>Wartet auf das nächste Bild.</summary>
    /// <param name="keep">false zählt nur mit, das kostet fast nichts.</param>
    /// <returns>Anzahl neuer Bilder, -1 wenn die Verbindung neu aufgebaut werden muss.</returns>
    public int Next(int timeout, bool keep)
    {
        var result = _output.AcquireNextFrame((uint)timeout, out var info, out var resource);
        if (result == Vortice.DXGI.ResultCode.WaitTimeout) return 0;
        if (result.Failure || resource is null) return -1;
        try
        {
            if (keep && (info.LastPresentTime != 0 || !HasImage))
            {
                using var texture = resource.QueryInterface<ID3D11Texture2D>();
                _last ??= Texture(texture.Description.Format, ResourceUsage.Default, BindFlags.RenderTarget | BindFlags.ShaderResource, CpuAccessFlags.None);
                Device.ImmediateContext.CopyResource(_last, texture);
                HasImage = true;
            }
            return info.LastPresentTime == 0 ? 0 : (int)Math.Max(1, info.AccumulatedFrames); // sonst hat sich nur die Maus bewegt
        }
        finally { resource.Dispose(); _output.ReleaseFrame(); }
    }

    private ID3D11Texture2D Texture(Format format, ResourceUsage usage, BindFlags bind, CpuAccessFlags cpu) => Device.CreateTexture2D(new Texture2DDescription
    {
        Width = (uint)Width, Height = (uint)Height, MipLevels = 1, ArraySize = 1, Format = format, SampleDescription = new SampleDescription(1, 0), Usage = usage, BindFlags = bind, CPUAccessFlags = cpu
    });

    /// <summary>Eigene Kopie des letzten Bildes auf der Grafikkarte.</summary>
    public ID3D11Texture2D Copy()
    {
        var copy = Texture(_last!.Description.Format, ResourceUsage.Default, BindFlags.RenderTarget | BindFlags.ShaderResource, CpuAccessFlags.None);
        Device.ImmediateContext.CopyResource(copy, _last);
        return copy;
    }

    /// <summary>Letztes Bild in den Arbeitsspeicher holen.</summary>
    public unsafe void Read(byte[] pixels)
    {
        _staging ??= Texture(_last!.Description.Format, ResourceUsage.Staging, BindFlags.None, CpuAccessFlags.Read);
        var context = Device.ImmediateContext;
        context.CopyResource(_staging, _last!);
        var map = context.Map(_staging, 0, MapMode.Read);
        try { for (var y = 0; y < Height; y++) new ReadOnlySpan<byte>((byte*)map.DataPointer + y * map.RowPitch, Width * 4).CopyTo(pixels.AsSpan(y * Width * 4)); }
        finally { context.Unmap(_staging, 0); }
    }

    public void Dispose()
    {
        _last?.Dispose();
        _staging?.Dispose();
        _output.Dispose();
        Device.Dispose();
    }

    /// <summary>Kennung der stärksten Grafikkarte, für die Temperatur.</summary>
    public static long? MainGpu()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
            (ulong Memory, long Luid)? best = null;
            for (uint a = 0; factory.EnumAdapters1(a, out var adapter).Success; a++)
                using (adapter)
                {
                    var d = adapter.Description1;
                    if ((d.Flags & AdapterFlags.Software) != 0) continue;
                    var luid = d.Luid;
                    if (best is null || (ulong)d.DedicatedVideoMemory > best.Value.Memory) best = ((ulong)d.DedicatedVideoMemory, MemoryMarshal.Read<long>(MemoryMarshal.AsBytes(new ReadOnlySpan<Vortice.Luid>(ref luid))));
                }
            return best?.Luid;
        }
        catch (Exception e) when (e is SharpGenException or DllNotFoundException) { return null; }
    }

    // ---- Ersatz über GDI, etwa bei Remotedesktop ----

    public static unsafe SKBitmap? Plain(nint window)
    {
        var info = new MonitorInfo { Size = sizeof(MonitorInfo) };
        if (!GetMonitorInfo(MonitorFromWindow(window, 1), ref info)) return null;
        int w = info.Right - info.Left, h = info.Bottom - info.Top;
        nint screen = GetDC(0), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, w, h), old = SelectObject(memory, bitmap);
        try
        {
            if (!BitBlt(memory, 0, 0, w, h, screen, info.Left, info.Top, 0x00CC0020 | 0x40000000)) return null;
            SelectObject(memory, old);
            var image = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
            var header = new BitmapInfo { Size = 40, Width = w, Height = -h, Planes = 1, Bits = 32 };
            if (GetDIBits(memory, bitmap, 0, (uint)h, image.GetPixels(), ref header, 0) != 0) return image;
            image.Dispose();
            return null;
        }
        finally { DeleteObject(bitmap); DeleteDC(memory); ReleaseDC(0, screen); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size, Left, Top, Right, Bottom, A, B, C, D; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, X, Y, Used, Important; public int Colors; }
    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint window, uint flags);
    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [LibraryImport("user32.dll")] private static partial nint GetDC(nint window);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(nint window, nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleDC(nint dc);
    [LibraryImport("gdi32.dll")] private static partial nint CreateCompatibleBitmap(nint dc, int w, int h);
    [LibraryImport("gdi32.dll")] private static partial nint SelectObject(nint dc, nint item);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint mode);
    [LibraryImport("gdi32.dll")] private static partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, nint bits, ref BitmapInfo info, uint usage);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteObject(nint item);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool DeleteDC(nint dc);
}
