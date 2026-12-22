using System.Text;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Library;

namespace Gameview.Tests;

/// <summary>Profile, Tagebuch, Jahresrückblick, Trophäen und alte Konsolen.</summary>
public sealed class NewsTests : IDisposable
{
    private readonly TempDir _t = new();
    public void Dispose() => _t.Dispose();

    private static Game G(string id, long seconds = 0, DateTime? last = null) =>
        new() { Id = id, Store = "Steam", Title = id, Launch = LaunchKind.Exe, LaunchTarget = "x", PlaySeconds = seconds, LastPlayed = last };

    // ---- Profile ----

    [Fact]
    public void Profile_trennen_Skin_Favoriten_und_Spielzeit()
    {
        var store = new ConfigStore(_t.Root + "/config.json");
        var game = G("steam:1", 7200, new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc));
        string id = "";
        store.Update(c =>
        {
            c.Favorites.Add("steam:1"); c.Skin = "ps5"; c.Stats["steam:1"] = new GameStats { Seconds = 9000 };
            id = Profiles.Add(c, "Mira")!.Id;
        });
        GameLibrary.Apply(game, store.Data);
        Assert.Equal((9000, true), (game.PlaySeconds, game.Favorite));

        store.Update(c => { Assert.True(Profiles.Switch(c, id)); c.Skin = "switch"; c.Stats["steam:1"] = new GameStats { Seconds = 60 }; });
        GameLibrary.Apply(game, store.Data);
        Assert.Equal((60, false, "Mira"), (game.PlaySeconds, game.Favorite, store.Data.ProfileName));
        Assert.Null(game.LastPlayed);

        var again = new ConfigStore(_t.Root + "/config.json");
        again.Update(c => Assert.True(Profiles.Switch(c, "1")));
        GameLibrary.Apply(game, again.Data);
        Assert.Equal((9000, true, "ps5"), (game.PlaySeconds, game.Favorite, again.Data.Skin));
        Assert.NotNull(game.LastPlayed);
        Assert.Equal(["1", id], Profiles.All(again.Data).Select(p => p.Id));
        Assert.Equal("switch", Profiles.All(again.Data)[1].Skin);
    }

    [Fact]
    public void Profile_haben_eine_Obergrenze_und_das_aktive_bleibt()
    {
        var c = new Config();
        for (var i = 1; i < Config.MaxProfiles; i++) Assert.NotNull(Profiles.Add(c, "P" + i));
        Assert.Null(Profiles.Add(c, "zu viel"));
        Assert.Equal(Config.MaxProfiles, Profiles.All(c).Select(p => p.Color).Distinct().Count());
        Assert.Null(Profiles.Remove(c, c.ProfileId));
        Assert.False(Profiles.Switch(c, "gibtsnicht"));
        Assert.NotNull(Profiles.Remove(c, "3"));
        Assert.Equal(Config.MaxProfiles - 1, Profiles.All(c).Count);
    }

    // ---- Tagebuch und Rückblick ----

    [Fact]
    public void Runde_ueber_Mitternacht_zaehlt_fuer_beide_Tage()
    {
        var c = new Config();
        PlayDiary.Add(c, "a", new DateTime(2027, 1, 1, 1, 0, 0), 3 * 3600);
        Assert.Equal(3600, c.Days["2027-01-01"]["a"]);
        Assert.Equal(2 * 3600, c.Days["2026-12-31"]["a"]);
        PlayDiary.Add(c, "a", new DateTime(2027, 1, 1, 0, 0, 0), 60); // genau um Mitternacht
        Assert.Equal(3 * 3600 + 60, c.Days.Values.Sum(d => d["a"]));
    }

    [Fact]
    public async Task Spielsitzung_schreibt_ins_Tagebuch()
    {
        var system = new FakeSystem();
        var store = new ConfigStore(null);
        system.OnLaunch = _ => { lock (system.List) system.List[7] = new FakeSystem.Proc { Name = "a", Path = @"C:\S\a.exe" }; };
        var session = new GameSession(system, new Optimizer(system, store), store) { Interval = TimeSpan.FromMilliseconds(40), EmptyChecks = 1 };
        _ = Task.Delay(1500).ContinueWith(_ => system.Kill(7));
        await session.Start(new Game { Id = "x", Store = "S", Title = "x", Launch = LaunchKind.Exe, LaunchTarget = "a", Folders = [@"C:\S"] });
        Assert.InRange(store.Data.Days.Values.Sum(d => d["x"]), 1, 3);
    }

    private static UnlockedTrophy Won(DateTime at, double percent) => new(1, "Spiel", new Trophy("t" + percent, "T", "", false, null, null) { Percent = percent, Unlocked = at }, at);

    [Fact]
    public void Rueckblick_zaehlt_nur_das_gewaehlte_Jahr()
    {
        var c = new Config();
        void Play(string day, string game, int hours) => (c.Days.TryGetValue(day, out var d) ? d : c.Days[day] = [])[game] = hours * 3600;
        Play("2025-12-31", "a", 9); Play("2026-03-07", "a", 2); Play("2026-03-07", "b", 6); Play("2026-07-11", "a", 3); Play("2026-07-13", "weg", 1);
        var r = YearReview.Build(2026, c, [G("a", 999999), G("b")], [Won(new(2026, 4, 1), 40), Won(new(2026, 5, 1), 3), Won(new(2025, 5, 1), 1)]);
        Assert.False(r.Lifetime);
        Assert.Equal(12 * 3600, r.Seconds);
        Assert.Equal([("b", 6 * 3600L), ("a", 5 * 3600L)], r.Top.Select(t => (t.Game.Id, t.Seconds)));
        Assert.Equal((3, 3, DayOfWeek.Saturday), (r.GamesPlayed, r.DaysPlayed, r.Weekday));
        Assert.Equal((new DateTime(2026, 3, 7), 8 * 3600L), r.Longest);
        Assert.Equal((8 * 3600, 4 * 3600), (r.Months[2], r.Months[6]));
        Assert.Equal((2, 3.0), (r.Trophies.Count, r.Rarest!.Trophy.Percent));
        Assert.Null(r.Since); // schon im Vorjahr dabei
    }

    [Fact]
    public void Rueckblick_ohne_Aufzeichnungen_nennt_die_gesamte_Spielzeit_beim_Namen()
    {
        var r = YearReview.Build(2026, new Config(), [G("a", 50000, new(2026, 6, 1)), G("alt", 90000, new(2024, 6, 1))], []);
        Assert.True(r.Lifetime);
        Assert.Equal(["a"], r.Top.Select(t => t.Game.Id));
        Assert.True(YearReview.Build(2026, new Config(), [], []).Empty);
        Assert.Equal((2026, 2026), (YearReview.Current(new(2027, 1, 20)), YearReview.Current(new(2026, 12, 22))));
    }

    // ---- Trophäen ----

    private sealed class Bin
    {
        private readonly MemoryStream _s = new();
        private Bin Key(byte type, string key) { _s.WriteByte(type); _s.Write(Encoding.UTF8.GetBytes(key + "\0")); return this; }
        public Bin Map(string key, Action<Bin> inner) { Key(0, key); inner(this); _s.WriteByte(8); return this; }
        public Bin Text(string key, string value) { Key(1, key); _s.Write(Encoding.UTF8.GetBytes(value + "\0")); return this; }
        public Bin Int(string key, int value) { Key(2, key); _s.Write(BitConverter.GetBytes(value)); return this; }
        public byte[] Done() { _s.WriteByte(8); return _s.ToArray(); }
    }

    private const ulong Me = 76561197960265728 + 42;

    private SteamTrophies Trophies(Func<string, string?>? net = null)
    {
        Directory.CreateDirectory(_t.Root + "/appcache/stats");
        File.WriteAllBytes(_t.Root + "/appcache/stats/UserGameStatsSchema_10.bin", new Bin().Map("10", r => r.Text("gamename", "Nordlicht").Map("stats", s => s
            .Map("1", x => x.Text("type", "1").Text("name", "kills"))
            .Map("2", x => x.Text("type", "4").Map("bits", b => b
                .Map("0", a => a.Text("name", "ERSTER").Map("display", d => d.Map("name", n => n.Text("english", "First").Text("german", "Erster Schritt")).Map("desc", n => n.Text("english", "Go")).Text("hidden", "0").Text("icon", "abc.jpg").Text("icon_gray", "def.jpg")))
                .Map("1", a => a.Text("name", "GEHEIM").Map("display", d => d.Map("name", n => n.Text("english", "Secret")).Text("hidden", "1")))
                .Map("31", a => a.Text("name", "LETZTER")))))).Done());
        var when = (int)new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        File.WriteAllBytes(_t.Root + "/appcache/stats/UserGameStats_42_10.bin", new Bin().Map("cache", c => c.Int("crc", 1).Map("2", s => s.Int("data", 1 | 1 << 31).Map("AchievementTimes", t => t.Int("0", when)))).Done());
        return new SteamTrophies(_t.Root, () => Me, u => Task.FromResult(net?.Invoke(u)));
    }

    [Fact]
    public async Task Trophaeen_kommen_aus_den_Dateien_von_Steam()
    {
        var steam = Trophies(_ => """{"achievementpercentages":{"achievements":[{"name":"ERSTER","percent":"81.7"},{"name":"GEHEIM","percent":2.5}]}}""");
        var list = await steam.WithRarity(10, steam.Of(10));
        Assert.Equal(["Erster Schritt", "Secret", "LETZTER"], list.Select(t => t.Name));
        Assert.Equal((81.7, 2.5, null), (list[0].Percent, list[1].Percent, list[2].Percent));
        Assert.True(list[1] is { Hidden: true, Rare: true, Unlocked: null });
        Assert.Equal(new DateTime(2026, 6, 15, 12, 0, 0, DateTimeKind.Utc), list[0].Unlocked);
        Assert.Equal(DateTime.UnixEpoch, list[2].Unlocked); // freigeschaltet, aber ohne Datum
        Assert.EndsWith("/apps/10/abc.jpg", list[0].Icon);
        var year = await steam.InYear(2026, true);
        Assert.Equal([("Nordlicht", "ERSTER")], year.Select(t => (t.Game, t.Trophy.Id)));
        Assert.Empty(await steam.InYear(2025, false));
    }

    [Fact]
    public async Task Trophaeen_ueberstehen_fehlende_und_kaputte_Dateien()
    {
        var steam = Trophies();
        Assert.Equal(3, (await steam.WithRarity(10, steam.Of(10))).Count); // ohne Netz einfach ohne Seltenheit
        Assert.Empty(steam.Of(11));
        var file = _t.Root + "/appcache/stats/UserGameStatsSchema_10.bin";
        var good = File.ReadAllBytes(file);
        for (var cut = 0; cut < good.Length; cut += 7) { File.WriteAllBytes(file, good[..cut]); steam.Of(10); }
        Assert.Empty(new SteamTrophies(null, () => null).Of(10));
    }

    // ---- Alte Konsolen ----

    [Theory]
    [InlineData("Legend of Zelda, The - A Link to the Past (USA)", "The Legend of Zelda: A Link to the Past")]
    [InlineData("Super Mario World (Europe) (Rev 1) [!]", "Super Mario World")]
    [InlineData("Ace_Combat_04", "Ace Combat 04")]
    public void Namen_werden_lesbar(string raw, string clean) => Assert.Equal(clean, RetroScanner.Clean(raw));

    private RetroPlaces Places() => new([_t.Dir("Programme"), _t.Dir("D")], _t.Dir("Dokumente"), _t.Dir("AppData"), _t.Dir("Local"));

    [Fact]
    public void Retro_findet_Emulatoren_und_ihre_Spiele()
    {
        var places = Places();
        _t.File("Programme/Dolphin-x64/Dolphin.exe");
        _t.File("D/Emulation/tools/leer.txt");
        _t.File("D/Emulatoren/RetroArch-Win64/retroarch.exe");
        var core = _t.File("D/Emulatoren/RetroArch-Win64/cores/snes9x_libretro.dll");
        _t.File("D/Emulation/roms/snes/Super Mario World (USA).sfc");
        _t.File("D/Emulation/roms/snes/liesmich.txt");
        _t.File("D/Emulation/roms/n64/Super Mario 64 (USA).z64"); // kein Kern installiert
        _t.File("Dokumente/Dolphin Emulator/Config/Dolphin.ini", $"[General]\nISOPaths = 1\nISOPath0 = {_t.Dir("Wii-Spiele")}\n");
        var wii = new byte[0x60]; wii[0x18] = 0x5D; wii[0x19] = 0x1C; wii[0x1A] = 0x9E; wii[0x1B] = 0xA3;
        File.WriteAllBytes(_t.Root + "/Wii-Spiele/Galaxy (Europe).iso", wii);
        File.WriteAllBytes(_t.Root + "/Wii-Spiele/Sunshine (Europe).iso", new byte[0x60]);

        var games = new RetroScanner(places, [], true).Scan().OrderBy(g => g.Title).ToList();
        Assert.Equal([("Galaxy", "Wii", "Dolphin"), ("Sunshine", "GameCube", "Dolphin"), ("Super Mario World", "Super Nintendo", "RetroArch")], games.Select(g => (g.Title, g.Store, g.Emulator!)));
        Assert.Contains($"-L \"{core}\"", games[2].LaunchArgs);
        Assert.Contains("Super Mario World (USA).sfc\"", games[2].LaunchArgs);
        Assert.EndsWith("Nintendo_-_Super_Nintendo_Entertainment_System/master/Named_Boxarts/Super%20Mario%20World%20%28USA%29.png", games[2].Cover);
        Assert.StartsWith("-b -e \"", games[0].LaunchArgs);
        // Mehrere Spiele im selben Emulatorordner dürfen nicht als Dubletten verschwinden
        var all = GameLibrary.Scan([new RetroScanner(places, [], false)], new Config()).Games;
        Assert.Equal(3, all.Count);
        Assert.All(all, g => Assert.Null(g.Cover));
    }

    [Fact]
    public void Retro_nimmt_je_Spiel_nur_eine_Datei()
    {
        var places = Places();
        _t.File("Programme/DuckStation/duckstation-qt-x64-ReleaseLTCG.exe");
        foreach (var f in new[] { "Final Fantasy VII (Disc 1).cue", "Final Fantasy VII (Disc 1).bin", "Final Fantasy VII (Disc 2).cue", "Tekken 3 (USA).cue", "Tekken 3 (USA).bin", "Tekken 3 (USA) (Track 2).bin", "scph1001.bin" }) _t.File("Eigene/psx/" + f);
        var games = new RetroScanner(places, [_t.Root + "/Eigene"], false).Scan().Select(g => g.Title).Order().ToList();
        Assert.Equal(["Final Fantasy VII", "Tekken 3"], games);
    }

    [Fact]
    public void Retro_liest_Listen_von_RetroArch_und_PS3_Spiele()
    {
        var places = Places();
        _t.File("D/RetroArch/retroarch.exe");
        _t.File("D/RetroArch/cores/fbneo_libretro.dll");
        var rom = _t.File("Sonstwo/mslug.zip");
        _t.File("D/RetroArch/playlists/FBNeo - Arcade Games.lpl", System.Text.Json.JsonSerializer.Serialize(new { items = new[] { new { path = rom, label = "Metal Slug" }, new { path = "/fehlt.zip", label = "Weg" } } }));
        _t.File("D/RetroArch/playlists/kaputt.lpl", "{");
        _t.File("D/rpcs3-v0.0.30/rpcs3.exe");
        _t.File("D/rpcs3-v0.0.30/dev_hdd0/game/NPEB1/USRDIR/EBOOT.BIN");
        File.WriteAllBytes(_t.Root + "/D/rpcs3-v0.0.30/dev_hdd0/game/NPEB1/PARAM.SFO", Sfo(("CATEGORY", "HG"), ("TITLE", "Journey")));
        var games = new RetroScanner(places, [], false).Scan().Select(g => (g.Title, g.Store)).Order().ToList();
        Assert.Equal([("Journey", "PlayStation 3"), ("Metal Slug", "Arcade")], games);
    }

    private static byte[] Sfo(params (string Key, string Value)[] entries)
    {
        using var s = new MemoryStream();
        using var w = new BinaryWriter(s);
        var keys = Encoding.UTF8.GetBytes(string.Concat(entries.Select(e => e.Key + "\0")));
        var table = 20 + entries.Length * 16;
        w.Write(0x46535000); w.Write(0x101); w.Write(table); w.Write(table + keys.Length); w.Write(entries.Length);
        int k = 0, d = 0;
        foreach (var (key, value) in entries)
        {
            w.Write((ushort)k); w.Write((ushort)0x0204); w.Write(value.Length + 1); w.Write(value.Length + 1); w.Write(d);
            k += key.Length + 1; d += value.Length + 1;
        }
        w.Write(keys);
        foreach (var e in entries) w.Write(Encoding.UTF8.GetBytes(e.Value + "\0"));
        return s.ToArray();
    }

    [Fact]
    public void Waechter_ordnet_einem_Emulator_kein_Spiel_zu()
    {
        var system = new FakeSystem();
        system.List[1] = new FakeSystem.Proc { Name = "dolphin", Path = @"C:\Emu\Dolphin\Dolphin.exe" };
        var game = new Game { Id = "retro:wii:1", Store = "Wii", Title = "Galaxy", Emulator = "Dolphin", Launch = LaunchKind.Exe, LaunchTarget = "x", Folders = [@"C:\Emu\Dolphin"] };
        Assert.Null(new GameWatcher(system, new ConfigStore(null)).Check([game]));
    }
}
