using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Gameview.Core;
using SkiaSharp;

namespace Gameview;

/// <summary>Ein Bild, das durch einen Spalt zu sehen ist: grau und dunkel, solange er zu ist, in voller Farbe, wenn er sich öffnet.</summary>
internal sealed class Pane
{
    private readonly string? _file;
    public Game Game { get; } = null!;

    public Pane(Game game) => Game = game;
    /// <param name="file">Ein einzelnes Bild, das zu keinem Spiel gehört.</param>
    public Pane(string file) => _file = file;

    public Blick.Shot? Small, Large;
    public double Sharp; // wie weit das scharfe Bild schon übernommen hat
    private string? _small, _large;

    public event Action? Changed;

    /// <param name="wide">Querbild bevorzugen, sonst das Cover.</param>
    public async void Want(bool wide, bool sharp, int small = 640)
    {
        var game = Game;
        var source = _file ?? (wide ? game.HeroImage ?? game.CoverImage : game.CoverImage ?? game.HeroImage);
        if (source is null) { Small ??= wide ? Blick.Poster(game) : Blick.Cover(game, Blick.Poster(game)); return; }
        var untitled = _file is null && !wide && game.CoverImage is null;
        if (_small != source)
        {
            _small = source;
            var shot = await Blick.Load(source, small);
            if (_small != source) return;
            if (shot is null && _file is not null) return;
            shot ??= Blick.Poster(game);
            Small = untitled ? Blick.Cover(game, shot) : shot;
            Changed?.Invoke();
        }
        if (!sharp || _large == source) return;
        _large = source;
        var full = await Blick.Load(source, 1920);
        if (_large != source || full is null) return;
        (Large, Sharp) = (full, 0);
        Changed?.Invoke();
    }

    public void Forget() { (Small, Large, _small, _large, Sharp) = (null, null, null, null, 0); }

    /// <summary>Hochformat ohne Querbild steht ganz im geöffneten Spalt, auf einer Fläche in seiner Farbe.</summary>
    private static bool Upright(SKImage image, SKRect open) => image.Width < image.Height * 0.9f && open.Width > open.Height * 0.9f;

    /// <param name="slit">Was zu sehen ist.</param>
    /// <param name="size">Größe des ganz geöffneten Spalts, danach richtet sich der Maßstab.</param>
    /// <param name="open">0 zu, 1 offen.</param>
    /// <param name="light">Helligkeit, solange er zu ist.</param>
    public void Draw(SKCanvas canvas, SKRect slit, SKSize size, float open, float light)
    {
        if (slit.Width < 0.5f || slit.Height < 0.5f || Small is not { } small) return;
        canvas.Save();
        canvas.ClipRect(slit, SKClipOperation.Intersect, true);
        using var filter = open > 0.995f ? null : Tone(open, light);
        using var paint = new SKPaint { ColorFilter = filter };
        if (Large is null || Sharp < 1) One(small, 1);
        if (Large is { } large && Sharp > 0) One(large, Sharp);
        canvas.Restore();

        void One(Blick.Shot shot, double alpha)
        {
            var image = shot.Image;
            paint.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(alpha, 0, 1)));
            float scale, x, y;
            if (Upright(image, new SKRect(0, 0, size.Width, size.Height)))
            {
                scale = size.Height / image.Height;
                using var field = new SKPaint { Color = shot.Tint, ColorFilter = filter };
                field.Color = field.Color.WithAlpha(paint.Color.Alpha);
                canvas.DrawRect(slit, field);
                x = slit.MidX - image.Width * scale / 2;
            }
            else
            {
                scale = Math.Max(size.Width / image.Width, size.Height / image.Height);
                // Zu zeigt der Spalt die spannendste Stelle, offen das ganze Bild
                var center = shot.Focus + (0.5f - shot.Focus) * open;
                var half = slit.Width / (image.Width * scale) / 2;
                x = slit.MidX - image.Width * scale * Math.Clamp(center, Math.Min(0.5f, half), Math.Max(0.5f, 1 - half));
            }
            y = slit.Top - (image.Height * scale - size.Height) * 0.42f;
            canvas.DrawImage(image, new SKRect(0, 0, image.Width, image.Height), new SKRect(x, y, x + image.Width * scale, y + image.Height * scale), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Nearest), paint);
        }
    }

    /// <summary>Von dunklem Grau zu voller Farbe.</summary>
    private static SKColorFilter Tone(float color, float light)
    {
        var k = light + (1 - light) * color;
        float r = 0.3f * (1 - color), g = 0.59f * (1 - color), b = 0.11f * (1 - color);
        return SKColorFilter.CreateColorMatrix(
        [
            (r + color) * k, g * k, b * k, 0, 0,
            r * k, (g + color) * k, b * k, 0, 0,
            r * k, g * k, (b + color) * k, 0, 0,
            0, 0, 0, 1, 0
        ]);
    }
}

/// <summary>Zeichnet Spalten in einem Rutsch.</summary>
internal sealed class PaneDraw(Rect bounds, IReadOnlyList<(Pane Pane, SKRect Slit, SKSize Size, float Open, float Light)> list) : ICustomDrawOperation
{
    public Rect Bounds => bounds;
    public bool HitTest(Point p) => false;
    public bool Equals(ICustomDrawOperation? other) => false;
    public void Dispose() { }
    public void Render(ImmediateDrawingContext context)
    {
        if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
        using var lease = feature.Lease();
        foreach (var (pane, slit, size, open, light) in list) pane.Draw(lease.SkCanvas, slit, size, open, light);
    }
}

/// <summary>Eine Bewegung, die sich ohne Überschwingen einem Ziel nähert.</summary>
internal struct Glide(double at)
{
    public double At = at, Speed, To = at;

    /// <returns>Ob noch etwas in Bewegung ist.</returns>
    public bool Step(double dt, double pace = 15)
    {
        if (Ui.Calm) { (At, Speed) = (To, 0); return false; }
        for (var left = dt; left > 0; left -= 1 / 120.0)
        {
            var d = Math.Min(left, 1 / 120.0);
            Speed += (pace * pace * (To - At) - 2 * pace * Speed) * d;
            At += Speed * d;
        }
        if (Math.Abs(To - At) > 0.0008 * Math.Max(1, Math.Abs(To)) || Math.Abs(Speed) > 0.01) return true;
        (At, Speed) = (To, 0);
        return false;
    }

    public void Jump(double to) => (At, To, Speed) = (to, to, 0);
}

/// <summary>Das Band der Startseite: oben die Spalten, darunter läuft die Zeile der Titel mit.</summary>
internal sealed class Band : Panel, IShelf
{
    private sealed class Slat(Pane pane, NavItem item)
    {
        public readonly Pane Pane = pane;
        public readonly NavItem Item = item;
        public Glide Width = new(Blick.Closed), Open = new(0), Born = new(0);
        public double Wait;
    }

    private const double OpenWidth = 1010, Text = 112;
    private readonly List<Slat> _slats = [];
    private readonly Strip _strip;
    private readonly double _height, _words;
    private Glide _scroll = new(0);
    private int _at;

    public NavItem? Selected => _slats.Count == 0 ? null : _slats[_at].Item;

    /// <param name="height">Höhe der Bilder.</param>
    /// <param name="words">Höhe der Titelzeile darunter.</param>
    public Band(double height, double words)
    {
        (_height, _words, Height, Background) = (height, words, height + words, Brushes.Transparent);
        Children.Add(_strip = new Strip(this));
        PointerWheelChanged += (_, e) =>
        {
            if (Selected is null || Neighbor(Selected, e.Delta.Y < 0 ? 1 : -1) is not { } next) return;
            Scrolled?.Invoke(next);
            e.Handled = true;
        };
    }

    public event Action<NavItem>? Scrolled;

    public void Add(Game game, NavItem item)
    {
        (item.Shelf, item.Framed) = (this, false);
        var slat = new Slat(new Pane(game), item);
        slat.Pane.Changed += _strip.Wake;
        game.ArtChanged += Reload;
        _slats.Add(slat);
        Children.Add(item);
    }

    private void Reload() { if (_slats.Count > 0) Load(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { base.OnDetachedFromVisualTree(e); foreach (var s in _slats) s.Pane.Game.ArtChanged -= Reload; }

    /// <summary>Erster Auftritt: Die Spalten gehen nacheinander auf. Sonst steht gleich alles.</summary>
    /// <param name="at">Welches Spiel offen ist.</param>
    public void Begin(int at, bool enter)
    {
        _at = Math.Clamp(at, 0, Math.Max(0, _slats.Count - 1));
        Aim();
        _scroll.Jump(_at);
        foreach (var (i, s) in _slats.Index())
        {
            if (enter && !Ui.Calm) { (s.Born.To, s.Wait) = (1, 0.03 + 0.045 * Math.Abs(i - _at)); continue; }
            s.Born.Jump(1);
            s.Width.Jump(s.Width.To);
            s.Open.Jump(s.Open.To);
        }
        Load();
    }

    public NavItem? Neighbor(NavItem item, int step)
    {
        var i = _slats.FindIndex(s => s.Item == item) + step;
        return i >= 0 && i < _slats.Count ? _slats[i].Item : null;
    }

    public void Select(NavItem item)
    {
        _at = Math.Max(0, _slats.FindIndex(s => s.Item == item));
        Aim();
        InvalidateArrange();
        item.SetFocused(true);
        Load();
        _strip.Wake();
    }

    /// <summary>So breit steht ein Spiel offen: Am Ende der Reihe rücken die letzten zusammen und füllen den Schirm.</summary>
    private double Room(int i)
    {
        var after = _slats.Count - 1 - i;
        var free = 1920 - Blick.Edge - OpenWidth;
        return after * (Blick.Closed + Blick.Gap) >= free ? OpenWidth : 1920 - Blick.Edge - after * (Side(i) + Blick.Gap);
    }

    /// <summary>Breite der geschlossenen Spalten rechts vom offenen.</summary>
    private double Side(int i)
    {
        var after = _slats.Count - 1 - i;
        return after == 0 ? Blick.Closed : Math.Clamp((1920 - Blick.Edge - OpenWidth) / after - Blick.Gap, Blick.Closed, 124);
    }

    private void Aim()
    {
        for (var i = 0; i < _slats.Count; i++)
        {
            _slats[i].Width.To = i == _at ? Room(i) : i < _at ? Blick.Closed : Side(_at);
            _slats[i].Open.To = i == _at ? 1 : 0;
        }
        _scroll.To = _at;
    }

    private async void Load()
    {
        var at = _at;
        for (var i = 0; i < _slats.Count; i++)
            if (i >= at - 3 && i <= at + 13) _slats[i].Pane.Want(true, false);
            else if (i < at - 12 || i > at + 26) _slats[i].Pane.Forget();
        // Scharf wird erst, wobei man stehen bleibt
        await Task.Delay(140);
        if (at == _at && at < _slats.Count) _slats[at].Pane.Want(true, true);
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (var c in Children) c.Measure(new Size(1920, Height));
        return new Size(0, Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _strip.Arrange(new Rect(0, 0, 1920, Height));
        // Klicken und Zielen richten sich danach, wo die Spalten zur Ruhe kommen
        var x = Blick.Edge - _at * (Blick.Closed + Blick.Gap);
        foreach (var s in _slats) { s.Item.Arrange(new Rect(x, 0, s.Width.To, _height)); x += s.Width.To + Blick.Gap; }
        return final;
    }

    private sealed class Strip(Band band) : Animated
    {
        private bool _moving = true;
        private double _before;
        public void Wake() => _moving = true;

        protected override void Frame()
        {
            var now = Time;
            var dt = Math.Clamp(now - _before, 0, 0.05);
            _before = now;
            if (!_moving) return;
            _moving = band._scroll.Step(dt);
            foreach (var s in band._slats)
            {
                if ((s.Wait -= dt) > 0) { _moving = true; continue; }
                _moving |= s.Born.Step(dt, 11);
                if (s.Born.At < 0.35 && s.Born.To == 1) { _moving = true; continue; }
                _moving |= s.Width.Step(dt) | s.Open.Step(dt, 13);
                if (s.Pane.Large is not null && s.Pane.Sharp < 1) { s.Pane.Sharp = Ui.Calm ? 1 : Math.Min(1, s.Pane.Sharp + dt * 5); _moving = true; }
            }
            InvalidateVisual();
        }

        public override void Render(DrawingContext g)
        {
            var slats = band._slats;
            if (slats.Count == 0) return;
            var h = (float)band._height;
            var list = new List<(Pane, SKRect, SKSize, float, float)>();
            var focused = slats[band._at].Item.Focused;
            var x = Blick.Edge - band._scroll.At * (Blick.Closed + Blick.Gap);
            foreach (var (i, s) in slats.Index())
            {
                var w = s.Width.At;
                if (x + w > 0 && x < 1920)
                {
                    var born = Math.Clamp(s.Born.At, 0, 1);
                    var middle = x + w / 2;
                    // Nach rechts verliert sich das Licht ein wenig
                    var light = 0.6 - 0.18 * Math.Clamp((middle - 1110) / 810, 0, 1);
                    list.Add((s.Pane, new SKRect((float)(middle - w / 2 * born), 0, (float)(middle + w / 2 * born), h), new SKSize((float)band.Room(i), h), (float)s.Open.At, (float)light));
                }
                x += w + Blick.Gap;
            }
            g.Custom(new PaneDraw(new Rect(0, 0, 1920, h), list));

            // Die Titel laufen mit: der offene breit, die anderen schmal
            x = 0.0;
            var shift = 0.0;
            var places = new List<(Slat, int, double, double)>();
            for (var i = Math.Max(0, (int)band._scroll.At - 1); i < slats.Count; i++)
            {
                var s = slats[i];
                var title = s.Pane.Game.Title;
                var (step, size) = Blick.Fit(title, Text, 1560);
                var open = Math.Clamp(s.Open.At, 0, 1);
                var (narrow, wide) = (Blick.Measure(title, 0, size), Blick.Measure(title, step, size));
                var width = narrow + (wide - narrow) * open + 52;
                places.Add((s, (int)Math.Round(step * open), size, x));
                // Der Anfang der Zeile gleitet um genau die Titel, die schon durch sind
                shift += Math.Clamp(band._scroll.At - i, 0, 1) * width;
                x += width;
                if (x - shift > 2000) break;
            }
            foreach (var (s, step, size, at) in places)
            {
                var px = Blick.Edge - Text * 0.045 + at - shift;
                if (px > 1920) break;
                var open = Math.Clamp(s.Open.At, 0, 1);
                var text = Blick.Set(s.Pane.Game.Title, step, size, Ui.Brush(Blick.Bone, (0.27 + 0.73 * open) * Math.Clamp(s.Born.At * 1.6 - 0.6, 0, 1)));
                if (px + text.Width < 0) continue;
                g.DrawText(text, new Point(px, h + 10 + band._words * 0.5 - text.Baseline * 0.64));
            }
        }
    }
}
