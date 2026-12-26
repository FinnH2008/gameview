using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Gameview;

// Das Menü hinter der Menü-Taste: alles rund um Gameview und den PC.
public sealed partial class MainView
{
    private const string PowerPlay = "Gameview", PowerPc = "PC";

    private void PowerMenu(List<Deed> play, List<Deed> pc)
    {
        Overlay? me = null;
        // Das Menü schließt sich vor der Aktion
        List<Deed> Closing(List<Deed> deeds) => deeds.Select(d => d with { Run = () => { Remove(me!); d.Run(); } }).ToList();
        (play, pc) = (Closing(play), Closing(pc));
        me = Push(Skin.Id switch
        {
            "xbox" => PowerGuide(play, pc),
            "ps5" => PowerCenter(play, pc),
            "ps4" => PowerSide(play, pc),
            "switch" => PowerCircles(play, pc),
            _ => PowerSlats(play, pc)
        });
    }

    private Control Me(double size, double name = 34, bool centered = false)
    {
        var words = Ui.Column(2, Ui.Text(Model.Config.ProfileName, name, Skin.Text, Skin.TitleWeight, 400), Ui.Text(DateTime.Now.ToString(T("dddd, d. MMMM")), 21, Skin.Muted));
        foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        words.VerticalAlignment = VerticalAlignment.Center;
        var row = Ui.Row(22, Avatar(size), words);
        row.HorizontalAlignment = centered ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        return row;
    }

    private Control PowerGuide(List<Deed> play, List<Deed> pc)
    {
        const double tile = 186;
        WrapPanel Grid(List<Deed> deeds)
        {
            var grid = new WrapPanel { ItemSpacing = 12, LineSpacing = 12, Width = 3 * tile + 24, HorizontalAlignment = HorizontalAlignment.Left };
            grid.Children.AddRange(deeds.Select(d => GuideTile(d, tile, 140)));
            Style.Cascade(Skin, grid.Children);
            return grid;
        }
        TextBlock Head(string text) => Ui.Text(text, 24, Skin.Text, FontWeight.SemiBold);
        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left, Width = 660, Background = Decor.Fade(Color.Parse("#FF1D231F"), Color.Parse("#FF121613")), BorderBrush = Ui.Brush(Skin.Accent), BorderThickness = new Thickness(0, 0, 5, 0), BoxShadow = BoxShadows.Parse("0 0 80 0 #A0000000"), Padding = new Thickness(38, 0, 0, 0),
            Child = Ui.Column(18, Me(110).With(c => c.Margin = new Thickness(0, 0, 0, 18)), Head(PowerPlay), Grid(play), Head(PowerPc).With(c => c.Margin = new Thickness(0, 14, 0, 0)), Grid(pc)).At(HorizontalAlignment.Left, VerticalAlignment.Center)
        };
    }

    private Control PowerCenter(List<Deed> play, List<Deed> pc)
    {
        var cards = Ui.Row(18);
        cards.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var d in play)
        {
            var item = Thing(d, 270, 220, 28, 3);
            item.Look = on =>
            {
                var fg = on ? Skin.OnAccent : Skin.Text;
                item.Background = on ? Brushes.White : Decor.Fade(Color.Parse("#E02E3548"), Color.Parse("#E01A1F2D"), 0.5);
                var words = Wrapped(d.Label, 24, fg, 2, 210, FontWeight.Medium);
                item.Child = new Panel { Margin = new Thickness(25, 23), Children = { Ui.Icon(d.Icon, 44, fg).At(HorizontalAlignment.Left, VerticalAlignment.Top), words.At(HorizontalAlignment.Left, VerticalAlignment.Bottom) } };
            };
            item.Look(false);
            cards.Children.Add(item);
        }
        Style.Cascade(Skin, cards.Children);
        var label = Ui.Text(" ", 25, Skin.Text, FontWeight.Medium);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        var row = Ui.Row(22);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        row.Children.AddRange(pc.Select(d => RoundKey(d, label)));
        return new Panel
        {
            VerticalAlignment = VerticalAlignment.Bottom, Height = 900, Background = Decor.Fade(Color.Parse("#0005060A"), Color.Parse("#FF05060A"), 0, 0.6),
            Children = { Ui.Column(34, Me(96, 36, true), cards, Ui.Column(18, label, row)).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 110)), OverlayHints((PadAction.Confirm, T("Auswählen")), (PadAction.Back, T("Schließen"))) }
        };
    }

    private Control PowerSide(List<Deed> play, List<Deed> pc)
    {
        const double width = 620;
        var list = Ui.Column(0);
        void Part(string name, List<Deed> deeds)
        {
            var head = Ui.Text(name, 23, Skin.Muted);
            head.Margin = new Thickness(46, list.Children.Count == 0 ? 0 : 28, 0, 8);
            list.Children.Add(head);
            list.Children.AddRange(deeds.Select(d => SideLine(d, width)));
        }
        Part(PowerPlay, play);
        Part(PowerPc, pc);
        Style.Cascade(Skin, list.Children);
        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right, Width = width + 2, Background = Decor.Fade(Color.Parse("#FF0E4C9C"), Color.Parse("#FF05265A")), BorderBrush = Ui.Brush(Colors.White, 0.4), BorderThickness = new Thickness(1.5, 0, 0, 0), BoxShadow = BoxShadows.Parse("0 0 90 0 #A0000000"),
            Child = Ui.Column(30, Me(92).With(c => c.Margin = new Thickness(46, 0, 0, 0)), list).At(HorizontalAlignment.Left, VerticalAlignment.Center)
        };
    }

    private Control PowerCircles(List<Deed> play, List<Deed> pc)
    {
        StackPanel Row(List<Deed> deeds, int from)
        {
            var row = Ui.Row(10);
            row.HorizontalAlignment = HorizontalAlignment.Center;
            row.Children.AddRange(deeds.Select((d, i) => CircleKey(d, Color.Parse(Tones[(from + i) % Tones.Length]))));
            Style.Cascade(Skin, row.Children);
            return row;
        }
        return new Border
        {
            Background = Brushes.White, CornerRadius = new CornerRadius(20), BoxShadow = BoxShadows.Parse("0 24 90 0 #70000000"), Padding = new Thickness(50, 40), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = Ui.Column(24, Me(84, 34, true), new Border { Height = 2, Background = Ui.Brush(Colors.Black, 0.1) }, Row(play, 0), new Border { Height = 2, Background = Ui.Brush(Colors.Black, 0.1) }, Row(pc, 5))
        };
    }

}
