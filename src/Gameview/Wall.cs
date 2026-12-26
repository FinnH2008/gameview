using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Gameview.Core;
using SkiaSharp;

namespace Gameview;

/// <summary>Die Bibliothek von Gameview: eine Wand aus Bildern von Rand zu Rand. Das gewählte öffnet sich in seiner Reihe, die anderen rücken zusammen.</summary>
internal sealed class Wall : Panel, IWall
{
    private sealed class Cell(Pane pane, Pane? wide, NavItem item)
    {
        public readonly Pane Pane = pane;
        public readonly NavItem Item = item;
        /// <summary>Das Querbild, das beim Öffnen über das Cover blendet.</summary>
        public readonly Pane? Wide = wide;
        public Glide Width = new(0), Open = new(0);
        public double Born = 1;
    }

    private const double Whole = 1920;
    /// <summary>Kleine Bibliotheken bekommen größere Bilder und füllen so auch den Schirm.</summary>
    public int Columns { get; }
    private double RowHeight { get; }
    private double OpenWidth { get; }
    private double Rest => (Whole - (Columns - 1) * Blick.Gap) / Columns;
    private readonly List<Cell> _cells = [];
    private readonly Sheet _sheet;
    private int _at = -1;
    /// <summary>Was gerade zu sehen ist, von oben gemessen.</summary>
    private (double From, double To) _seen = (0, 1080);

    public Wall(int games) : this(games <= 16 ? 8 : 10, games <= 16 ? 354 : 282, games <= 16 ? 540 : 430) { }

    public Wall(int columns, double height, double open)
    {
        (Columns, RowHeight, OpenWidth) = (columns, height, open);
        (Background, VerticalAlignment) = (Brushes.Transparent, Avalonia.Layout.VerticalAlignment.Top);
        Children.Add(_sheet = new Sheet(this));
    }

    public int Count => _cells.Count;

    public void Add(Game game, NavItem item) { item.Tag = game; Add(new Pane(game), new Pane(game), item); }
    /// <summary>Ob das Bild dieses Spiels gerade geladen ist.</summary>
    internal bool Shows(Game game) => _cells.Any(c => c.Item.Tag == game && c.Pane.Small is not null);

    /// <summary>Ein Bild, das zu keinem Spiel gehört.</summary>
    public void Add(string file, NavItem item) => Add(new Pane(file), null, item);

    private void Add(Pane pane, Pane? wide, NavItem item)
    {
        (item.Framed, item.Wall) = (false, this);
        var cell = new Cell(pane, wide, item);
        cell.Pane.Changed += _sheet.Wake;
        if (wide is not null) wide.Changed += _sheet.Wake;
        var focus = item.OnFocus;
        item.OnFocus = () => { Open(_cells.IndexOf(cell)); focus?.Invoke(); };
        item.Look = on => { if (!on && _at >= 0 && _cells[_at] == cell) _sheet.Wake(); };
        cell.Width.Jump(Rest);
        _cells.Add(cell);
        Children.Add(item);
        Height = Math.Ceiling(_cells.Count / (double)Columns) * (RowHeight + Blick.Gap);
    }

    public NavItem? Next(NavItem item, PadAction dir) => dir switch { PadAction.Down => Below(item, 1), PadAction.Up => Below(item, -1), PadAction.Left => Beside(item, -1), _ => Beside(item, 1) };

    /// <summary>Darüber oder darunter, in derselben Spalte.</summary>
    private NavItem? Below(NavItem item, int rows)
    {
        var i = _cells.FindIndex(c => c.Item == item);
        var next = i + rows * Columns;
        if (i < 0 || next < 0) return null;
        // Aus der vorletzten Reihe geht es auch in eine kürzere letzte
        if (next >= _cells.Count) return rows > 0 && i / Columns < (_cells.Count - 1) / Columns ? _cells[^1].Item : null;
        return _cells[next].Item;
    }

    private NavItem? Beside(NavItem item, int step)
    {
        var i = _cells.FindIndex(c => c.Item == item);
        return i >= 0 && i + step >= 0 && i + step < _cells.Count ? _cells[i + step].Item : null;
    }

    private void Open(int index)
    {
        if (_at == index) return;
        var old = _at;
        _at = index;
        foreach (var row in new[] { old, index }.Where(i => i >= 0).Select(i => i / Columns).Distinct()) Aim(row);
        InvalidateArrange();
        var cell = _cells[index];
        cell.Wide?.Want(true, false, 960);
        _sheet.Wake();
    }

    private void Aim(int row)
    {
        var first = row * Columns;
        var open = _at >= first && _at < first + Columns;
        for (var i = first; i < Math.Min(first + Columns, _cells.Count); i++)
        {
            _cells[i].Width.To = !open ? Rest : i == _at ? OpenWidth : (Whole - OpenWidth - (Columns - 1) * Blick.Gap) / (Columns - 1);
            _cells[i].Open.To = i == _at ? 1 : 0;
        }
    }

    /// <summary>Folgt einer scrollenden Ansicht.</summary>
    public ScrollViewer In(ScrollViewer scroll, bool enter)
    {
        scroll.PropertyChanged += (_, e) => { if (e.Property == ScrollViewer.OffsetProperty || e.Property == ScrollViewer.ViewportProperty) Show(scroll.Offset.Y, scroll.Offset.Y + scroll.Viewport.Height); };
        Show(0, 1080, enter);
        return scroll;
    }

    /// <summary>Lädt nur, was zu sehen ist oder gleich kommt.</summary>
    private void Show(double from, double to, bool enter = false)
    {
        var fresh = _seen;
        _seen = (from, to);
        for (var i = 0; i < _cells.Count; i++)
        {
            var y = i / Columns * (RowHeight + Blick.Gap);
            var near = y + RowHeight > from - 500 && y < to + 500;
            if (near) _cells[i].Pane.Want(false, false, _cells[i].Wide is null ? 640 : 320);
            else if (y + RowHeight < from - 1800 || y > to + 1800) _cells[i].Pane.Forget();
            if (!near && i != _at) _cells[i].Wide?.Forget();
            if (enter && !Ui.Calm && y < to) _cells[i].Born = -(i % Columns * 0.022 + i / Columns * 0.06);
        }
        if (fresh != _seen || enter) _sheet.Wake();
    }

    protected override Size MeasureOverride(Size available)
    {
        foreach (var c in Children) c.Measure(new Size(Whole, Height));
        return new Size(0, Height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        _sheet.Arrange(new Rect(0, 0, Whole, Height));
        var x = 0.0;
        for (var i = 0; i < _cells.Count; i++)
        {
            if (i % Columns == 0) x = 0;
            _cells[i].Item.Arrange(new Rect(x, i / Columns * (RowHeight + Blick.Gap), _cells[i].Width.To, RowHeight));
            x += _cells[i].Width.To + Blick.Gap;
        }
        return final;
    }

    private sealed class Sheet(Wall wall) : Animated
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
            foreach (var c in wall._cells)
            {
                _moving |= c.Width.Step(dt, 17) | c.Open.Step(dt, 15);
                if (c.Born < 1) { c.Born = Math.Min(1, c.Born + dt * 3.2); _moving = true; }
            }
            InvalidateVisual();
        }

        public override void Render(DrawingContext g)
        {
            var (from, to) = wall._seen;
            var (rowHeight, openWidth, rest) = (wall.RowHeight, wall.OpenWidth, wall.Rest);
            var list = new List<(Pane, SKRect, SKSize, float, float)>();
            var x = 0.0;
            for (var i = 0; i < wall._cells.Count; i++)
            {
                if (i % wall.Columns == 0) x = 0;
                var c = wall._cells[i];
                var (y, w) = (i / wall.Columns * (rowHeight + Blick.Gap), c.Width.At);
                if (y + rowHeight > from - 60 && y < to + 60)
                {
                    var born = 1 - Math.Pow(1 - Math.Clamp(c.Born, 0, 1), 3);
                    var middle = x + w / 2;
                    var slit = new SKRect((float)(middle - w / 2 * born), (float)y, (float)(middle + w / 2 * born), (float)(y + rowHeight));
                    var open = (float)(wall._at == i && !c.Item.Focused ? c.Open.At * 0.55 : c.Open.At);
                    // Ein Querbild füllt den Spalt schon, wenn er zu ist, und wird beim Öffnen nur weiter
                    if (c.Wide is null) { list.Add((c.Pane, slit, new SKSize((float)openWidth, (float)rowHeight), open, 0.74f)); x += w + Blick.Gap; continue; }
                    if (c.Wide.Small is null || c.Open.At < 0.98) list.Add((c.Pane, slit, new SKSize((float)rest, (float)rowHeight), open, 0.74f));
                    if (c.Wide.Small is not null && c.Open.At > 0.01)
                    {
                        // Das Querbild öffnet sich aus der Mitte des Covers
                        var part = (float)Math.Clamp(c.Open.At * 1.15, 0, 1);
                        var inner = new SKRect(slit.MidX - slit.Width / 2 * part, slit.Top, slit.MidX + slit.Width / 2 * part, slit.Bottom);
                        list.Add((c.Wide, inner, new SKSize((float)openWidth, (float)rowHeight), open, 0.74f));
                    }
                }
                x += w + Blick.Gap;
            }
            if (list.Count > 0) g.Custom(new PaneDraw(new Rect(0, Math.Max(0, from - 60), Whole, Math.Min(wall.Height, to + 60) - Math.Max(0, from - 60)), list));
        }
    }
}
