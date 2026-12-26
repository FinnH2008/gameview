using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using SkiaSharp;

namespace Gameview;

// Funkes Rolle: wo er gerade ist, was er fühlt und was er sagt.
public sealed partial class Intro
{
    private static readonly Dictionary<string, (SKColor Coat, string Hello)> Coats = new()
    {
        ["xbox"] = (new(120, 235, 70), "Volle Energie!"), ["ps5"] = (new(120, 165, 255), "Wie Seide."), ["ps4"] = (new(60, 190, 255), "Ahoi!"), ["switch"] = (new(255, 92, 88), "Klick!"), ["gameview"] = (new(255, 170, 60), "So viele Spiele!")
    };

    private readonly TextBlock _words = Ui.Text("", 25, Color.Parse("#2A1430"), FontWeight.SemiBold);
    private readonly Border _bubble = new()
    {
        Background = Ui.Brush(Color.Parse("#FFFBF2"), 0.96), CornerRadius = new CornerRadius(22, 22, 22, 5), Padding = new Thickness(22, 11), Opacity = 0, IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, RenderTransformOrigin = new RelativePoint(0, 1, RelativeUnit.Relative),
        BoxShadow = BoxShadows.Parse("0 8 30 0 #50000000")
    };

    private Funke Funke => World.Funke;
    /// <summary>Auftritt, der gerade die übliche Rolle ersetzt. Gibt false zurück, wenn er vorbei ist.</summary>
    private Func<double, bool>? _act;
    private bool _woke;
    private double _saidUntil = -1, _hopUntil = -1, _feltUntil = -1;
    private Mood _felt;
    private (double X, double Y) _hop;

    /// <summary>Kurzes Wort in der Sprechblase, dazu ein Laut.</summary>
    private void Say(string text, Mood mood = Mood.Calm, double seconds = 1.9)
    {
        _bubble.Child ??= _words;
        _bubble.Transitions ??= [Ui.Number(OpacityProperty, 160), Ui.Move(260)];
        _words.Text = text;
        _bubble.Opacity = 1;
        _bubble.RenderTransform = TransformOperations.Parse("scale(1) rotate(-2deg)");
        _saidUntil = Now + seconds;
        Feel(mood, seconds);
        Score.Chirp(mood, Math.Clamp(Funke.X * 0.6, -1, 1));
    }

    /// <summary>Für eine Weile eine Laune zeigen.</summary>
    private void Feel(Mood mood, double seconds) => (_felt, _feltUntil) = (mood, Now + seconds);

    private void Act(Func<double, bool> act) => _act = act;

    /// <summary>Auf eine Taste springen.</summary>
    private void Hop(double x, double y)
    {
        (_hop, _hopUntil) = ((x, y), Now + 0.9);
        Funke.Squash(0.5);
        Feel(Mood.Happy, 0.9);
    }

    // ---------- Große Auftritte ----------

    /// <summary>Aus dem Knall herausgeschleudert, erst schwindlig, dann ganz da.</summary>
    private void Birth()
    {
        var from = Now;
        Funke.Place(0, 0);
        Funke.Shown = true;
        Funke.Size = 0.7;
        Act(now =>
        {
            var t = now - from;
            Funke.Tight = false;
            Funke.Look = t > 1.7 ? (0, 0) : null;
            if (t < 0.9) { Funke.Goal = (0.75 * Math.Sin(t * 9), -0.35 * Math.Sin(t * 6)); Funke.Mood = Mood.Dizzy; Funke.Size = 0.7 + 1.5 * t; }
            else if (t < 1.7) { Funke.Goal = (0, -0.16); Funke.Mood = Mood.Dizzy; Funke.Size = 2.4; }
            else { Funke.Goal = (0, -0.16); Funke.Mood = t < 2.3 ? Mood.Wow : Mood.Happy; Funke.Size = 2.4; }
            return true;
        });
        After(0.35, () => Score.Chirp(Mood.Dizzy));
        After(1.7, () => { Funke.Squash(0.6); Say(T("Oh! Hallo!"), Mood.Wow, 1.6); });
        After(2.1, () => Title(T("Das ist Funke. Du hast ihn geweckt.")));
    }

    /// <summary>Fliegt die Schrift entlang, als würde er sie schreiben, und bleibt am Ende stehen.</summary>
    private void WriteName()
    {
        var from = Now + 0.25;
        for (var i = 0; i < 6; i++) { var n = i; After(0.3 + i * 0.2, () => { World.Ripple(-1.05 + n * 0.42, -0.24); Score.Ring(n + 4, 0.10, n * 0.3 - 0.8); }); }
        Act(now =>
        {
            var e = Math.Clamp((now - from) / 1.35, 0, 1);
            Funke.Size = 1.15;
            Funke.Look = null;
            if (e < 1) { Funke.Goal = (-1.2 + 2.4 * e, -0.24 + 0.17 * Math.Sin(e * 26)); Funke.Mood = Mood.Focus; }
            else
            {
                Funke.Goal = (1.02, -0.66);
                Funke.Look = (0, -0.2);
                Funke.Mood = Mood.Happy;
            }
            return true;
        });
    }

    /// <summary>Neue Welt, neues Kleid.</summary>
    private void Greet(int side)
    {
        var (coat, hello) = Coats[Chosen.Id];
        Funke.Coat = coat;
        Funke.Shown = true;
        if (side != 0) { Funke.Push(side * 3.2, -0.8); Funke.Spin(); }
        After(0.55, () => Say(T(hello), Mood.Happy, 1.5));
    }

    // ---------- Die übliche Rolle ----------

    /// <summary>Vor jedem Bild: wohin mit Funke?</summary>
    private void Lead(double now, double dt)
    {
        if (Leaving) { _bubble.Opacity = 0; return; }
        if (_act is null || !_act(now))
        {
            _act = null;
            (Funke.Tight, Funke.Size, Funke.Look, Funke.Wind, Funke.Mood) = (false, 1, null, default, Mood.Calm);
            Role(now);
        }
        if (now < _feltUntil) Funke.Mood = _felt;
        if (now > _saidUntil && _bubble.Opacity > 0)
        {
            _bubble.Opacity = 0;
            _bubble.RenderTransform = TransformOperations.Parse("scale(0.6) rotate(-10deg)");
        }
        // Die Sprechblase hängt an ihm, bleibt aber im Bild
        double half = Bounds.Height / 2, size = 0.066 * Funke.Size * half;
        var x = Math.Min(Bounds.Width / 2 + Funke.X * half + size * 1.2, Bounds.Width - _bubble.Bounds.Width - 40);
        var y = Math.Max(24, half + Funke.Y * half - size * 1.7 - _bubble.Bounds.Height);
        if (Math.Abs(_bubble.Margin.Left - x) + Math.Abs(_bubble.Margin.Top - y) > 0.5) _bubble.Margin = new Thickness(Math.Max(24, x), y, 0, 0);
    }

    private void Role(double now)
    {
        switch (Chapter)
        {
            case Chapter.Spark:
                // Schläft im Funken und wird mit der Wärme wach
                Funke.Shown = _charge > 0.08;
                Funke.Goal = (0, 0);
                Funke.Tight = true;
                Funke.Size = 0.6 + 1.5 * _charge;
                Funke.Mood = _charge < 0.62 ? Mood.Sleepy : Mood.Wow;
                if (_charge > 0.30 && !_woke) { _woke = true; Title(T("Da schläft jemand.")); Score.Chirp(Mood.Sleepy, 0, 0.08); }
                return;

            case Chapter.Device when Trial == Trial.Meet:
                Funke.Coat = Funke.Warm;
                Funke.Goal = now < _hopUntil ? _hop : (1.12 * Math.Cos(now * 0.55), -0.30 - 0.52 * Math.Sin(now * 0.55));
                Funke.Look = now < _hopUntil ? null : (0, -0.24);
                return;
            case Chapter.Device:
                PlayRole(now);
                return;

            case Chapter.Games:
                // Tanzt vor dem Kreis der Spiele und schaut sich um
                Funke.Goal = (0.62 * Math.Sin(now * 0.8), -0.62 + 0.10 * Math.Sin(now * 1.6));
                Funke.Look = (0.4 * Math.Sin(now * 0.5), 0.1);
                Funke.Mood = _view.Model.Visible.Any() ? Mood.Happy : Mood.Calm;
                return;

            case Chapter.Skins:
                if (_peek || _portal > 0) { Funke.Goal = (-1.28, -0.78); Funke.Look = (0, -0.25); return; }
                if (Pointer() is { } p && (_feel is null || Math.Abs(p.X) + Math.Abs(p.Y + 0.26) > 0.12)) { Funke.Goal = p; Funke.Mood = _r > 0.3 ? Mood.Focus : Mood.Happy; }
                else { Funke.Goal = (-1.02, -0.52); Funke.Look = (0, -0.2); if (_r > 0.3) Funke.Mood = Mood.Wow; }
                Funke.Size = 1 + 0.25 * _r;
                return;

            case Chapter.Leaving:
            {
                // Voraus in den Lichttunnel
                var t = now - _entered;
                Funke.Goal = t < 0.5 ? (0, -0.1) : (0.10 * Math.Sin(t * 7), -0.02);
                Funke.Size = Math.Max(0.12, 1.5 - 0.72 * t);
                Funke.Mood = Mood.Happy;
                return;
            }
        }
    }
}
