using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Gameview.Core;

namespace Gameview;

// Die Bühne zwischen Knopfdruck und Spiel.
public sealed partial class MainView
{
    private Control LaunchStage(Game g, Action cancel)
    {
        var name = Ui.Text(g.Title, 64, Skin.Text, Skin.TitleWeight, 1300);
        var status = Ui.Text($"Wird über {g.Launcher} gestartet …", 27, Skin.Muted);
        _launchStatus = status;
        var stop = Ui.Row(18, Option("Nicht mehr warten", "close", () => AskCancel(g, cancel)));
        // Gameview liegt über dem Launcher. Fragt der etwas, kommt man hier zu ihm
        if (LauncherOf(g) is { } launcher && Model.System.ShowsWindow([]) is not null) stop.Children.Add(Option($"{launcher} zeigen", "grid", () => ShowLauncher(g)));
        stop.HorizontalAlignment = HorizontalAlignment.Center;
        var (tint, _, _) = GameArt.Colors(g);
        GameArt Cover(double w, double h) { var art = new GameArt(g, w, h, 600) { Named = false }; art.Show(true); return art; }
        Border Framed(double w, double h, double radius, string shadow) => new() { Width = w, Height = h, CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = Cover(w, h), BoxShadow = BoxShadows.Parse(shadow) };
        var coat = BootFx.Coat(Skin);
        void Center(params Control[] all) { foreach (var c in all) c.HorizontalAlignment = HorizontalAlignment.Center; }

        switch (Skin.Id)
        {
            case "xbox":
            {
                var cover = Framed(420, 420, 10, "0 0 90 0 #A0000000");
                Style.Cascade(Skin, [cover]);
                Center(name, status);
                (name.TextAlignment, name.FontSize) = (TextAlignment.Center, 56);
                return new Panel
                {
                    Background = Ui.Brush(Skin.BgBottom), Children =
                    {
                        HeroLayer(g, 0.6, 0.95, 0.3), new Ambient(Skin),
                        new Panel { Width = 1200, Height = 1100, Children = { new LaunchFx(Skin, tint), cover.At(HorizontalAlignment.Center, VerticalAlignment.Center), new FunkeSprite(t => new(0.52 * Math.Cos(t * 1.6), -0.42 + 0.06 * Math.Sin(t * 3.2), 0.62, Mood.Focus, t > 0.5), coat) } }.At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 220)),
                        Ui.Column(8, name, status, stop.With(c => c.Margin = new Thickness(0, 22, 0, 0))).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 90))
                    }
                };
            }
            case "ps5":
            {
                var cover = Framed(440, 440, 220, "0 0 140 0 #C0000000");
                Style.Cascade(Skin, [cover]);
                Center(name, status);
                return new Panel
                {
                    Background = Ui.Brush(Skin.BgBottom), Children =
                    {
                        HeroLayer(g, 0.8, 1, 0.15), new Ambient(Skin),
                        new Panel { Width = 900, Height = 900, Children = { new LaunchFx(Skin, tint), cover.At(HorizontalAlignment.Center, VerticalAlignment.Center), new FunkeSprite(t => new(0.80 * Math.Cos(t * 1.5 + 0.08), 0.80 * Math.Sin(t * 1.5 + 0.08), 0.6, Mood.Happy, t > 0.4), coat) } }.At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 200)),
                        Ui.Column(8, name, status, stop.With(c => c.Margin = new Thickness(0, 26, 0, 0))).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 80))
                    }
                };
            }
            case "ps4":
            {
                var cover = new Border { Width = 460, Height = 460, Child = Cover(460, 460), BorderBrush = Ui.Brush(Colors.White, 0.9), BorderThickness = new Thickness(2.5), BoxShadow = BoxShadows.Parse("0 0 80 0 #90000000") };
                var words = Ui.Column(8, name, status);
                foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
                (name.MaxWidth, name.FontSize) = (1090, g.Title.Length > 32 ? 46 : 64);
                Style.Cascade(Skin, [cover, words]);
                stop.HorizontalAlignment = HorizontalAlignment.Left;
                return new Panel
                {
                    Background = Decor.Fade(Skin.BgTop, Skin.BgBottom), Children =
                    {
                        HeroLayer(g, 0.35, 1, 0), new Ambient(Skin), new LaunchFx(Skin, tint) { Height = 200, VerticalAlignment = VerticalAlignment.Center },
                        cover.At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(200, 0, 0, 0)),
                        words.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(730, 0, 0, 572)), stop.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(730, 590, 0, 0)),
                        new FunkeSprite(t => new(-1.2 + 2.6 * ((t * 0.21 + 0.1) % 1), -0.10 - 0.05 * Math.Abs(Math.Sin(t * 5)), 0.6, Mood.Happy, (t * 0.21 + 0.1) % 1 is > 0.14 and < 0.9), coat)
                    }
                };
            }
            case "switch":
            {
                var cover = new Border { Width = 400, Height = 400, Background = Brushes.White, Padding = new Thickness(10), CornerRadius = new CornerRadius(12), Child = Cover(380, 380), BoxShadow = BoxShadows.Parse("0 20 60 0 #38000000") };
                Style.Cascade(Skin, [cover]);
                (name.FontSize, name.FontWeight) = (48, FontWeight.SemiBold);
                Center(cover, name, status);
                return new Panel
                {
                    Background = Decor.Fade(Color.Parse("#FAFAFA"), Color.Parse("#E6E8EA")), Children =
                    {
                        new Ambient(Skin), Ui.Column(12, cover, name.With(c => c.Margin = new Thickness(0, 22, 0, 0)), status, new LaunchFx(Skin, tint) { Width = 400, Height = 130 }, stop).At(HorizontalAlignment.Center, VerticalAlignment.Center),
                        new FunkeSprite(t => new(0.52, -0.42 - 0.10 * Math.Abs(Math.Sin(t * 3.4)), 0.75, Mood.Happy, t > 0.5), new(255, 150, 40))
                    }
                };
            }
            default:
            {
                // Das Bild geht auf, bis es den Schirm füllt
                var view = new Shutter { Width = 1920, Height = 720, VerticalAlignment = VerticalAlignment.Top, Pace = 5 };
                view.Show(new Pane(g));
                (status.FontSize, stop.HorizontalAlignment, stop.Margin) = (28, HorizontalAlignment.Left, new Thickness(-22, 20, 0, 0));
                status.HorizontalAlignment = HorizontalAlignment.Left;
                return new Panel
                {
                    Background = Ui.Brush(Blick.Ink), Children =
                    {
                        view, new LaunchFx(Skin, tint) { Width = 560, Height = 40 }.At(HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 806, Blick.Edge, 0)),
                        Ui.Column(4, Blick.Title(g.Title, 118, 1080).With(c => c.Margin = new Thickness(-6, 0, 0, 0)), status, stop).At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(Blick.Edge, 744, 0, 0))
                    }
                };
            }
        }
    }
}
