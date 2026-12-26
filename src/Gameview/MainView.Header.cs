using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Gameview.Core;

namespace Gameview;

// Kopfzeile und Navigation. Jeder Skin ordnet dieselben Ziele anders an.
public sealed partial class MainView
{
    /// <summary>Akkustand des Controllers, vom Fenster gesetzt.</summary>
    public Func<int?>? Battery { get; set; }

    private TextBlock _battery = new();
    private StackPanel _batteryRow = new();

    private void UpdateClock()
    {
        _clock.Text = DateTime.Now.ToString("HH:mm");
        var percent = Battery?.Invoke();
        _batteryRow.IsVisible = percent is not null;
        _battery.Text = Percent(percent ?? 0);
    }

    private void BuildHeader(Grid grid)
    {
        _clock = Ui.Text("", 27, Skin.Text, Skin.TitleWeight == FontWeight.Bold ? FontWeight.Medium : FontWeight.Normal);
        _battery = Ui.Text("", 22, Skin.Text);
        _batteryRow = Ui.Row(8, Ui.Icon("pad", 26, Skin.Text), _battery);
        Square = Skin.Header == HeaderStyle.Slit;
        var status = Ui.Row(26, _batteryRow, _clock).At(HorizontalAlignment.Right, VerticalAlignment.Center);
        var head = new Panel { Margin = new Thickness(100, 34, 100, 0), MinHeight = 64 };
        var left = Ui.Row(14).At(HorizontalAlignment.Left, VerticalAlignment.Center);
        head.Children.Add(left);
        head.Children.Add(status);
        grid.Children.Add(head);

        switch (Skin.Header)
        {
            case HeaderStyle.Xbox:
                left.Children.Add(ProfileItem(true));
                var pill = Ui.Row(6, Pill(0), Pill(1), Pill(-2), Pill(-1), Pill(2), Pill(3), Pill(4));
                head.Children.Add(new Border { Child = pill, Background = Ui.Brush(Skin.Panel), CornerRadius = new CornerRadius(36), Padding = new Thickness(6) }
                    .At(HorizontalAlignment.Center, VerticalAlignment.Center));
                break;
            case HeaderStyle.Ps5:
                left.Children.AddRange([TextTab(0, T("Spiele")), TextTab(1)]);
                status.Children.InsertRange(0, [Ui.Row(4, Bare(-2), Bare(-1), Bare(2), Bare(3), Bare(4)), ProfileItem(false)]);
                break;
            case HeaderStyle.Ps4:
                left.Children.Add(ProfileItem(true));
                // Funktionsleiste über den Spielen
                var functions = Ui.Row(18, Function(0), Function(1), Function(-2), Function(-1), Function(2), Function(3), Function(4))
                    .At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(0, 86, 0, 0));
                left.VerticalAlignment = status.VerticalAlignment = VerticalAlignment.Top;
                status.Margin = new Thickness(0, 12, 0, 0);
                head.Children.Add(functions);
                break;
            case HeaderStyle.Switch:
                left.Children.Add(ProfileItem(false));
                var label = Ui.Text(" ", 22, Skin.Accent, FontWeight.Medium);
                label.HorizontalAlignment = HorizontalAlignment.Center;
                string[] colors = ["#E0332C", "#E08A00", "#3E9B4F", "#5A6470", "#5A6470"];
                var circles = Ui.Row(22);
                for (var i = 0; i < 5; i++) circles.Children.Add(Circle(i, Color.Parse(colors[i]), label));
                circles.Children.Insert(2, Circle(-1, Color.Parse("#2C78C8"), label));
                circles.Children.Insert(2, Circle(-2, Color.Parse("#8A4FC4"), label));
                circles.HorizontalAlignment = HorizontalAlignment.Center;
                var bottom = Ui.Column(8, circles, label);
                bottom.Margin = new Thickness(0, 8, 0, 14);
                Grid.SetRow(bottom, 2);
                grid.Children.Add(bottom);
                break;
            default:
                left.Spacing = 0;
                left.Margin = new Thickness(-SlitPad, 0, 0, 0);
                left.Children.AddRange([SlitTab(0), SlitTab(1), SlitTab(2), SlitTab(3)]);
                status.Children.InsertRange(0, [Ui.Row(0, SlitTab(-2, true), SlitTab(-1, true), SlitTab(4, true)), ProfileItem(false)]);
                break;
        }
    }

    /// <param name="index">0 bis 3 = Bereiche, 4 = Ausschalten, -1 = Suche, -2 = Freunde.</param>
    private NavItem HeadItem(int index)
    {
        var item = new NavItem
        {
            Key = index switch { -2 => "nav:friends", -1 => "nav:search", _ => "nav:" + index }, Group = "nav", BorderThickness = new Thickness(3),
            Confirm = index switch { -2 => ShowFriends, -1 => ShowSearch, 4 => ShowPower, _ => () => Open(index) }
        };
        if (index == _tab) Nav.Remember(item);
        return item;
    }

    private static (string Label, string Icon) Info(int index) => index switch { -2 => (T("Freunde"), "friends"), -1 => (T("Suche"), "search"), 4 => (T("Menü"), "power"), _ => Tabs[index] };

    private NavItem TextTab(int index, string? name = null)
    {
        var item = HeadItem(index);
        item.CornerRadius = new CornerRadius(27);
        item.Height = 54;
        item.Padding = new Thickness(18, 0);
        item.Look = on =>
        {
            item.Background = on ? Ui.Brush(Skin.Panel) : Brushes.Transparent;
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            item.Child = Ui.Text(name ?? Info(index).Label, 27, _tab == index || on ? Skin.Text : Skin.Muted, _tab == index ? FontWeight.SemiBold : FontWeight.Normal);
        };
        item.Look(false);
        return item;
    }

    private const double SlitPad = 20;

    /// <summary>Gameview: ein Wort, das breit wird, wenn es dran ist. Rechts stehen Symbole, die ihr Wort erst zeigen, wenn man sie anwählt.</summary>
    private NavItem SlitTab(int index, bool icon = false)
    {
        var item = HeadItem(index);
        (item.Framed, item.BorderThickness, item.Height, item.Padding) = (false, default, 54, new Thickness(SlitPad, 0));
        item.Look = on =>
        {
            var active = _tab == index;
            item.Background = on ? Ui.Brush(Blick.Bone) : Brushes.Transparent;
            var color = on ? Blick.Ink : active || icon ? Blick.Bone : Blick.Ash;
            item.Child = !icon ? Blick.Word(Info(index).Label, 27, active || on, color) : on ? Ui.Row(12, Ui.Icon(Info(index).Icon, 26, color), Blick.Word(Info(index).Label, 24, true, color)) : Ui.Icon(Info(index).Icon, 26, color);
        };
        item.Look(false);
        return item;
    }

    /// <summary>Symbol, das beim Anwählen seine Beschriftung zeigt.</summary>
    private NavItem Pill(int index)
    {
        var item = HeadItem(index);
        item.CornerRadius = new CornerRadius(30);
        item.Height = item.MinWidth = 60;
        item.Padding = new Thickness(14, 0);
        item.Look = on =>
        {
            var active = _tab == index;
            var fg = active ? Skin.OnAccent : Skin.Text;
            item.Background = active ? Ui.Brush(Skin.Accent) : Brushes.Transparent;
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            var row = Ui.Row(12, Ui.Icon(Info(index).Icon, 26, fg));
            if (on || active) row.Children.Add(Ui.Text(Info(index).Label, 21, fg, FontWeight.SemiBold));
            item.Child = row;
        };
        item.Look(false);
        return item;
    }

    private NavItem Bare(int index)
    {
        var item = HeadItem(index);
        item.CornerRadius = new CornerRadius(28);
        item.Height = item.MinWidth = 56;
        item.Padding = new Thickness(12, 0);
        item.Look = on =>
        {
            var active = _tab == index;
            item.Background = on || active ? Ui.Brush(Skin.Panel) : Brushes.Transparent;
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            var row = Ui.Row(10, Ui.Icon(Info(index).Icon, 26, Skin.Text));
            if (on || active) row.Children.Add(Ui.Text(Info(index).Label, 21, Skin.Text));
            item.Child = row;
        };
        item.Look(false);
        return item;
    }

    private NavItem Function(int index)
    {
        var item = HeadItem(index);
        item.Width = 128;
        item.Height = 96;
        item.BorderThickness = default;
        item.Look = on =>
        {
            var active = _tab == index;
            var icon = Ui.Icon(Info(index).Icon, on ? 50 : 38, Skin.Text);
            icon.Opacity = on || active ? 1 : 0.72;
            var label = Ui.Text(Info(index).Label, 18, Skin.Text);
            label.Opacity = on || active ? 1 : 0;
            item.Child = new Panel
            {
                Children =
                {
                    icon.At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 28)), label.At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 6)),
                    new Border { Height = 3, Background = Ui.Brush(Skin.Ring), IsVisible = on || active, Opacity = on ? 1 : 0.5, VerticalAlignment = VerticalAlignment.Bottom }
                }
            };
        };
        item.Look(false);
        return item;
    }

    private NavItem Circle(int index, Color color, TextBlock label)
    {
        var item = HeadItem(index);
        item.Width = item.Height = 84;
        item.CornerRadius = new CornerRadius(42);
        item.BorderThickness = new Thickness(5);
        item.Look = on =>
        {
            item.Background = Ui.Brush(_tab == index ? color : Skin.Panel);
            item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
            item.Child = Ui.Icon(Info(index).Icon, 34, _tab == index ? Colors.White : color).At(HorizontalAlignment.Center, VerticalAlignment.Center);
            if (on) label.Text = Info(index).Label;
            else if (label.Text == Info(index).Label) label.Text = " ";
        };
        item.Look(false);
        return item;
    }

    // ---------- Profil ----------

    private static readonly string[] ProfileColors = ["#2E8B57", "#2F6FC4", "#B4447C", "#C2632B", "#6B4FC0", "#3A8C95"];

    /// <summary>Im Gameview-Skin hat nichts runde Ecken.</summary>
    private static bool Square { get; set; }

    private Border Avatar(double size) => Avatar(size, Model.Config.ProfileName, Model.Config.ProfilePicture, Model.Config.ProfileColor);

    private static Border Avatar(double size, string name, string? picture, int color)
    {
        var content = new Panel { Children = { Ui.Text(name[..1].ToUpper(), size * 0.46, Colors.White, FontWeight.SemiBold).At(HorizontalAlignment.Center, VerticalAlignment.Center) } };
        if (picture is { } file) LoadInto(content, file, 256);
        return new Border
        {
            Width = size, Height = size, CornerRadius = new CornerRadius(Square ? 0 : size / 2), ClipToBounds = true, Child = content,
            Background = Ui.Brush(Color.Parse(ProfileColors[color % ProfileColors.Length]))
        };
    }

    private static async void LoadInto(Panel panel, string file, int width)
    {
        if (await Images.Load(file, width) is { } bitmap) panel.Children.Add(new Image { Source = bitmap, Stretch = Stretch.UniformToFill });
    }

    private NavItem ProfileItem(bool withName)
    {
        var item = new NavItem { Key = "nav:profile", Group = Skin.BottomNav ? "me" : "nav", Confirm = ShowProfile, BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(34), Padding = new Thickness(2) };
        var row = Ui.Row(16, Avatar(52));
        if (withName)
        {
            var name = Ui.Text(Model.Config.ProfileName, 25, Skin.Text, FontWeight.Medium, 300);
            name.Margin = new Thickness(0, 0, 18, 0);
            row.Children.Add(name);
        }
        item.Child = row;
        if (Skin.Header == HeaderStyle.Slit) (item.CornerRadius, item.BorderThickness) = (default, default);
        else item.Look = on => item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent;
        item.Look?.Invoke(false);
        return item;
    }

    public void ShowProfile()
    {
        void Changed() { var key = Nav.Current?.Key; BuildAll(); Rebuild(key, false); }
        var options = new List<(string, string?, Action)>
        {
            (T("Name ändern"), null, () => ShowKeyboard(T("Dein Name"), Model.Config.ProfileName, name => { Model.Store.Update(c => c.ProfileName = name); Changed(); })),
            (T("Bild auswählen"), "image", () => PickImage(T("Profilbild"), false, file => { Model.SetProfilePicture(file); Changed(); }))
        };
        if (Model.Config.ProfilePicture is not null) options.Add((T("Bild entfernen"), null, () => { Model.SetProfilePicture(null); Changed(); }));
        else options.Add((T("Farbe wechseln"), null, () => { Model.Store.Update(c => c.ProfileColor = (c.ProfileColor + 1) % ProfileColors.Length); Changed(); }));
        options.Insert(0, (T("Profil wechseln"), "friends", ShowProfiles));
        options.Add((T($"Dein Jahr {YearReview.Current(DateTime.Now)}"), "star", ShowYear));
        options.Add((T("Schließen"), null, () => { }));
        Menu(Model.Config.ProfileName, "", options);
    }
}
