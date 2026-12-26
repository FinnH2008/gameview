using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Library;
using Gameview.Core.Online;

namespace Gameview;

// Freunde und Profile.
public sealed partial class MainView
{
    // ---------- Freunde ----------

    public async void ShowFriends()
    {
        if (_friendsOverlay is not null) return;
        var page = new Panel();
        void Close() { if (_friendsOverlay is { } o) { _friendsOverlay = null; Remove(o); } }
        void Fill(string? note)
        {
            var friends = Model.Friends;
            // Ohne Freunde braucht der Controller trotzdem etwas zum Anwählen
            var close = friends.Count == 0 ? Option(T("Schließen"), null, Close) : null;
            page.Children.Clear();
            page.Children.Add(Skin.Id switch
            {
                "xbox" => FriendGuide(friends, note, close),
                "ps5" => FriendCards(friends, note, close),
                "ps4" => FriendList(friends, note, close),
                "switch" => FriendCircles(friends, note, close),
                _ => FriendNames(friends, note, close)
            });
        }

        var enabled = Model.Config.Friends;
        Fill(!enabled ? T("Steam-Freunde sind in den Einstellungen ausgeschaltet.") : Model.Friends.Count == 0 ? T("Freunde werden geladen …") : null);
        var me = _friendsOverlay = Push(page, Close, dim: 0.62);
        if (!enabled) return;
        var result = await Model.RefreshFriends();
        if (_friendsOverlay != me) return;
        var key = Nav.Current?.Key;
        var top = _overlays.Count > 0 && _overlays[^1] == me;
        Fill(result switch
        {
            FriendsResult.NoSteam => T("Auf diesem PC ist niemand bei Steam angemeldet. Melde dich einmal in Steam an, dann erscheinen deine Freunde hier."),
            FriendsResult.Offline => T("Steam antwortet gerade nicht. Der Status ist vielleicht veraltet."),
            _ when Model.Friends.Count == 0 => T("Keine Freunde gefunden. Stelle in Steam deine Freundesliste auf öffentlich, falls hier jemand fehlt."),
            _ => null
        });
        if (!top) return;
        UpdateLayout();
        Nav.FocusKey(key);
    }

    private static string GroupName(FriendState s) => s switch { FriendState.InGame => T("Im Spiel"), FriendState.Online => T("Online"), FriendState.Offline => T("Offline"), _ => T("Status verborgen") };
    private static string StateText(Friend f) => f.State == FriendState.InGame ? f.Game ?? T("Im Spiel") : GroupName(f.State);
    private static bool Away(Friend f) => f.State is FriendState.Offline or FriendState.Unknown;
    private static Color StateColor(Friend f) => f.State switch { FriendState.InGame => InGame, FriendState.Online => Online, _ => Color.Parse("#8A9099") };
    private static string Summary(IReadOnlyList<Friend> all) => T($"{all.Count(f => f.State == FriendState.InGame)} im Spiel, {all.Count(f => f.State == FriendState.Online)} online");

    private Border Face(Friend f, double size, double radius, bool picture)
    {
        var face = new Panel { Children = { Ui.Text(f.Name[..1].ToUpper(), size * 0.45, Colors.White, FontWeight.SemiBold).At(HorizontalAlignment.Center, VerticalAlignment.Center) } };
        var color = Color.Parse(ProfileColors[f.Id % (ulong)ProfileColors.Length]);
        // Wer weg ist, verliert Farbe, aber nicht seinen Namen
        if (Away(f)) color = Decor.Mix(color, Color.Parse("#59606B"), 0.78);
        if (f.Avatar is { } url && picture) { var photo = new Panel { Opacity = Away(f) ? 0.6 : 1 }; LoadInto(photo, url, 128); face.Children.Add(photo); }
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = face, Background = Ui.Brush(color) };
    }

    private NavItem FriendItem(Friend f, double w, double h, double radius) => new() { Key = "friend:" + f.Id, Group = "overlay", Width = w, Height = h, CornerRadius = new CornerRadius(radius), Confirm = () => ShowFriend(f) };

    private TextBlock Note(string? text, double width, Color? color = null)
    {
        var t = Wrapped(text ?? "", 23, color ?? Skin.Muted, 6, width);
        t.IsVisible = text is not null;
        return t;
    }

    /// <summary>Das Spiel des Freundes, wenn es auch hier in der Bibliothek liegt.</summary>
    /// <summary>Freunde, die dieses Spiel gerade spielen.</summary>
    internal IEnumerable<Friend> Playing(Game g) => Model.Friends.Where(f => f.Game is not null && GameInfoService.Normalize(g.Title) == GameInfoService.Normalize(f.Game));
    private Game? SameGame(Friend f) => f.Game is null ? null : Model.Visible.FirstOrDefault(g => GameInfoService.Normalize(g.Title) == GameInfoService.Normalize(f.Game));

    private Control FriendGuide(IReadOnlyList<Friend> friends, string? note, NavItem? close)
    {
        const double width = 560;
        var column = Ui.Column(6, Note(note, width - 40));
        foreach (var group in friends.GroupBy(f => f.State))
        {
            var heading = Ui.Text($"{GroupName(group.Key).ToUpper()}   {group.Count()}", 18, Skin.Muted, FontWeight.Bold);
            heading.Margin = new Thickness(6, 20, 0, 6);
            column.Children.Add(heading);
            foreach (var f in group)
            {
                var item = FriendItem(f, width, 88, 6);
                item.BorderThickness = new Thickness(3);
                var bar = new Border { Width = 6, Background = Ui.Brush(StateColor(f)), Opacity = Away(f) ? 0.35 : 1 };
                var words = Ui.Column(2, Ui.Text(f.Name, 25, Away(f) ? Skin.Muted : Skin.Text, FontWeight.SemiBold, 400), Ui.Text(StateText(f), 19, Away(f) ? Skin.Muted : StateColor(f), maxWidth: 400));
                foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
                words.VerticalAlignment = VerticalAlignment.Center;
                item.Child = new Border { CornerRadius = new CornerRadius(3), ClipToBounds = true, Child = Ui.Row(18, bar, Face(f, 82, 0, column.Children.Count < 80), words) };
                item.Look = on => { item.Background = Ui.Brush(on ? Skin.Accent : Color.Parse("#2B332D")); item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; ((TextBlock)words.Children[0]).Foreground = Ui.Brush(on || !Away(f) ? Skin.Text : Skin.Muted); ((TextBlock)words.Children[1]).Foreground = Ui.Brush(on ? Colors.White : Away(f) ? Skin.Muted : StateColor(f)); };
                item.Look(false);
                column.Children.Add(item);
            }
        }
        if (close is not null) column.Children.Add(close);
        column.Margin = new Thickness(0, 0, 0, 30);
        var roll = Rolling(column);
        Grid.SetRow(roll, 1);
        var head = Ui.Column(2, Ui.Row(18, Ui.Icon("friends", 40, Skin.Text), Ui.Text(T("Freunde"), 40, Skin.Text, Skin.TitleWeight)), Ui.Text(friends.Count == 0 ? " " : Summary(friends), 21, Skin.Muted).At(HorizontalAlignment.Left, VerticalAlignment.Center));
        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left, Width = width + 76, Padding = new Thickness(36, 46, 34, 74), Background = Decor.Fade(Color.Parse("#FF1D231F"), Color.Parse("#FF121613")), BorderBrush = Ui.Brush(Skin.Accent), BorderThickness = new Thickness(0, 0, 5, 0),
            BoxShadow = BoxShadows.Parse("0 0 80 0 #A0000000"), Child = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { head, roll } }
        };
    }

    private Control FriendCards(IReadOnlyList<Friend> friends, string? note, NavItem? close)
    {
        var shelf = new Shelf(236, 300, 1.35, 18, VerticalAlignment.Bottom);
        shelf.Scrolled += i => Nav.Focus(i);
        foreach (var (i, f) in friends.Index())
        {
            var item = FriendItem(f, 236, 318, 28);
            item.Transitions = [Ui.Number(WidthProperty, 240), Ui.Number(HeightProperty, 240)];
            var face = Face(f, 124, 62, i < 80);
            var dot = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = Ui.Brush(StateColor(f)), BorderBrush = Ui.Brush(Color.Parse("#1C2130")), BorderThickness = new Thickness(5), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
            var words = Ui.Column(4, Ui.Text(f.Name, 25, Skin.Text, FontWeight.Medium, 200), Ui.Text(StateText(f), 20, Skin.Muted, maxWidth: 200));
            foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Center;
            var inside = Ui.Column(22, new Panel { Width = 124, Height = 124, Children = { face, dot }, HorizontalAlignment = HorizontalAlignment.Center }, words).At(HorizontalAlignment.Center, VerticalAlignment.Center);
            inside.RenderTransform = Ui.Scale(1);
            inside.Transitions = [Ui.Move(240)];
            var back = new Panel { ClipToBounds = true };
            if (SameGame(f) is { } game) { var art = new GameArt(game, 300, 405, 300) { Opacity = 0.28, Named = false }; art.Show(true); back.Children.Add(art); }
            item.Child = new Border { CornerRadius = new CornerRadius(27), ClipToBounds = true, BorderBrush = Ui.Brush(Colors.White, 0.16), BorderThickness = new Thickness(1.5), Child = new Panel { Children = { back, inside } } };
            item.Look = on => { item.Background = on ? Decor.Fade(Color.Parse("#F0505A78"), Color.Parse("#F02A3044"), 0.4) : Decor.Fade(Color.Parse("#D0333A50"), Color.Parse("#D01A1F2D"), 0.4); inside.RenderTransform = Ui.Scale(on ? 1.16 : 1); ((TextBlock)words.Children[1]).Foreground = Ui.Brush(on ? Color.Parse("#E4E9F6") : Skin.Muted); };
            item.Look(false);
            shelf.Add(item);
        }
        var column = Ui.Column(24, Ui.Column(4, Ui.Text(T("Freunde"), 54, Skin.Text, Skin.TitleWeight).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Text(Summary(friends), 24, Skin.Muted).At(HorizontalAlignment.Left, VerticalAlignment.Center)), Note(note, 1000));
        if (close is not null) { close.HorizontalAlignment = HorizontalAlignment.Left; column.Children.Add(close); } else column.Children.Add(shelf);
        return new Panel { Background = Decor.Fade(Color.Parse("#2005060A"), Color.Parse("#FF05060A")), Children = { column.At(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, new Thickness(100, 0, 0, 130)), OverlayHints((PadAction.Confirm, T("Auswählen")), (PadAction.Back, T("Schließen"))) } };
    }

    private Control FriendList(IReadOnlyList<Friend> friends, string? note, NavItem? close)
    {
        var list = Ui.Column(0);
        foreach (var (i, f) in friends.Index())
        {
            var item = FriendItem(f, double.NaN, 104, 0);
            (item.BorderThickness, item.Padding) = (new Thickness(0, 0, 0, 1.5), new Thickness(100, 0));
            var state = Ui.Row(14, new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Ui.Brush(StateColor(f)), VerticalAlignment = VerticalAlignment.Center }, Ui.Text(GroupName(f.State), 23, Away(f) ? Color.Parse("#DCE9FB") : Skin.Text));
            item.Child = new Panel
            {
                Children =
                {
                    Ui.Row(30, Face(f, 78, 0, i < 80), Ui.Text(f.Name, 30, Away(f) ? Color.Parse("#DCE9FB") : Skin.Text, FontWeight.Light, 520)).At(HorizontalAlignment.Left, VerticalAlignment.Center),
                    Ui.Text(f.Game ?? "", 25, Skin.Text, maxWidth: 560).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(760, 0, 0, 0)), state.At(HorizontalAlignment.Right, VerticalAlignment.Center)
                }
            };
            item.Look = on => { item.Background = on ? Decor.Fade(Color.Parse("#D01565C0"), Color.Parse("#301565C0"), 1, 0) : Brushes.Transparent; item.BorderBrush = Ui.Brush(Colors.White, on ? 0.9 : 0.16); };
            item.Look(false);
            list.Children.Add(item);
        }
        if (close is not null) { (close.Width, close.HorizontalAlignment, close.Margin) = (420, HorizontalAlignment.Left, new Thickness(100, 0)); list.Children.Add(close); }
        Style.Cascade(Skin, list.Children);
        var roll = Rolling(list);
        var hint = Note(note, 1500);
        hint.Margin = new Thickness(100, 0, 0, 20);
        Grid.SetRow(hint, 1);
        Grid.SetRow(roll, 2);
        var head = new Border
        {
            Height = 170, Padding = new Thickness(100, 0), BorderBrush = Ui.Brush(Colors.White, 0.4), BorderThickness = new Thickness(0, 0, 0, 1.5), Margin = new Thickness(0, 0, 0, 0),
            Child = new Panel { Children = { Ui.Row(28, Ui.Icon("friends", 62, Skin.Text), Ui.Text(T("Freunde"), 54, Skin.Text, Skin.TitleWeight)).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Text(Summary(friends), 24, Skin.Muted).At(HorizontalAlignment.Right, VerticalAlignment.Center) } }
        };
        return new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom), Children = { new Ambient(Skin), new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Margin = new Thickness(0, 0, 0, 70), ClipToBounds = true, Children = { head, hint, roll } }, OverlayHints((PadAction.Confirm, T("Auswählen")), (PadAction.Back, T("Schließen"))) } };
    }

    private Control FriendCircles(IReadOnlyList<Friend> friends, string? note, NavItem? close)
    {
        var column = Ui.Column(10, Note(note, 1100));
        foreach (var group in friends.GroupBy(f => f.State))
        {
            var heading = Ui.Row(12, new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(9), Background = Ui.Brush(StateColor(group.First())), VerticalAlignment = VerticalAlignment.Center }, Ui.Text($"{GroupName(group.Key)} ({group.Count()})", 25, Skin.Text, FontWeight.SemiBold));
            heading.Margin = new Thickness(10, column.Children.Count > 1 ? 14 : 0, 0, 0);
            var grid = new WrapPanel { ItemSpacing = 10, LineSpacing = 10 };
            foreach (var (i, f) in group.Index())
            {
                var item = FriendItem(f, 206, 218, 14);
                var ring = new Border { CornerRadius = new CornerRadius(66), BorderThickness = new Thickness(6), Padding = new Thickness(5), BorderBrush = Ui.Brush(StateColor(f), Away(f) ? 0.3 : 1), Child = Face(f, 110, 55, i < 80), HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = Ui.Scale(1), Transitions = [Ui.Move(200)] };
                var words = Ui.Column(0, Ui.Text(f.Name, 22, Skin.Text, FontWeight.SemiBold, 190), Ui.Text(f.Game ?? " ", 18, Skin.Muted, maxWidth: 190));
                foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Center;
                item.Child = Ui.Column(8, ring, words).At(HorizontalAlignment.Center, VerticalAlignment.Center);
                item.Look = on => { item.Background = on ? Ui.Brush(Color.Parse("#EAF7FB")) : Brushes.Transparent; ring.RenderTransform = Ui.Scale(on ? 1.06 : 1); };
                item.Look(false);
                grid.Children.Add(item);
            }
            Style.Cascade(Skin, grid.Children);
            column.Children.AddRange([heading, grid]);
        }
        if (close is not null) column.Children.Add(close);
        column.Margin = new Thickness(50, 26, 40, 40);
        var top = new Border { Height = 104, Background = Ui.Brush(Color.Parse("#8A4FC4")), Child = new Panel { Margin = new Thickness(50, 0), Children = { Ui.Row(20, Ui.Icon("friends", 46, Colors.White), Ui.Text(T("Freunde"), 38, Colors.White, FontWeight.SemiBold)).At(HorizontalAlignment.Left, VerticalAlignment.Center), Ui.Text(Summary(friends), 23, Colors.White).At(HorizontalAlignment.Right, VerticalAlignment.Center) } } };
        var roll = Rolling(column);
        Grid.SetRow(roll, 1);
        return new Border
        {
            Width = 1200, Height = 900, CornerRadius = new CornerRadius(20), ClipToBounds = true, Background = Brushes.White, Child = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), Children = { top, roll } }
        }.At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 30));
    }

    // ---------- Profile ----------

    /// <param name="Data">Leer für „Neues Profil“.</param>
    private sealed record Seat(string Key, string Name, ProfileData? Data, Action Go);

    public void ShowProfiles()
    {
        if (Model.Session.Phase != SessionPhase.Idle) { Toast(T("Das Profil lässt sich wechseln, sobald das Spiel beendet ist")); return; }
        var profiles = Core.Profiles.All(Model.Config);
        Overlay? me = null;
        var seats = profiles.Select(p => new Seat("profile:" + p.Id, p.Name, p, () => { Remove(me!); UseProfile(p.Id); })).ToList();
        if (profiles.Count < Config.MaxProfiles)
            seats.Add(new("profile:new", T("Neues Profil"), null, () => ShowKeyboard("Name", "", name =>
            {
                string? id = null;
                Model.Store.Update(c => id = Core.Profiles.Add(c, name)?.Id);
                Remove(me!);
                if (id is null) return;
                UseProfile(id);
                ChooseSkin(); // ein neues Profil sucht sich gleich seine Welt aus
            })));
        var page = new Panel { Background = Ui.Brush(Skin.BgBottom) };
        page.Children.AddRange(Skin.Id switch
        {
            "xbox" => ProfileCards(seats),
            "ps5" => ProfileLights(seats),
            "ps4" => ProfileBand(seats),
            "switch" => ProfileBadges(seats),
            _ => ProfileSlats(seats)
        });
        page.Children.Add(OverlayHints((PadAction.Confirm, T("Auswählen")), (PadAction.Menu, T("Löschen")), (PadAction.Back, T("Schließen"))));
        me = Push(page, handle: a =>
        {
            if (a != PadAction.Menu || profiles.FirstOrDefault(p => "profile:" + p.Id == Nav.Current?.Key) is not { } p) return false;
            if (p.Id == Model.Config.ProfileId) { Toast(T("Das aktive Profil lässt sich nicht löschen. Wechsle vorher in ein anderes.")); return true; }
            Ask(T($"Profil „{p.Name}“ löschen?"), T("Favoriten, Ordner und Spielzeit dieses Profils sind dann weg. Die Spiele bleiben installiert."),
                (T("Löschen"), () => { Model.RemoveProfile(p.Id); Remove(me!); ShowProfiles(); }), (T("Abbrechen"), () => { }));
            return true;
        });
        Nav.FocusKey("profile:" + Model.Config.ProfileId);
    }

    private static string Who => T("Wer spielt?");
    private static string WhyProfiles => T("Jedes Profil hat eigenen Skin, Favoriten, Ordner und Spielzeit.");
    private static Color ColorOf(Seat s) => s.Data is { } p ? Color.Parse(ProfileColors[p.Color % ProfileColors.Length]) : Color.Parse("#5A6470");
    private static string Details(Seat s) => s.Data is { } p ? $"{Skin.Get(p.Skin).Name}{(p.Stats.Values.Sum(x => x.Seconds) is >= 3600 and var played ? T($", {played / 3600:N0} Std.") : "")}" : T("Eigene Welt anlegen");
    private NavItem SeatItem(Seat s, double w, double h, double radius) => new() { Key = s.Key, Group = "overlay", Width = w, Height = h, CornerRadius = new CornerRadius(radius), Confirm = s.Go };

    private Control SeatFace(Seat s, double size, bool square = false)
    {
        if (s.Data is not { } p) return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(square ? 0 : size / 2), Background = Ui.Brush(Skin.Muted, 0.25), Child = Ui.Icon("plus", size * 0.36, Skin.Text).At(HorizontalAlignment.Center, VerticalAlignment.Center) };
        var face = Avatar(size, p.Name, p.Picture, p.Color);
        if (square) face.CornerRadius = default;
        return face;
    }

    private Control[] ProfileCards(List<Seat> seats)
    {
        var row = new WrapPanel { ItemSpacing = 16, LineSpacing = 16, MaxWidth = 1740 };
        foreach (var s in seats)
        {
            var item = SeatItem(s, 330, 440, 9);
            (item.BorderThickness, item.Padding) = (new Thickness(4), new Thickness(3));
            var color = ColorOf(s);
            var band = new Border { Height = 112, VerticalAlignment = VerticalAlignment.Bottom, Padding = new Thickness(24, 0) };
            var words = Ui.Column(2, Ui.Text(s.Name, 31, Skin.Text, FontWeight.SemiBold, 270), Ui.Text(Details(s), 20, Skin.Text, maxWidth: 270));
            foreach (var line in words.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
            band.Child = words.At(HorizontalAlignment.Left, VerticalAlignment.Center);
            item.Child = new Border { CornerRadius = new CornerRadius(4), ClipToBounds = true, Background = Decor.Fade(Decor.Mix(color, Colors.White, 0.08), Decor.Mix(color, Colors.Black, 0.65), 0.4), Child = new Panel { Children = { SeatFace(s, 190).At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 62, 0, 0)), band } } };
            item.Look = on => { band.Background = Ui.Brush(on ? Skin.Accent : Color.Parse("#171C19"), on ? 1 : 0.9); item.BorderBrush = on ? Ui.Brush(Skin.Ring) : Brushes.Transparent; };
            item.Look(false);
            row.Children.Add(item);
        }
        Style.Cascade(Skin, row.Children);
        var title = Ui.Column(8, Ui.Text(Who, 64, Skin.Text, Skin.TitleWeight), Ui.Text(WhyProfiles, 25, Skin.Muted));
        foreach (var line in title.Children) line.HorizontalAlignment = HorizontalAlignment.Left;
        return [new Ambient(Skin), Ui.Column(46, title, row).At(HorizontalAlignment.Left, VerticalAlignment.Center, new Thickness(100, 0, 0, 0))];
    }

    private Control[] ProfileLights(List<Seat> seats)
    {
        var light = new Border { Width = 1700, Height = 1300, IsHitTestVisible = false };
        var row = Ui.Row(26);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var s in seats)
        {
            var face = SeatFace(s, 200);
            var ring = new Border { CornerRadius = new CornerRadius(120), BorderThickness = new Thickness(5), Padding = new Thickness(9), Child = face, HorizontalAlignment = HorizontalAlignment.Center, RenderTransform = Ui.Scale(1), Transitions = [Ui.Move(260)] };
            var name = Ui.Text(s.Name, 29, Skin.Text, FontWeight.Medium, 240);
            var more = Ui.Text(Details(s), 20, Skin.Muted, maxWidth: 260);
            name.HorizontalAlignment = more.HorizontalAlignment = HorizontalAlignment.Center;
            var item = SeatItem(s, 280, 360, 40);
            item.Child = Ui.Column(18, ring, Ui.Column(4, name, more)).At(HorizontalAlignment.Center, VerticalAlignment.Center);
            item.Look = on => { ring.BorderBrush = on ? Brushes.White : Brushes.Transparent; ring.RenderTransform = Ui.Scale(on ? 1.08 : 0.84); name.Opacity = on ? 1 : 0.7; more.Opacity = on ? 1 : 0; if (on) light.Background = Decor.Glow(ColorOf(s), 0.55); };
            item.Look(false);
            row.Children.Add(item);
        }
        Style.Cascade(Skin, row.Children);
        var title = Ui.Column(10, Ui.Text(Who, 60, Skin.Text, Skin.TitleWeight).At(HorizontalAlignment.Center, VerticalAlignment.Center), Ui.Text(WhyProfiles, 24, Skin.Muted).At(HorizontalAlignment.Center, VerticalAlignment.Center));
        return [light.At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 60, 0, 0)), new Ambient(Skin), Ui.Column(40, title, row).At(HorizontalAlignment.Center, VerticalAlignment.Center)];
    }

    private Control[] ProfileBand(List<Seat> seats)
    {
        var row = Ui.Row(18);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        foreach (var s in seats)
        {
            var name = Ui.Text(s.Name, 28, Skin.Text, FontWeight.Light, 220);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            var face = new Border { Width = 220, Height = 220, Child = SeatFace(s, 220, true), HorizontalAlignment = HorizontalAlignment.Center, Transitions = [Ui.Move(200)], RenderTransform = Ui.Scale(1) };
            var line = new Border { Height = 4, Width = 220, HorizontalAlignment = HorizontalAlignment.Center };
            var item = SeatItem(s, 240, 330, 0);
            item.Child = Ui.Column(16, face, name, line).At(HorizontalAlignment.Center, VerticalAlignment.Center);
            item.Look = on => { face.RenderTransform = Ui.Scale(on ? 1 : 0.88); name.Opacity = on ? 1 : 0.65; line.Background = on ? Brushes.White : Brushes.Transparent; item.Background = on ? Decor.Fade(Color.Parse("#501E88E5"), Color.Parse("#C01E88E5")) : Brushes.Transparent; };
            item.Look(false);
            row.Children.Add(item);
        }
        Style.Cascade(Skin, row.Children);
        var title = Ui.Text(Who, 62, Skin.Text, Skin.TitleWeight);
        var note = Ui.Text(WhyProfiles, 24, Skin.Muted);
        var band = new Border { Height = 440, Background = Ui.Brush(Color.Parse("#062554"), 0.6), BorderBrush = Ui.Brush(Colors.White, 0.5), BorderThickness = new Thickness(0, 1.5), Child = row };
        row.VerticalAlignment = VerticalAlignment.Center;
        return
        [
            new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Ambient(Skin), title.At(HorizontalAlignment.Left, VerticalAlignment.Top, new Thickness(100, 170, 0, 0)), band.At(HorizontalAlignment.Stretch, VerticalAlignment.Center, new Thickness(0, 60, 0, 0)),
            note.At(HorizontalAlignment.Left, VerticalAlignment.Bottom, new Thickness(100, 0, 0, 180))
        ];
    }

    private Control[] ProfileBadges(List<Seat> seats)
    {
        var row = new WrapPanel { ItemSpacing = 26, LineSpacing = 26, MaxWidth = 1700, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var s in seats)
        {
            var color = s.Data is null ? Color.Parse("#9AA0A6") : ColorOf(s);
            var item = SeatItem(s, 290, 400, 22);
            (item.BoxShadow, item.Transitions, item.RenderTransform) = (BoxShadows.Parse("0 12 34 0 #2A000000"), [Ui.Move(240)], Ui.Scale(1));
            var name = Ui.Text(s.Name, 30, Skin.Text, FontWeight.SemiBold, 250);
            var more = Ui.Text(Details(s), 20, Skin.Muted, maxWidth: 250);
            name.HorizontalAlignment = more.HorizontalAlignment = HorizontalAlignment.Center;
            item.Child = new Border
            {
                CornerRadius = new CornerRadius(22), ClipToBounds = true, Background = Brushes.White, Child = new Panel
                {
                    Children =
                    {
                        new Border { Height = 150, Background = Ui.Brush(color), VerticalAlignment = VerticalAlignment.Top },
                        new Border { Width = 190, Height = 190, CornerRadius = new CornerRadius(95), Background = Brushes.White, Child = SeatFace(s, 172).At(HorizontalAlignment.Center, VerticalAlignment.Center) }.At(HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, 52, 0, 0)),
                        Ui.Column(4, name, more).At(HorizontalAlignment.Center, VerticalAlignment.Bottom, new Thickness(0, 0, 0, 42))
                    }
                }
            };
            item.Look = on => item.RenderTransform = Ui.Scale(on ? 1.05 : 1);
            item.Look(false);
            row.Children.Add(item);
        }
        Style.Cascade(Skin, row.Children);
        var title = Ui.Column(8, Ui.Text(Who, 54, Skin.Text, FontWeight.SemiBold).At(HorizontalAlignment.Center, VerticalAlignment.Center), Ui.Text(WhyProfiles, 24, Skin.Muted).At(HorizontalAlignment.Center, VerticalAlignment.Center));
        return [new Panel { Background = Decor.Fade(Skin.BgTop, Skin.BgBottom) }, new Ambient(Skin), Ui.Column(50, title, row).At(HorizontalAlignment.Center, VerticalAlignment.Center, new Thickness(0, 0, 0, 30))];
    }

}
