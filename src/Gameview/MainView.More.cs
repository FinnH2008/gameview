using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Gameview.Capture;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Library;

namespace Gameview;

// Trophäen, Galerie, Jahresrückblick, Ruhemodus und Profile.
public sealed partial class MainView
{
    private Color Solid => Skin.Light ? Color.Parse("#F7F7F7") : Color.FromRgb(Skin.Panel.R, Skin.Panel.G, Skin.Panel.B);

    // ---------- Trophäen ----------

    private (string Id, HashSet<string> Unlocked)? _before;

    private async void CountTrophies(Game g)
    {
        if (_before?.Id == g.Id) return;
        _before = (g.Id, []);
        // Übers Netz zählt nur ein frischer Stand, sonst wäre nach dem Spiel alles „neu“
        var list = Model.TrophiesFromAfar(g) ? await Model.FreshTrophies(g, []) : await Model.Trophies(g);
        if (list.Count == 0 && Model.TrophiesFromAfar(g)) { if (_before?.Id == g.Id) _before = null; return; }
        var had = list.Where(t => t.Unlocked is not null).Select(t => t.Id).ToHashSet();
        if (_before?.Id == g.Id) _before = (g.Id, had);
    }

    /// <summary>Nach dem Spiel sagen, was dazugekommen ist.</summary>
    private async void NewTrophies(Game g)
    {
        if (_before is not { } before || before.Id != g.Id) return;
        _before = null;
        if (Model.Demo) return;
        await Task.Delay(4000); // Steam schreibt die Datei kurz nach dem Ende
        var list = Model.TrophiesFromAfar(g) ? await Model.FreshTrophies(g, []) : await Model.Trophies(g);
        if (Fresh(before.Unlocked, list) is { Length: > 0 } text) Toast(text);
    }

    internal static string Fresh(IReadOnlySet<string> before, IReadOnlyList<Trophy> now)
    {
        var fresh = now.Where(t => t.Unlocked is not null && !before.Contains(t.Id)).ToList();
        return fresh.Count switch { 0 => "", 1 => T($"Neue Trophäe: {fresh[0].Name}"), _ => T($"{fresh.Count} neue Trophäen, darunter „{fresh[0].Name}“") };
    }

    // ---------- Galerie ----------

    private Control OverlayHints(params (PadAction, string)[] hints) => OverlayHints(Skin, hints);

    private Control OverlayHints(Skin skin, params (PadAction, string)[] hints)
    {
        var row = Ui.Row(12).At(HorizontalAlignment.Right, VerticalAlignment.Bottom, new Thickness(0, 0, 80, 20));
        foreach (var (action, label) in hints)
        {
            var t = Ui.Text(label, 21, skin.Text);
            t.Margin = new Thickness(0, 0, 20, 0);
            row.Children.AddRange([Ui.Glyph(action, Glyphs, skin), t]);
        }
        return row;
    }

    private void CaptureMenu(CaptureItem c, Action gone, Action? release = null)
    {
        var options = new List<(string, string?, Action)>();
        if (!c.Clip && Model.Games.FirstOrDefault(g => Captures.FolderName(g.Title) == c.Game) is { } game)
            options.Add((T($"Als Hintergrund von {game.Title}"), "image", () =>
            {
                try { Model.SetArt(game, true, c.File); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast(T("Das Bild ließ sich nicht kopieren: ") + e.Message); return; }
                game.NotifyArt();
                Toast(T($"{game.Title} hat einen neuen Hintergrund"));
            }));
        options.Add((T("Im Explorer zeigen"), "folder", () => { Minimize?.Invoke(); WindowsTools.Reveal(c.File); }));
        options.Add((T("In den Papierkorb"), "trash", async () =>
        {
            release?.Invoke();
            // Windows löscht nichts, was noch abgespielt oder als Vorschau gelesen wird
            var error = "";
            for (var i = 0; i < 12; i++)
            {
                try { if (await Task.Run(() => WindowsTools.Recycle(c.File))) { gone(); return; } }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { error = ": " + e.Message; }
                await Task.Delay(250);
            }
            Toast(T("Die Datei ließ sich nicht löschen") + error);
        }));
        options.Add((T("Schließen"), null, () => { }));
        Menu(c.Game, T($"{(c.Clip ? "Clip" : T("Screenshot"))} vom {c.Taken.ToString(T("d. MMMM yyyy, HH:mm"))} Uhr"), options);
    }

    /// <summary>Bild oder Clip in voller Größe.</summary>
    private void View(List<CaptureItem> all, CaptureItem start, Action<string?> back)
    {
        var index = all.IndexOf(start);
        var stage = new Panel();
        var time = Ui.Text("", 22, Colors.White).At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(80, 0, 0, 34));
        var keys = new Panel();
        ClipPlayer? player = null;
        void Stop() { var old = player; player = null; if (old is not null) Task.Run(old.Dispose); }
        void Open()
        {
            Stop();
            stage.Children.Clear();
            var c = all[index];
            keys.Children.Clear();
            keys.Children.Add(c.Clip
                ? OverlayHints(Skin.Get("ps5"), (PadAction.Confirm, T("Pause")), (PadAction.PrevTab, ""), (PadAction.NextTab, T("10 Sek. springen")), (PadAction.PrevFilter, ""), (PadAction.NextFilter, T("Blättern")), (PadAction.Menu, T("Mehr")), (PadAction.Back, T("Zurück")))
                : OverlayHints(Skin.Get("ps5"), (PadAction.PrevFilter, ""), (PadAction.NextFilter, T("Blättern")), (PadAction.Menu, T("Mehr")), (PadAction.Back, T("Zurück"))));
            time.Text = $"{c.Game}, {c.Taken.ToString(T("d. MMMM yyyy"))}";
            if (!c.Clip) { Fit(stage, c.File); return; }
            try { player = new ClipPlayer(c.File); }
            catch (Exception e) when (e is SharpGen.Runtime.SharpGenException or IOException or DllNotFoundException) { stage.Children.Add(Ui.Text(T("Dieser Clip lässt sich nicht abspielen."), 28, Colors.White).At(HorizontalAlignment.Center, VerticalAlignment.Center)); return; }
            var mine = player;
            var surface = new WriteableBitmap(new PixelSize(mine.Width, mine.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            var picture = new Image { Source = surface, Stretch = Stretch.Uniform };
            stage.Children.Add(picture);
            var length = mine.Length;
            mine.Frame += pixels =>
            {
                using (var to = surface.Lock()) for (var y = 0; y < mine.Height; y++) Marshal.Copy(pixels, y * mine.Width * 4, to.Address + y * to.RowBytes, mine.Width * 4);
                var at = mine.Position;
                Dispatcher.UIThread.Post(() => { if (player != mine) return; picture.InvalidateVisual(); time.Text = $@"{c.Game}   {at:m\:ss} / {length:m\:ss}"; }, DispatcherPriority.Render);
            };
            mine.Ended += () => Dispatcher.UIThread.Post(() => { if (player == mine) time.Text = T($"{c.Game}, zu Ende"); });
            mine.Play();
        }
        var root = new Panel { Background = Brushes.Black, Children = { stage, time } };
        // Ohne wählbares Element liefe der Fokus ins Leere
        root.Children.Add(new NavItem { Key = "viewer", Group = "overlay", Width = 1, Height = 1, Opacity = 0, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Confirm = () => player?.Toggle() });
        root.Children.Add(keys);
        Overlay? me = null;
        // Wird die Ansicht von außen abgeräumt, etwa durch einen Spielstart, darf der Ton nicht weiterlaufen
        root.DetachedFromVisualTree += (_, _) => Stop();
        me = Push(root, () => { Remove(me!); Nav.FocusKey(all[index].File); }, a =>
        {
            switch (a)
            {
                case PadAction.PrevTab: player?.Jump(-10); return true;
                case PadAction.NextTab: player?.Jump(10); return true;
                case PadAction.PrevFilter or PadAction.NextFilter:
                    index = (index + (a == PadAction.NextFilter ? 1 : all.Count - 1)) % all.Count;
                    Open();
                    return true;
                case PadAction.Menu:
                    CaptureMenu(all[index], () => { Remove(me!); back(null); }, Stop);
                    return true;
                default: return false;
            }
        }, 1);
        Open();
    }

    private static async void Fit(Panel panel, string file)
    {
        if (await Images.Load(file, 1920) is { } bitmap) { panel.Children.Clear(); panel.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform }); }
    }

    // ---------- Lichtpunkt-Bühne ----------

    private LightShow? _show;
    public LightShow? Show => _show;

    private void Present(LightShow show)
    {
        _show = show;
        show.Closed += () =>
        {
            _surface.Children.Remove(show);
            if (_show == show) _show = null;
            Touched();
        };
        // Erst wenn die Bühne deckt, die Oberfläche dahinter nicht mehr zeichnen
        DispatcherTimer.RunOnce(() => { if (_show == show && !show.Leaving) Curtain(true); }, TimeSpan.FromSeconds(1));
        show.PropertyChanged += (_, e) => { if (e.Property == OpacityProperty && show.Leaving) Curtain(false); };
        _surface.Children.Insert(_surface.Children.IndexOf(_layers), show);
    }

    private DateTime _touched = DateTime.UtcNow;
    /// <summary>Jede Eingabe schiebt den Ruhemodus auf.</summary>
    public void Touched() => _touched = DateTime.UtcNow;
    internal void Touched(DateTime when) => _touched = when;

    private bool Quiet => !HasOverlay && _boot is null && _intro is null && _show is null && Model.Session.Phase == SessionPhase.Idle;

    internal void WatchIdle()
    {
        if (!Ui.Calm && Model.Config.IdleMinutes is > 0 and var minutes && Quiet && (IsWindowActive || Model.Demo) && DateTime.UtcNow - _touched > TimeSpan.FromMinutes(minutes)) StartDream();
    }

    public void StartDream() { if (Quiet) Present(new Dream(this)); }

    public void ShowYear() => ShowYear(null);

    /// <param name="clock">Eigene Uhr für Tests.</param>
    internal async void ShowYear(Func<double>? clock)
    {
        if (!Quiet) return;
        var number = YearReview.Current(DateTime.Now);
        Model.Store.Update(c => c.ReviewShown = number);
        var year = await Model.Year(number);
        if (!Quiet) return;
        if (year.Empty) { Ask(T($"Dein Jahr {number}"), T("Dafür fehlen noch Zahlen. Spiel ein bisschen, Gameview zählt ab jetzt jeden Tag mit."), ("OK", () => { })); return; }
        var show = new YearShow(this, year, Model.Config.ProfileName, () => Glyphs, clock);
        if (Music is { } music) { music.Muted = true; music.Update(); }
        show.Closed += () => { if (Music is { } m) { m.Muted = false; m.Update(); } };
        show.Save += image =>
        {
            using (image)
                try
                {
                    var file = Captures.NewFile("Gameview", false, DateTime.Now);
                    Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
                    image.Save(file, new PngBitmapEncoderOptions());
                    Toast(T("Gespeichert. Du findest das Bild in der Galerie."));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast(T("Speichern ging nicht: ") + e.Message); }
        };
        Present(show);
    }

    /// <summary>Im Dezember und Januar einmal auf den Rückblick hinweisen.</summary>
    public async void HintYear()
    {
        var now = DateTime.Now;
        if (Model.Demo || now.Month is not (12 or 1) || Model.Config.ReviewShown >= YearReview.Current(now)) return;
        var number = YearReview.Current(now);
        if ((await Model.Year(number)).Empty) return;
        Model.Store.Update(c => c.ReviewShown = number);
        Toast(T($"Dein Jahr {number} ist da. Du findest es über die Menü-Taste."));
    }

    // ---------- Profile ----------

    private void UseProfile(string id)
    {
        if (id == Model.Config.ProfileId || !Model.SwitchProfile(id)) return;
        CloseKeyboard();
        Skin = Skin.Get(Model.Config.Skin);
        _tab = 0;
        BuildAll();
        Toast(T($"Hallo, {Model.Config.ProfileName}!"));
    }

    // ---------- Ordner mit alten Spielen ----------

    public void EditRomFolders()
    {
        var options = Model.Config.RomFolders.Take(7).Select(f => (T($"{f} entfernen"), (string?)"trash", (Action)(() => { Model.Store.Update(c => c.RomFolders.Remove(f)); Rebuild(); Rescan(); }))).ToList();
        options.Insert(0, (T("Ordner hinzufügen"), "plus", async () =>
        {
            if (Model.Demo || TopLevel.GetTopLevel(this) is not { } top) return;
            var chosen = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = T("Ordner mit alten Spielen") });
            if (chosen.FirstOrDefault()?.TryGetLocalPath() is not { } folder) return;
            Model.Store.Update(c => { if (!c.RomFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) c.RomFolders.Add(folder); });
            Rebuild();
            Rescan();
        }));
        options.Add((T("Schließen"), null, () => { }));
        Menu(T("Ordner mit alten Spielen"), T("Am besten liegt darin je Konsole ein Unterordner, etwa „snes“ oder „ps2“."), options, 900);
    }
}
