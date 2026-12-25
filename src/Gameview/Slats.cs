using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Gameview.Core;
using SkiaSharp;

namespace Gameview;

/// <summary>Felder nebeneinander. Das gewählte öffnet sich, die anderen rücken zusammen.</summary>
internal sealed class Slats : Panel, IShelf
{
    private sealed class Slat(NavItem item, Control closed, Panel open, Pane? pane, double weight)
    {
        public readonly NavItem Item = item;
        public readonly Control Closed = closed;
        public readonly Panel Open = open;
        public readonly Pane? Pane = pane;
        public readonly double Weight = weight;
        public Glide Width = new(0), Openness = new(0);
        public double Wait;
    }

    private readonly double _room, _open, _most;
    private readonly List<Slat> _slats = [];
    private readonly Ground _ground;
    private int _at;

    /// <param name="open">Breite des offenen Felds.</param>
    /// <param name="most">Breiter als so werden geschlossene nicht.</param>
    public Slats(double room, double height, double open, double most = double.PositiveInfinity)
    {
        (_room, _open, _most, Width, Height, ClipToBounds) = (room, open, most, room, height, true);
        Children.Add(_ground = new Ground(this));
    }

    public NavItem? Selected => _slats.Count == 0 ? null : _slats[_at].Item;

    /// <param name="closed">Was der schmale Streifen zeigt.</param>
    /// <param name="open">Was das offene Feld zeigt, je nachdem, ob es gerade angewählt ist.</param>
    /// <param name="fill">Farbe des offenen Felds, sonst Papier.</param>
    /// <param name="pane">Bild hinter dem Feld.</param>
    /// <param name="weight">Wie breit das geschlossene Feld im Verhältnis zu den anderen ist. 0: alle gleich.</param>
    public void Add(NavItem item, Control closed, Func<bool, Control> open, Color? fill = null, Pane? pane = null, double weight = 0)
    {
        (item.Shelf, item.Framed, item.ClipToBounds, item.CornerRadius, item.BorderThickness) = (this, false, true, default, default);
        (item.Width, item.Height, item.Padding) = (double.NaN, double.NaN, default);
        var body = new Panel { Width = _open, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, Opacity = 0 };
        var slat = new Slat(item, closed, body, pane, weight);
        item.Child = new Panel { Children = { closed, body } };
        if (pane is null) item.Transitions = [new BrushTransition { Property = Border.BackgroundProperty, Duration = Ui.Span(150) }];
        item.Look = on =>
        {
            body.Children.Clear();
            body.Children.Add(open(on));
            if (pane is null) item.Background = Ui.Brush(on ? fill ?? Blick.Bone : Blick.Coal);
        };
        item.Look(false);
        if (pane is not null) { pane.Changed += _ground.Wake; pane.Want(true, false); }
        _slats.Add(slat);
        Children.Add(item);
    }

    /// <summary>Nach dem letzten Feld aufrufen. Die Felder gehen dann nacheinander auf.</summary>
    public Slats Begin(int at = 0)
    {
        _at = Math.Clamp(at, 0, Math.Max(0, _slats.Count - 1));
        Aim();
        foreach (var (i, s) in _slats.Index())
            if (Ui.Calm) { s.Width.Jump(s.Width.To); s.Openness.Jump(s.Openness.To); }
            else s.Wait = 0.02 + 0.03 * Math.Abs(i - _at);
        return this;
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
        item.SetFocused(true);
        _ground.Wake();
    }

    private void Aim()
    {
        var others = _slats.Count - 1;
        var closed = others == 0 ? 0 : Math.Min(_most, (_room - _open - others * Blick.Gap) / others);
        // Schmaler als so sieht man vom Bild nichts mehr
        var least = Math.Min(24, closed * 0.6);
        var sum = _slats.Where((_, i) => i != _at).Sum(s => s.Weight);
        foreach (var (i, s) in _slats.Index()) (s.Width.To, s.Openness.To) = (i == _at ? _open : sum <= 0 ? closed : least + (closed - least) * others * s.Weight / sum, i == _at ? 1 : 0);
    }

    protected override Size MeasureOverride(Size available)
    {
        _ground.Measure(new Size(Width, Height));
        foreach (var s in _slats) s.Item.Measure(new Size(Math.Max(1, s.Width.To), Height));
        return new Size(Width, Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _ground.Arrange(new Rect(0, 0, Width, Height));
        var x = 0.0;
        foreach (var s in _slats)
        {
            s.Item.Arrange(new Rect(x, 0, Math.Max(1, s.Width.At), Height));
            x += s.Width.At + Blick.Gap;
        }
        return final;
    }

    /// <summary>Hält die Bewegung in Gang und zeichnet die Bilder hinter den Feldern.</summary>
    private sealed class Ground(Slats slats) : Animated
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
            _moving = false;
            foreach (var s in slats._slats)
            {
                if ((s.Wait -= dt) > 0) { _moving = true; continue; }
                _moving |= s.Width.Step(dt, 17) | s.Openness.Step(dt, 17);
                s.Closed.Opacity = Math.Clamp(1 - s.Openness.At * 2.4, 0, 1);
                s.Open.Opacity = Math.Clamp(s.Openness.At * 1.9 - 0.9, 0, 1);
            }
            slats.InvalidateArrange();
            InvalidateVisual();
        }

        public override void Render(DrawingContext g)
        {
            var list = new List<(Pane, SKRect, SKSize, float, float)>();
            var x = 0.0;
            foreach (var s in slats._slats)
            {
                var w = s.Width.At;
                if (s.Pane is { } pane && w > 0.5) list.Add((pane, new SKRect((float)x, 0, (float)(x + w), (float)slats.Height), new SKSize((float)slats._open, (float)slats.Height), (float)s.Openness.At, 0.6f));
                x += w + Blick.Gap;
            }
            if (list.Count > 0) g.Custom(new PaneDraw(new Rect(0, 0, slats.Width, slats.Height), list));
        }
    }
}

/// <summary>Ein Bild, das aufgeht, sobald es etwas zu zeigen gibt, und sich sonst zu einem Strich schließt.</summary>
internal sealed class Shutter : Animated
{
    private Pane? _pane, _next;
    private Glide _open;
    private bool _moving = true;
    private double _before;
    private readonly Rect? _from;

    /// <param name="from">Von dort aus geht es auf, sonst aus der eigenen Mitte.</param>
    public Shutter(Rect? from = null) => (_from, _open) = (from, new Glide(0));

    /// <summary>Wohin sich das Bild schließt: 0 an den linken Rand, 1 an den rechten.</summary>
    public double Hinge { get; init; } = 0.5;
    /// <summary>Wie zügig es aufgeht.</summary>
    public double Pace { get; init; } = 9;
    /// <summary>Bleibt grau.</summary>
    public bool Gray { get; init; }

    public void Show(Pane? pane)
    {
        if (_pane is null || Ui.Calm) Take(pane); else (_next, _open.To) = (pane, 0);
        _moving = true;
    }

    private void Take(Pane? pane)
    {
        if (_pane is not null) _pane.Changed -= Wake;
        (_pane, _next) = (pane, null);
        if (pane is not null) { pane.Changed += Wake; pane.Want(true, true); }
        _open.To = pane is null ? 0 : 1;
    }

    private void Wake() => _moving = true;

    protected override void Frame()
    {
        var now = Time;
        var dt = Math.Clamp(now - _before, 0, 0.05);
        _before = now;
        if (!_moving) return;
        // Das Bild geht erst auf, wenn es da ist
        _moving = _pane?.Small is null && _open.To > 0 ? false : _open.Step(dt, _open.To > 0 ? Pace : Pace * 2.4);
        if (_pane?.Large is not null && _pane.Sharp < 1) { _pane.Sharp = Ui.Calm ? 1 : Math.Min(1, _pane.Sharp + dt * 4); _moving = true; }
        if (_open.To == 0 && _open.At < 0.02 && _next is { } next) { Take(next); _moving = true; }
        InvalidateVisual();
    }

    public override void Render(DrawingContext g)
    {
        if (_pane is null) return;
        var (w, h, t) = (Bounds.Width, Bounds.Height, Math.Clamp(_open.At, 0, 1));
        var from = _from ?? new Rect(w * Hinge, 0, 0, h);
        var slit = new SKRect((float)(from.X * (1 - t)), (float)(from.Y * (1 - t)), (float)(from.Right + (w - from.Right) * t), (float)(from.Bottom + (h - from.Bottom) * t));
        g.Custom(new PaneDraw(new Rect(0, 0, w, h), [(_pane, slit, new SKSize((float)w, (float)h), Gray ? 0 : 1, 0.7f)]));
    }
}

/// <summary>Das Bild eines Spiels, in Spalten geschnitten: jede Trophäe öffnet eine davon.</summary>
internal sealed class Mosaic : Panel, IWall
{
    private sealed class Piece(NavItem item, bool won)
    {
        public readonly NavItem Item = item;
        public readonly bool Won = won;
        public Glide Width = new(0);
        public double Light = won ? 0.86 : 0;
        public double Wait;
    }

    private readonly Pane _pane;
    private readonly List<Piece> _pieces = [];
    private readonly Glass _glass;
    private readonly double _width;
    private int _per = 1, _at = -1;

    public Mosaic(Game game, double width, double height)
    {
        (_pane, _width, Width, Height) = (new Pane(game), width, width, height);
        Children.Add(_glass = new Glass(this));
        _pane.Changed += _glass.Wake;
        _pane.Want(true, true);
    }

    public void Add(NavItem item, bool won)
    {
        (item.Wall, item.Framed) = (this, false);
        var piece = new Piece(item, won);
        var focus = item.OnFocus;
        item.OnFocus = () => { _at = _pieces.IndexOf(piece); Aim(); focus?.Invoke(); };
        item.Look = _ => _glass.Wake();
        _pieces.Add(piece);
        Children.Add(item);
    }

    private int Rows => (_pieces.Count + _per - 1) / _per;

    /// <summary>Nach dem letzten Stück aufrufen.</summary>
    public Mosaic Begin()
    {
        // Wird es eng, kommen Reihen dazu
        var rows = Math.Clamp((int)Math.Ceiling(_pieces.Count / 34.0), 1, 6);
        _per = Math.Max(1, (int)Math.Ceiling(_pieces.Count / (double)rows));
        Aim();
        foreach (var (i, p) in _pieces.Index()) { p.Width.Jump(p.Width.To); p.Wait = Ui.Calm ? 0 : 0.05 + 0.9 * i / _pieces.Count; }
        return this;
    }

    public NavItem? Next(NavItem item, PadAction dir)
    {
        var i = _pieces.FindIndex(p => p.Item == item);
        var next = i + dir switch { PadAction.Left => -1, PadAction.Right => 1, PadAction.Up => -_per, _ => _per };
        if (dir == PadAction.Down && next >= _pieces.Count && i / _per < Rows - 1) next = _pieces.Count - 1;
        return next >= 0 && next < _pieces.Count ? _pieces[next].Item : null;
    }

    private double Gap => _per > 24 ? 4 : Blick.Gap;

    private void Aim()
    {
        for (var row = 0; row < Rows; row++)
        {
            var count = Math.Min(_per, _pieces.Count - row * _per);
            var room = _width - (count - 1) * Gap;
            var even = room / count;
            var wide = _at / _per == row && _at >= 0 && count > 1 ? Math.Max(even * 1.5, 230) : even;
            for (var i = 0; i < count; i++) _pieces[row * _per + i].Width.To = row * _per + i == _at ? wide : _at >= 0 && _at / _per == row && count > 1 ? (room - wide) / (count - 1) : even;
        }
        InvalidateArrange();
        _glass.Wake();
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (var c in Children) c.Measure(new Size(Width, Height));
        return new Size(Width, Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _glass.Arrange(new Rect(0, 0, Width, Height));
        var tall = (Height - (Rows - 1) * Gap) / Rows;
        var x = 0.0;
        for (var i = 0; i < _pieces.Count; i++)
        {
            if (i % _per == 0) x = 0;
            _pieces[i].Item.Arrange(new Rect(x, i / _per * (tall + Gap), _pieces[i].Width.To, tall));
            x += _pieces[i].Width.To + Gap;
        }
        return final;
    }

    private sealed class Glass(Mosaic all) : Animated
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
            _moving = false;
            foreach (var p in all._pieces)
            {
                if ((p.Wait -= dt) > 0) { _moving = true; continue; }
                _moving |= p.Width.Step(dt, 17);
            }
            if (all._pane.Large is not null && all._pane.Sharp < 1) { all._pane.Sharp = Ui.Calm ? 1 : Math.Min(1, all._pane.Sharp + dt * 4); _moving = true; }
            InvalidateVisual();
        }

        public override void Render(DrawingContext g)
        {
            if (all._pane.Small is null) return;
            var list = new List<(SKRect, bool Won, bool On)>();
            var (rows, gap) = (all.Rows, all.Gap);
            var tall = (all.Height - (rows - 1) * gap) / rows;
            var x = 0.0;
            foreach (var (i, p) in all._pieces.Index())
            {
                if (i % all._per == 0) x = 0;
                var (w, y) = (p.Width.At, i / all._per * (tall + gap));
                // Geschaffte gehen beim Öffnen der Seite nacheinander auf
                var born = Ui.Calm ? 1 : 1 - Math.Pow(1 - Math.Clamp(-p.Wait * 3, 0, 1), 3);
                if (p.Wait <= 0) list.Add((new SKRect((float)(x + w / 2 * (1 - born)), (float)y, (float)(x + w - w / 2 * (1 - born)), (float)(y + tall)), p.Won, p.Item.Focused));
                if (born < 1) _moving = true;
                x += w + gap;
            }
            g.Custom(new MosaicDraw(new Rect(0, 0, all.Width, all.Height), all._pane, list));
        }
    }

    /// <summary>Jedes Stück ist ein Fenster auf dasselbe Bild dahinter.</summary>
    private sealed class MosaicDraw(Rect bounds, Pane pane, List<(SKRect Slit, bool Won, bool On)> list) : Avalonia.Rendering.SceneGraph.ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(Avalonia.Rendering.SceneGraph.ICustomDrawOperation? other) => false;
        public void Dispose() { }
        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<Avalonia.Skia.ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            var canvas = lease.SkCanvas;
            var all = new SKRect(0, 0, (float)bounds.Width, (float)bounds.Height);
            foreach (var part in list.GroupBy(p => (p.Won, p.On)))
            {
                using var slits = new SKPath();
                foreach (var p in part) slits.AddRect(p.Slit);
                canvas.Save();
                canvas.ClipPath(slits, SKClipOperation.Intersect, true);
                var (open, light) = part.Key switch { (true, true) => (1f, 1f), (true, false) => (0.8f, 0.45f), (false, true) => (0f, 0.42f), _ => (0f, 0.13f) };
                pane.Draw(canvas, all, all.Size, open, light);
                canvas.Restore();
            }
        }
    }
}
