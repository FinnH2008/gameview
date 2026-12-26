using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace Gameview;

public enum PadAction { Up, Down, Left, Right, Confirm, Back, Favorite, Menu, PrevTab, NextTab, PrevFilter, NextFilter, Search, System, Home }

/// <summary>Eine Reihe, in der man seitlich blättert und die sich ihre Stelle merkt.</summary>
public interface IShelf
{
    NavItem? Selected { get; }
    NavItem? Neighbor(NavItem item, int step);
    void Select(NavItem item);
}

/// <summary>Eine Wand, in der sich Felder öffnen. Sie weiß selbst, was darüber und darunter liegt.</summary>
public interface IWall
{
    NavItem? Next(NavItem item, PadAction dir);
}

/// <summary>Alles, was man mit dem Controller anwählen kann.</summary>
public class NavItem : Border
{
    public string Key { get; init; } = "";
    /// <summary>Beim Wechsel in eine andere Gruppe landet der Fokus auf deren zuletzt gewähltem Element.</summary>
    public string Group { get; init; } = "page";
    /// <summary>Ziel für "links", wenn in derselben Zeile nichts liegt.</summary>
    public string? LeftKey { get; set; }
    /// <summary>Gruppe der Spalte rechts daneben. Sie wird nur mit „rechts“ betreten, egal auf welcher Höhe.</summary>
    public string? RightGroup { get; init; }
    public Action? Confirm { get; set; }
    public Action? OnFocus { get; set; }
    public Action<bool>? Look { get; set; }
    public IShelf? Shelf { get; set; }
    public IWall? Wall { get; set; }
    public bool Focused { get; private set; }
    /// <summary>false: zeigt selbst deutlich genug, dass es gewählt ist, und braucht keinen Rahmen.</summary>
    public bool Framed { get; set; } = true;

    private static readonly Cursor Hand = new(StandardCursorType.Hand);

    public NavItem()
    {
        Background = Avalonia.Media.Brushes.Transparent; // sonst reagiert die Fläche nicht auf Klicks
        Cursor = Hand;
    }

    internal void SetFocused(bool on)
    {
        Focused = on;
        Look?.Invoke(on);
        if (on) OnFocus?.Invoke();
    }
}

public static class Spatial
{
    /// <summary>Nächstes Rechteck in einer Richtung oder -1.</summary>
    public static int Pick(Rect from, IReadOnlyList<Rect> items, PadAction dir)
    {
        var best = -1;
        var bestScore = double.MaxValue;
        for (var i = 0; i < items.Count; i++)
        {
            // Auf "nach unten" drehen, dann reicht eine Rechnung für alle Richtungen.
            var (a, b) = (Turn(from, dir), Turn(items[i], dir));
            var tolerance = Math.Min(a.Height, b.Height) * 0.5;
            if (b.Top < a.Bottom - tolerance) continue;
            var side = Math.Max(0, Math.Max(b.Left - a.Right, a.Left - b.Right));
            if (side > 0 && dir is (PadAction.Left or PadAction.Right)) continue; // seitlich nur innerhalb derselben Zeile
            var score = Math.Max(0, b.Top - a.Bottom) + 2 * side + 0.1 * Math.Abs(b.Center.X - a.Center.X);
            if (score < bestScore) (best, bestScore) = (i, score);
        }
        return best;
    }

    private static Rect Turn(Rect r, PadAction dir) => dir switch
    {
        PadAction.Up => new Rect(r.X, -r.Bottom, r.Width, r.Height),
        PadAction.Right => new Rect(r.Y, r.X, r.Height, r.Width),
        PadAction.Left => new Rect(r.Y, -r.Right, r.Height, r.Width),
        _ => r
    };
}

public sealed class Navigator(Visual root)
{
    private readonly Dictionary<string, NavItem> _last = [];
    public NavItem? Current { get; private set; }
    public Control? Scope { get; set; }

    public List<NavItem> Items() => Scope is null ? [] : Scope.GetVisualDescendants().OfType<NavItem>()
        .Where(i => i.IsEffectivelyVisible && i.IsEffectivelyEnabled && i.Confirm is not null).ToList();

    public void Remember(NavItem item) => _last[item.Group] = item;

    public void Focus(NavItem? item, bool animate = true)
    {
        if (item is null) return;
        if (Current != item) Current?.SetFocused(false);
        Current = item;
        if (item.Shelf is { } shelf) shelf.Select(item);
        else item.SetFocused(true);
        _last[item.Group] = item;
        Reveal(item);
    }

    /// <summary>Fokus vergessen, ohne ein Element anzufassen (Seite wird neu gebaut).</summary>
    public void Reset() { Current?.SetFocused(false); Current = null; }

    public void FocusKey(string? key)
    {
        var items = Items();
        Focus(items.FirstOrDefault(i => i.Key == key) ?? items.FirstOrDefault(i => i.Group == "page") ?? items.FirstOrDefault());
    }

    public bool Move(PadAction dir)
    {
        var items = Items();
        if (Current is null || !items.Contains(Current)) { FocusKey(null); return Current is not null; }
        if (Current.Shelf is { } shelf && dir is (PadAction.Left or PadAction.Right))
        {
            var next = shelf.Neighbor(Current, dir == PadAction.Right ? 1 : -1);
            if (next is null) return false;
            Focus(next);
            return true;
        }
        if (Current.Wall?.Next(Current, dir) is { } field) { Focus(field); return true; }
        if (dir == PadAction.Right && Current.RightGroup is { } column)
        {
            var into = _last.TryGetValue(column, out var before) && items.Contains(before) ? before : items.FirstOrDefault(i => i.Group == column);
            Focus(into);
            return into is not null;
        }
        // Zwischen zwei Spalten wechselt man nur seitlich, nie versehentlich beim Blättern
        var other = Current.RightGroup ?? (Current.LeftKey is { } l ? items.FirstOrDefault(i => i.Key == l && i.Group != Current.Group)?.Group : null);
        if (other is not null) items.RemoveAll(i => i.Group == other && i.Key != Current.LeftKey);
        var beside = other is null ? null : items.FirstOrDefault(i => i.Key == Current.LeftKey);
        // Von anderen Reihen zählt nur das dort gemerkte Element.
        var candidates = items.Where(i => i != Current && i != beside && (i.Shelf is null || i.Shelf != Current.Shelf && i.Shelf.Selected == i)).ToList();
        var rects = candidates.Select(Visible).ToList();
        for (var i = rects.Count - 1; i >= 0; i--) if (rects[i].Height < 1) { rects.RemoveAt(i); candidates.RemoveAt(i); }
        var hit = Spatial.Pick(RectOf(Current), rects, dir);
        if (hit < 0)
        {
            if (dir != PadAction.Left || Current.LeftKey is not { } key || items.FirstOrDefault(i => i.Key == key) is not { } left) return false;
            Focus(left);
            return true;
        }
        var target = candidates[hit];
        if (target.Group != Current.Group && _last.TryGetValue(target.Group, out var last) && items.Contains(last)) target = last;
        Focus(target);
        return true;
    }

    /// <summary>Von außerhalb einer scrollenden Liste zählt nur das Stück, das darin gerade zu sehen ist. Der Rest liegt etwa hinter der Kopfzeile.</summary>
    private Rect Visible(NavItem item)
    {
        var rect = RectOf(item);
        if (item.FindAncestorOfType<ScrollViewer>() is not { } scroll || scroll.IsVisualAncestorOf(Current!)) return rect;
        if (scroll.TranslatePoint(default, root) is not { } top || scroll.TranslatePoint(new Point(0, scroll.Bounds.Height), root) is not { } bottom) return rect;
        var (from, to) = (Math.Max(rect.Top, top.Y), Math.Min(rect.Bottom, bottom.Y));
        return new Rect(rect.X, from, rect.Width, Math.Max(0, to - from));
    }

    private Rect RectOf(NavItem item) =>
        item.TranslatePoint(default, root) is { } p && item.TranslatePoint(new Point(item.Bounds.Width, item.Bounds.Height), root) is { } q ? new Rect(p, q) : default;

    private static void Reveal(NavItem item)
    {
        if (item.FindAncestorOfType<ScrollViewer>() is not { Content: Control content } scroll) return;
        var target = item.Shelf as Control ?? item;
        if (target.TranslatePoint(default, content) is not { } p) return;
        var y = p.Y + target.Bounds.Height / 2 - scroll.Viewport.Height / 2;
        var max = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
        scroll.Offset = new Vector(0, Math.Clamp(y, 0, max));
    }
}
