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

    private static readonly Color Gold = Color.Parse("#E8B33C");
    private (string Id, HashSet<string> Unlocked)? _before;

    private async void CountTrophies(Game g)
    {
        if (_before?.Id == g.Id) return;
        _before = (g.Id, []);
        var had = (await Model.Trophies(g)).Where(t => t.Unlocked is not null).Select(t => t.Id).ToHashSet();
        if (_before?.Id == g.Id) _before = (g.Id, had);
    }

    /// <summary>Nach dem Spiel sagen, was dazugekommen ist.</summary>
    private async void NewTrophies(Game g)
    {
        if (_before is not { } before || before.Id != g.Id) return;
        _before = null;
        if (Model.Demo) return;
        await Task.Delay(4000); // Steam schreibt die Datei kurz nach dem Ende
        var list = await Model.Trophies(g);
        if (Fresh(before.Unlocked, list) is { Length: > 0 } text) Toast(text);
    }

    internal static string Fresh(IReadOnlySet<string> before, IReadOnlyList<Trophy> now)
    {
        var fresh = now.Where(t => t.Unlocked is not null && !before.Contains(t.Id)).ToList();
        return fresh.Count switch { 0 => "", 1 => $"Neue Trophäe: {fresh[0].Name}", _ => $"{fresh.Count} neue Trophäen, darunter „{fresh[0].Name}“" };
    }

    /// <summary>Hängt Fortschritt und Knopf an die Spielseite, sobald die Trophäen gelesen sind.</summary>
    private async void AddTrophies(Game g, StackPanel buttons, WrapPanel facts)
    {
        var list = await Model.Trophies(g);
        if (list.Count == 0) return;
        var done = list.Count(t => t.Unlocked is not null);
        facts.Children.Insert(Math.Min(2, facts.Children.Count), Ui.Column(2, Ui.Text("Trophäen", 19, Skin.Muted), Ui.Row(12, Ui.Icon("trophy", 24, Gold), Ui.Text($"{done} von {list.Count}", 24, Skin.Text, FontWeight.Medium))));
        buttons.Children.Add(Ui.Button(Skin, "Trophäen", () => ShowTrophies(g, list), "trophy", key: "trophies", group: "overlay"));
    }

    /// <summary>Eigene Seite: links der Fortschritt, rechts die Vitrine, unten die ausgewählte Trophäe.</summary>
    private async void ShowTrophies(Game g, IReadOnlyList<Trophy> list)
    {
        const int most = 200;
        var bg = Skin.BgBottom;
        var hero = new Panel { Opacity = Skin.Light ? 0.25 : 0.45 };
        var (a, b, _) = GameArt.Colors(g);
        hero.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(1, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative), GradientStops = { new GradientStop(a, 0), new GradientStop(b, 0.7) }
        };
        if (g.HeroImage is { } image) LoadInto(hero, image, 1920);
        var shade = new Panel
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.FromArgb(120, bg.R, bg.G, bg.B), 0), new GradientStop(Color.FromArgb(235, bg.R, bg.G, bg.B), 0.6), new GradientStop(bg, 1) }
            }
        };

        // Links: Fortschritt
        var done = list.Count(t => t.Unlocked is not null);
        var share = (double)done / list.Count;
        const double size = 270, thick = 16;
        Avalonia.Controls.Shapes.Arc Ring(IBrush brush, double sweep) => new() { Width = size, Height = size, Stroke = brush, StrokeThickness = thick, StrokeLineCap = PenLineCap.Round, StartAngle = -90, SweepAngle = sweep };
        var number = Ui.Text($"{Math.Floor(share * 100)} %", 58, Skin.Text, Skin.TitleWeight);
        var count = Ui.Text($"{done} von {list.Count}", 23, Skin.Muted);
        var cup = Ui.Icon("trophy", 44, Gold);
        cup.HorizontalAlignment = number.HorizontalAlignment = count.HorizontalAlignment = HorizontalAlignment.Center;
        var ring = new Panel { Width = size, Height = size, HorizontalAlignment = HorizontalAlignment.Left, Children = { Ring(Ui.Brush(Skin.Muted, 0.25), 360), Ui.Column(2, cup, number, count).At(HorizontalAlignment.Center, VerticalAlignment.Center) } };
        if (done > 0) ring.Children.Insert(1, Ring(Ui.Brush(Gold), 360 * share));
        var title = Ui.Text(g.Title, 44, Skin.Text, Skin.TitleWeight, 400);
        title.TextWrapping = TextWrapping.Wrap;
        title.MaxLines = 3;
        var rarest = Ui.Column(4);
        rarest.Margin = new Thickness(0, 16, 0, 0);
        var left = Ui.Column(28, Ui.Column(4, Ui.Text("Trophäen", 23, Skin.Muted), title), ring, rarest);

        // Unten: Einzelheiten zur Auswahl
        var detail = new Border { Height = 118, Padding = new Thickness(26, 0), CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 18)), Background = Ui.Brush(Solid, Skin.Light ? 1 : 0.85), Margin = new Thickness(5, 18, 5, 0) };
        void Tell(Trophy t)
        {
            var won = t.Unlocked is not null;
            var secret = t.Hidden && !won;
            var text = Ui.Text(secret ? "Spiel weiter, um sie zu entdecken." : t.Text, 22, Skin.Muted, maxWidth: 850);
            text.TextWrapping = TextWrapping.Wrap;
            text.MaxLines = 2;
            var words = Ui.Column(2, Ui.Text(secret ? "Geheime Trophäe" : t.Name, 27, Skin.Text, FontWeight.SemiBold, 850));
            if (text.Text!.Length > 0) words.Children.Add(text);
            var side = Ui.Column(2, Ui.Text(!won ? "Noch offen" : t.Unlocked > DateTime.UnixEpoch ? t.Unlocked!.Value.ToLocalTime().ToString("d. MMMM yyyy") : "Geschafft", 22, Skin.Text, FontWeight.Medium));
            if (t.Percent is { } p) side.Children.Add(Ui.Text($"{(t.Rare ? "Selten: " : "")}{p:0.#} % haben sie", 20, t.Rare ? GoldText : Skin.Muted));
            foreach (var c in side.Children) c.HorizontalAlignment = HorizontalAlignment.Right;
            detail.Child = new Panel { Children = { words.At(HorizontalAlignment.Left, VerticalAlignment.Center), side.At(HorizontalAlignment.Right, VerticalAlignment.Center) } };
        }

        // Rechts: Geschafftes, dann Offenes
        var host = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
        void Fill()
        {
            var shelves = Ui.Column(14);
            shelves.Margin = new Thickness(5, 0, 5, 20);
            void Shelf(string name, List<Trophy> items, int room)
            {
                if (items.Count == 0 || room <= 0) return;
                var head = Ui.Row(12, Ui.Text(name, 27, Skin.Text, FontWeight.SemiBold), Ui.Text(items.Count.ToString(), 27, Skin.Muted));
                head.Margin = new Thickness(0, shelves.Children.Count == 0 ? 0 : 18, 0, 0);
                var grid = new WrapPanel { ItemSpacing = 16, LineSpacing = 16 };
                foreach (var t in items.Take(room)) grid.Children.Add(TrophyTile(t, () => Tell(t)));
                Style.Cascade(Skin, grid.Children);
                shelves.Children.AddRange([head, grid]);
                if (items.Count > room) shelves.Children.Add(Ui.Text($"und {items.Count - room} weitere", 21, Skin.Muted));
            }
            // Das Neueste zuerst, beim Offenen das Leichteste
            var won = list.Where(t => t.Unlocked is not null).OrderByDescending(t => t.Unlocked).ToList();
            Shelf("Geschafft", won, most);
            Shelf("Noch offen", list.Where(t => t.Unlocked is null).OrderByDescending(t => t.Percent ?? -1).ToList(), most - won.Count);
            host.Content = new ScrollViewer { Content = shelves, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };

            rarest.Children.Clear();
            if (won.Where(t => t.Percent is not null).MinBy(t => t.Percent) is not { } best) return;
            rarest.Children.AddRange([Ui.Text("Deine seltenste", 21, Skin.Muted), Ui.Text(best.Name, 27, GoldText, FontWeight.SemiBold, 400), Ui.Text($"Nur {best.Percent:0.#} % haben sie", 21, Skin.Muted)]);
        }
        Fill();

        var right = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Children = { host, detail } };
        Grid.SetRow(detail, 1);
        Grid.SetColumn(right, 1);
        var me = Push(new Panel
        {
            Background = Ui.Brush(bg),
            Children =
            {
                hero, shade, new Ambient(Skin),
                new Grid { ColumnDefinitions = new ColumnDefinitions("400,*"), ColumnSpacing = 60, Margin = new Thickness(100, 70, 95, 90), ClipToBounds = true, Children = { left, right } },
                OverlayHints((PadAction.Back, "Zurück"))
            }
        });
        // Die Seltenheit kommt aus dem Netz nach
        var rated = await Model.WithRarity(g, list);
        if (ReferenceEquals(rated, list) || _overlays.Count == 0 || _overlays[^1] != me) return;
        list = rated;
        var key = Nav.Current?.Key;
        Fill();
        UpdateLayout();
        Nav.FocusKey(key);
    }

    private Color GoldText => Skin.Light ? Color.Parse("#96690A") : Gold;

    private NavItem TrophyTile(Trophy t, Action tell)
    {
        var won = t.Unlocked is not null;
        var secret = t.Hidden && !won;
        var face = new Panel { Children = { Ui.Icon(secret ? "lock" : "trophy", 44, won ? Gold : Skin.Muted).At(HorizontalAlignment.Center, VerticalAlignment.Center) } };
        if ((won ? t.Icon : t.IconGray) is { } url && !secret && Model.Config.OnlineInfo) LoadInto(face, url, 128);
        var name = Ui.Text(secret ? "Geheime Trophäe" : t.Name, 22, won ? Skin.Text : Skin.Muted, FontWeight.SemiBold, 262);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var rate = Ui.Text(t.Percent is { } p ? $"{p:0.#} %" : "", 19, t.Rare ? GoldText : Skin.Muted, t.Rare ? FontWeight.SemiBold : FontWeight.Normal);
        rate.HorizontalAlignment = HorizontalAlignment.Center;
        var frame = new Border
        {
            Width = 96, Height = 96, CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 14)), ClipToBounds = true, Background = Ui.Brush(won ? Gold : Skin.Muted, 0.14), Child = face, Opacity = won ? 1 : 0.6,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        // Seltene leuchten
        var glow = new Border { CornerRadius = frame.CornerRadius, HorizontalAlignment = HorizontalAlignment.Center, Child = frame, BoxShadow = won && t.Rare ? BoxShadows.Parse("0 0 26 2 #B0E8B33C") : default };
        var item = new NavItem
        {
            Key = "trophy:" + t.Id, Group = "overlay", Width = 301, Height = 206, CornerRadius = new CornerRadius(Math.Min(Skin.Radius, 18)), BorderThickness = new Thickness(4), Confirm = () => { }, OnFocus = tell,
            Child = Ui.Column(8, glow, Ui.Column(0, name, rate)).At(HorizontalAlignment.Center, VerticalAlignment.Center)
        };
        item.Look = on => { item.Background = on ? Ui.Brush(Solid) : Ui.Brush(Skin.Light ? Colors.White : Skin.Panel, Skin.Light ? 0.7 : 0.6); item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; };
        item.Look(false);
        return item;
    }

    // ---------- Galerie ----------

    public void ShowGallery(Game? only = null, string? focus = null)
    {
        const int most = 150;
        var all = Model.Demo && Captures.Root is null ? [] : Captures.List(only?.Title);
        Overlay? me = null;
        void Reopen(string? key) { Remove(me!); ShowGallery(only, key); }
        if (all.Count == 0)
        {
            Menu("Galerie", "Noch keine Aufnahmen" + (only is null ? "" : $" aus {only.Title}") + ".\n\nIm Spiel: Share-Taste kurz drücken für einen Screenshot, lange für einen Clip. Auf der Tastatur Strg+Alt+S und Strg+Alt+R, oder über das Schnellmenü.", [("OK", null, () => { })], 760);
            return;
        }
        var shown = all.Take(most).ToList();
        var grid = new WrapPanel { ItemSpacing = 16, LineSpacing = 16 };
        foreach (var c in shown)
        {
            var picture = new Panel { Background = Ui.Brush(Skin.Muted, 0.15) };
            LoadInto(picture, c.Clip ? "clip:" + c.File : c.File, 480);
            var label = new Border
            {
                Background = Ui.Brush(Colors.Black, 0.6), Padding = new Thickness(12, 6), VerticalAlignment = VerticalAlignment.Bottom,
                Child = Ui.Row(10, Ui.Icon(c.Clip ? "play" : "camera", 18, Colors.White, c.Clip), Ui.Text(only is null ? c.Game : c.Taken.ToString("d. MMM yyyy, HH:mm"), 18, Colors.White, maxWidth: 340))
            };
            var item = new NavItem
            {
                Key = c.File, Group = "overlay", Width = 418, Height = 238, BorderThickness = new Thickness(5), CornerRadius = new CornerRadius(12), Confirm = () => View(shown, c, Reopen),
                Child = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = new Panel { Children = { picture, label } } }
            };
            item.Look = on => item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            item.Look(false);
            grid.Children.Add(item);
        }
        int clips = all.Count(c => c.Clip), shots = all.Count - clips;
        var parts = new[] { shots == 0 ? null : shots == 1 ? "1 Screenshot" : $"{shots} Screenshots", clips == 0 ? null : clips == 1 ? "1 Clip" : $"{clips} Clips" };
        var head = Ui.Column(4, Ui.Text(only is null ? "Galerie" : $"Galerie: {only.Title}", 46, Skin.Text, Skin.TitleWeight, 1500),
            Ui.Text(string.Join(" und ", parts.OfType<string>()) + (all.Count > most ? $", die neuesten {most} sind zu sehen" : ""), 23, Skin.Muted));
        foreach (var line in head.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        head.Margin = new Thickness(5, 0, 0, 24);
        var scroll = new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
        Grid.SetRow(scroll, 1);
        me = Push(new Panel
        {
            Background = Ui.Brush(Color.FromRgb(Skin.BgBottom.R, Skin.BgBottom.G, Skin.BgBottom.B)),
            Children = { new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(100, 60, 90, 80), ClipToBounds = true, Children = { head, scroll } }, OverlayHints((PadAction.Confirm, "Ansehen"), (PadAction.Menu, "Mehr"), (PadAction.Back, "Schließen")) }
        }, handle: a =>
        {
            if (a != PadAction.Menu || shown.FirstOrDefault(c => c.File == Nav.Current?.Key) is not { } c) return false;
            var next = shown.SkipWhile(x => x != c).Skip(1).FirstOrDefault() ?? shown.TakeWhile(x => x != c).LastOrDefault();
            CaptureMenu(c, () => Reopen(next?.File));
            return true;
        });
        if (focus is not null) Nav.FocusKey(focus);
    }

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
            options.Add(($"Als Hintergrund von {game.Title}", "image", () =>
            {
                try { Model.SetArt(game, true, c.File); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Das Bild ließ sich nicht kopieren: " + e.Message); return; }
                game.NotifyArt();
                Toast($"{game.Title} hat einen neuen Hintergrund");
            }));
        options.Add(("Im Explorer zeigen", "folder", () => { Minimize?.Invoke(); WindowsTools.Reveal(c.File); }));
        options.Add(("In den Papierkorb", "trash", async () =>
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
            Toast("Die Datei ließ sich nicht löschen" + error);
        }));
        options.Add(("Schließen", null, () => { }));
        Menu(c.Game, $"{(c.Clip ? "Clip" : "Screenshot")} vom {c.Taken:d. MMMM yyyy, HH:mm} Uhr", options);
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
                ? OverlayHints(Skin.Get("ps5"), (PadAction.Confirm, "Pause"), (PadAction.PrevTab, ""), (PadAction.NextTab, "10 Sek. springen"), (PadAction.PrevFilter, ""), (PadAction.NextFilter, "Blättern"), (PadAction.Menu, "Mehr"), (PadAction.Back, "Zurück"))
                : OverlayHints(Skin.Get("ps5"), (PadAction.PrevFilter, ""), (PadAction.NextFilter, "Blättern"), (PadAction.Menu, "Mehr"), (PadAction.Back, "Zurück")));
            time.Text = $"{c.Game}, {c.Taken:d. MMMM yyyy}";
            if (!c.Clip) { Fit(stage, c.File); return; }
            try { player = new ClipPlayer(c.File); }
            catch (Exception e) when (e is SharpGen.Runtime.SharpGenException or IOException or DllNotFoundException) { stage.Children.Add(Ui.Text("Dieser Clip lässt sich nicht abspielen.", 28, Colors.White).At(HorizontalAlignment.Center, VerticalAlignment.Center)); return; }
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
            mine.Ended += () => Dispatcher.UIThread.Post(() => { if (player == mine) time.Text = $"{c.Game}, zu Ende"; });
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
        if (Model.Config.IdleMinutes is > 0 and var minutes && Quiet && (IsWindowActive || Model.Demo) && DateTime.UtcNow - _touched > TimeSpan.FromMinutes(minutes)) StartDream();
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
        if (year.Empty) { Ask($"Dein Jahr {number}", "Dafür fehlen noch Zahlen. Spiel ein bisschen, Gameview zählt ab jetzt jeden Tag mit.", ("OK", () => { })); return; }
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
                    Toast("Gespeichert. Du findest das Bild in der Galerie.");
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Toast("Speichern ging nicht: " + e.Message); }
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
        Toast($"Dein Jahr {number} ist da. Du findest es über die Menü-Taste.");
    }

    // ---------- Profile ----------

    public void ShowProfiles()
    {
        if (Model.Session.Phase != SessionPhase.Idle) { Toast("Das Profil lässt sich wechseln, sobald das Spiel beendet ist"); return; }
        var profiles = Core.Profiles.All(Model.Config);
        Overlay? me = null;
        NavItem Face(string key, string label, Control picture, Action confirm)
        {
            var text = Ui.Text(label, 27, Skin.Text, FontWeight.Medium, 220);
            text.HorizontalAlignment = picture.HorizontalAlignment = HorizontalAlignment.Center;
            var ring = new Border { CornerRadius = new CornerRadius(110), BorderThickness = new Thickness(7), Padding = new Thickness(6), Child = picture, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = Ui.Scale(1), Transitions = [Ui.Move()] };
            var item = new NavItem { Key = key, Group = "overlay", Width = 240, CornerRadius = new CornerRadius(Skin.Id == "ps4" ? 2 : 34), Padding = new Thickness(0, 14), Confirm = confirm, Child = Ui.Column(16, ring, text) };
            item.Look = on => { ring.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; ring.RenderTransform = Ui.Scale(on ? 1.06 : 0.94); text.Opacity = on ? 1 : 0.7; };
            item.Look(false);
            return item;
        }
        var row = new WrapPanel { ItemSpacing = 20, LineSpacing = 30, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 1800 };
        foreach (var p in profiles) row.Children.Add(Face("profile:" + p.Id, p.Name, Avatar(180, p.Name, p.Picture, p.Color), () => { Remove(me!); UseProfile(p.Id); }));
        if (profiles.Count < Config.MaxProfiles)
            row.Children.Add(Face("profile:new", "Neues Profil", new Border { Width = 180, Height = 180, CornerRadius = new CornerRadius(90), Background = Ui.Brush(Skin.Muted, 0.25), Child = Ui.Icon("plus", 64, Skin.Text).At(HorizontalAlignment.Center, VerticalAlignment.Center) },
                () => ShowKeyboard("Name", "", name =>
                {
                    string? id = null;
                    Model.Store.Update(c => id = Core.Profiles.Add(c, name)?.Id);
                    Remove(me!);
                    if (id is null) return;
                    UseProfile(id);
                    ChooseSkin(); // ein neues Profil sucht sich gleich seine Welt aus
                })));
        var title = Ui.Text("Wer spielt?", 64, Skin.Text, Skin.TitleWeight);
        var note = Ui.Text("Jedes Profil hat eigenen Skin, Favoriten, Ordner und Spielzeit.", 25, Skin.Muted);
        title.HorizontalAlignment = note.HorizontalAlignment = HorizontalAlignment.Center;
        note.Margin = new Thickness(0, 0, 0, 40);
        me = Push(new Panel
        {
            Background = Ui.Brush(Color.FromRgb(Skin.BgBottom.R, Skin.BgBottom.G, Skin.BgBottom.B)),
            Children = { new Ambient(Skin), Ui.Column(12, title, note, row).At(HorizontalAlignment.Center, VerticalAlignment.Center), OverlayHints((PadAction.Confirm, "Auswählen"), (PadAction.Menu, "Löschen"), (PadAction.Back, "Schließen")) }
        }, handle: a =>
        {
            if (a != PadAction.Menu || profiles.FirstOrDefault(p => "profile:" + p.Id == Nav.Current?.Key) is not { } p) return false;
            if (p.Id == Model.Config.ProfileId) { Toast("Das aktive Profil lässt sich nicht löschen. Wechsle vorher in ein anderes."); return true; }
            Ask($"Profil „{p.Name}“ löschen?", "Favoriten, Ordner und Spielzeit dieses Profils sind dann weg. Die Spiele bleiben installiert.",
                ("Löschen", () => { Model.RemoveProfile(p.Id); Remove(me!); ShowProfiles(); }), ("Abbrechen", () => { }));
            return true;
        });
        Nav.FocusKey("profile:" + Model.Config.ProfileId);
        Style.Cascade(Skin, row.Children);
    }

    private void UseProfile(string id)
    {
        if (id == Model.Config.ProfileId || !Model.SwitchProfile(id)) return;
        CloseKeyboard();
        Skin = Skin.Get(Model.Config.Skin);
        _tab = 0;
        BuildAll();
        Toast($"Hallo, {Model.Config.ProfileName}!");
    }

    // ---------- Ordner mit alten Spielen ----------

    public void EditRomFolders()
    {
        var options = Model.Config.RomFolders.Take(7).Select(f => ($"{f} entfernen", (string?)"trash", (Action)(() => { Model.Store.Update(c => c.RomFolders.Remove(f)); Rebuild(); Rescan(); }))).ToList();
        options.Insert(0, ("Ordner hinzufügen", "plus", async () =>
        {
            if (Model.Demo || TopLevel.GetTopLevel(this) is not { } top) return;
            var chosen = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Ordner mit alten Spielen" });
            if (chosen.FirstOrDefault()?.TryGetLocalPath() is not { } folder) return;
            Model.Store.Update(c => { if (!c.RomFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) c.RomFolders.Add(folder); });
            Rebuild();
            Rescan();
        }));
        options.Add(("Schließen", null, () => { }));
        Menu("Ordner mit alten Spielen", "Am besten liegt darin je Konsole ein Unterordner, etwa „snes“ oder „ps2“.", options, 900);
    }
}
