using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Gameview.Core.Host;

namespace Gameview;

/// <summary>
/// Bildschirmtastatur für fremde Fenster, mit Umschalttaste und Sonderzeichen, wie man sie für Kennwörter braucht.
/// Das Getippte geht direkt an das Fenster davor. Gameview zeigt, merkt und speichert es nicht.
/// </summary>
internal sealed class TypeBoard : Panel
{
    private const double W = 96, H = 66, Gap = 9;
    private static string[] Letters => English ? ["1234567890-", "qwertyuiop=", "asdfghjkl;'", "zxcvbnm,./@"] : ["1234567890ß", "qwertzuiopü", "asdfghjklöä", "yxcvbnm.-_@"];
    private static readonly string[] Signs = ["!\"§$%&/()=?", "+*#'~<>|\\^°", "{}[]€²³´`,;", ":.-_@/!?&%$"];

    private readonly Skin _skin;
    private readonly IPointer _pointer;
    private readonly Navigator _nav;
    private readonly StackPanel _rows = Ui.Column(Gap);
    private bool _big, _signs;

    /// <summary>Der Spieler ist fertig.</summary>
    public event Action? Closed;
    internal NavItem? Current => _nav.Current;

    public TypeBoard(Skin skin, GlyphSet glyphs, IPointer pointer)
    {
        (_skin, _pointer) = (skin, pointer);
        _nav = new Navigator(this) { Scope = this };
        var hints = Ui.Row(10);
        foreach (var (action, text) in new[] { (PadAction.Favorite, T("Löschen")), (PadAction.Menu, T("Leerzeichen")), (PadAction.PrevTab, T("Groß")), (PadAction.NextTab, T("Zeichen")), (PadAction.System, "Enter"), (PadAction.Back, T("Schließen")) })
        {
            hints.Children.Add(Ui.Glyph(action, glyphs == GlyphSet.Keyboard ? skin.Glyphs : glyphs, skin));
            hints.Children.Add(Ui.Text(text, 20, skin.Text).With(t => t.Margin = new Thickness(0, 0, 16, 0)));
        }
        hints.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(Pilot.Plate(skin, Ui.Column(18, _rows, hints), new Thickness(34, 28, 34, 22)));
        TextElement.SetForeground(this, Ui.Brush(skin.Text));
        Fill();
    }

    public void Begin() { UpdateLayout(); _nav.FocusKey(_nav.Current?.Key ?? "g"); }

    private void Fill()
    {
        var (line, at) = (-1, -1);
        foreach (var (i, r) in _rows.Children.OfType<Panel>().Index())
            if (_nav.Current is { } key && r.Children.IndexOf(key) is >= 0 and var n) (line, at) = (i, n);
        _nav.Reset();
        _rows.Children.Clear();
        foreach (var signs in _signs ? Signs : Letters)
        {
            var row = Ui.Row(Gap);
            foreach (var sign in signs)
            {
                var c = _big && !_signs ? char.ToUpper(sign) : sign;
                row.Children.Add(MainView.KeyCap(_skin, c.ToString(), null, W, H, () => Type(c)));
            }
            _rows.Children.Add(row);
        }
        double Wide(int n) => n * W + (n - 1) * Gap;
        _rows.Children.Add(Ui.Row(Gap, MainView.KeyCap(_skin, _big ? T("Klein") : T("Groß"), null, Wide(2), H, Shift, _big), MainView.KeyCap(_skin, _signs ? "ABC" : "#+=", null, Wide(1), H, Switch, _signs),
            MainView.KeyCap(_skin, T("Leerzeichen"), "space", Wide(3), H, () => Type(' ')), MainView.KeyCap(_skin, T("Nächstes Feld"), "right", Wide(3), H, () => _pointer.Tap(SysKey.Tab)),
            MainView.KeyCap(_skin, "Enter", "check", Wide(2), H, Enter, true)));
        if (line < 0) return;
        UpdateLayout();
        // Die Auswahl bleibt an derselben Stelle, auch wenn dort jetzt ein anderes Zeichen steht
        if (_rows.Children[line] is Panel same && same.Children[Math.Min(at, same.Children.Count - 1)] is NavItem item) _nav.Focus(item);
    }

    private void Type(char c)
    {
        _pointer.Type(c.ToString());
        // Wie am Telefon gilt der Großbuchstabe nur einmal
        if (_big && !_signs) Shift();
    }

    private void Shift() { _big = !_big; Fill(); }
    private void Switch() { _signs = !_signs; Fill(); }
    private void Enter() { _pointer.Tap(SysKey.Enter); Closed?.Invoke(); }

    public void Handle(PadAction action)
    {
        switch (action)
        {
            case PadAction.Up or PadAction.Down or PadAction.Left or PadAction.Right: _nav.Move(action); break;
            case PadAction.Confirm: _nav.Current?.Confirm?.Invoke(); break;
            case PadAction.Favorite: _pointer.Tap(SysKey.Back); break;
            case PadAction.Menu: Type(' '); break;
            case PadAction.PrevTab: Shift(); break;
            case PadAction.NextTab: Switch(); break;
            case PadAction.NextFilter: _pointer.Tap(SysKey.Tab); break;
            case PadAction.System: Enter(); break;
            case PadAction.Back: Closed?.Invoke(); break;
        }
    }
}
