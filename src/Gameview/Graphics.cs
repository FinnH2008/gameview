using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Vortice.DXGI;

namespace Gameview;

/// <summary>
/// Sorgt dafür, dass Gameview auf der richtigen Grafikkarte läuft und genug von ihrem Speicher benutzt.
/// Avalonia nimmt sonst die erste, das ist in Notebooks meist der sparsame Chip im Prozessor, und davon nur 28 MB.
/// </summary>
internal static class Graphics
{
    public sealed record Card(string Name, byte[] Luid, long Memory);

    /// <summary>Alle echten Grafikkarten, die stärkste zuerst. Nur Windows.</summary>
    public static IReadOnlyList<Card> Cards { get; private set; } = [];
    /// <summary>Die Karte, auf der Gameview zeichnet.</summary>
    public static Card? Chosen { get; private set; }
    /// <summary>Mit der sparsamen Karte gestartet.</summary>
    public static bool Sparing { get; private set; }
    /// <summary>false: Es zeichnet der Prozessor. null: noch kein Bild gezeichnet.</summary>
    public static bool? Used { get; private set; }
    /// <summary>So viel Speicher der Karte darf für Bilder und Welten belegt sein.</summary>
    public static long Limit { get; private set; } = 384L << 20;
    private const long Small = 48L << 20;

    private static List<Card> Find()
    {
        var cards = new List<Card>();
        try
        {
            using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory6>();
            for (uint i = 0; factory.EnumAdapterByGpuPreference<IDXGIAdapter1>(i, GpuPreference.HighPerformance, out var adapter).Success && adapter is not null; i++)
                using (adapter)
                {
                    var d = adapter.Description1;
                    if ((d.Flags & AdapterFlags.Software) != 0) continue;
                    var luid = d.Luid;
                    cards.Add(new(d.Description.Trim(), MemoryMarshal.AsBytes(new ReadOnlySpan<Vortice.Luid>(in luid)).ToArray(), (long)(ulong)d.DedicatedVideoMemory));
                }
        }
        // Ältere Windows-Versionen können nicht nach Stärke sortieren, dann entscheidet Avalonia
        catch (Exception e) when (e is SharpGen.Runtime.SharpGenException or DllNotFoundException or EntryPointNotFoundException) { }
        return cards;
    }

    private static string? _attempt;

    /// <summary>Der Start mit dieser Karte hat geklappt.</summary>
    public static void Worked()
    {
        if (_attempt is null) return;
        try { File.Delete(_attempt); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _attempt = null;
    }

    /// <summary>Wie viele Starts hintereinander nicht bis zum Bild gekommen sind.</summary>
    private static int Failed(string file)
    {
        try
        {
            var failed = File.Exists(file) && int.TryParse(File.ReadAllText(file), out var n) ? n : 0;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, (failed + 1).ToString());
            _attempt = file;
            return failed;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <param name="config">Einstellungsdatei, null in der Demo.</param>
    public static AppBuilder Setup(AppBuilder builder, string? config, bool software)
    {
        if (OperatingSystem.IsWindows())
        {
            Cards = Find();
            Sparing = config is not null && new Core.ConfigStore(config).Data.SparingGpu;
            var wanted = Sparing ? Cards.LastOrDefault() : Cards.FirstOrDefault();
            // Zweimal nicht hochgekommen: dann entscheidet wieder Windows
            if (config is not null && Failed(Path.Combine(Path.GetDirectoryName(config)!, "grafik.start")) >= 2) wanted = null;
            // Ein Viertel des Speichers der Karte, aber nie so viel, dass es einem Spiel fehlt
            if (wanted is { Memory: > 0 }) Limit = Math.Clamp(wanted.Memory / 4, 192L << 20, 768L << 20);
            builder = builder.With(new Win32PlatformOptions
            {
                // Notausgang für PCs mit kaputtem Grafiktreiber
                RenderingMode = software ? [Win32RenderingMode.Software] : [Win32RenderingMode.AngleEgl, Win32RenderingMode.Software],
                GraphicsAdapterSelectionCallback = found =>
                {
                    var hit = wanted is null ? -1 : found.ToList().FindIndex(f => f.DeviceLuid is { } l && l.AsSpan().SequenceEqual(wanted.Luid));
                    Chosen = hit >= 0 ? wanted : Cards.FirstOrDefault(c => found.Count > 0 && c.Name == found[0].Description?.Trim());
                    return Math.Max(0, hit);
                }
            });
        }
        return builder.With(new SkiaOptions { MaxGpuResourceSizeBytes = Limit });
    }

    /// <summary>Kurz und lesbar für die Einstellungen.</summary>
    public static string Summary => Used == false ? T("Keine, der Prozessor zeichnet") : Chosen?.Name ?? (Used == true ? T("Aktiv") : T("Wird erkannt"));

    private static volatile bool _small;
    /// <summary>Während eines Spiels gehört der Speicher der Karte dem Spiel.</summary>
    public static bool Modest { set => _small = value; }

    /// <summary>Merkt sich, wer zeichnet, und hält den Speicher im Rahmen. Gehört genau einmal in jedes Bild.</summary>
    private static void Look(GRContext? context)
    {
        Used = context is not null;
        if (context is null) return;
        var limit = _small ? Small : Limit;
        if (context.GetResourceCacheLimit() == limit) return;
        context.SetResourceCacheLimit(limit);
        if (_small) context.PurgeUnusedResources(0);
    }

    /// <summary>Unsichtbares Element, über das Gameview an die Grafikkarte kommt.</summary>
    public sealed class Watch : Control
    {
        public Watch() => IsHitTestVisible = false;
        public override void Render(DrawingContext g) => g.Custom(new Peek(new Rect(0, 0, 1, 1)));

        private sealed class Peek(Rect bounds) : ICustomDrawOperation
        {
            public Rect Bounds => bounds;
            public bool HitTest(Point p) => false;
            public bool Equals(ICustomDrawOperation? other) => false;
            public void Dispose() { }
            public void Render(ImmediateDrawingContext context)
            {
                if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
                using var lease = feature.Lease();
                Look(lease.GrContext);
            }
        }
    }
}
