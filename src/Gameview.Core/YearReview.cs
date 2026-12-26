using System.Globalization;
using Gameview.Core.Library;

namespace Gameview.Core;

/// <summary>Merkt sich, an welchem Tag wie lange was gespielt wurde.</summary>
public static class PlayDiary
{
    private const string Format = "yyyy-MM-dd";
    public static string Key(DateTime day) => day.ToString(Format, CultureInfo.InvariantCulture);
    public static DateTime? Day(string key) => DateTime.TryParseExact(key, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>Eine Runde, die eben zu Ende ging. Über Mitternacht hinaus zählt sie für beide Tage.</summary>
    public static void Add(Config c, string game, DateTime end, long seconds)
    {
        while (seconds > 0)
        {
            var today = Math.Min(seconds, Math.Max(1, (long)(end - end.Date).TotalSeconds));
            var key = Key(end);
            if (!c.Days.TryGetValue(key, out var day)) c.Days[key] = day = [];
            day[game] = day.GetValueOrDefault(game) + today;
            seconds -= today;
            end = end.Date.AddTicks(-1);
        }
    }
}

/// <summary>Zahlen für „Dein Jahr“.</summary>
public sealed class YearReview
{
    public required int Year { get; init; }
    /// <summary>Tag, ab dem Gameview mitgezählt hat, falls das nicht das ganze Jahr war.</summary>
    public DateTime? Since { get; init; }
    /// <summary>true: es gibt noch kaum Aufzeichnungen, die Stunden sind die gesamte Spielzeit der dieses Jahr gespielten Spiele.</summary>
    public bool Lifetime { get; init; }
    public long Seconds { get; init; }
    public IReadOnlyList<(Game Game, long Seconds)> Top { get; init; } = [];
    public int GamesPlayed { get; init; }
    public int DaysPlayed { get; init; }
    public (DateTime Day, long Seconds)? Longest { get; init; }
    public DayOfWeek? Weekday { get; init; }
    public IReadOnlyList<long> Months { get; init; } = new long[12];
    public IReadOnlyList<UnlockedTrophy> Trophies { get; init; } = [];
    public UnlockedTrophy? Rarest { get; init; }
    public bool Empty => Top.Count == 0 && Trophies.Count == 0;
    public string Style { get; init; } = "";

    /// <summary>Welches Jahr jetzt interessant ist: im Januar noch das vergangene.</summary>
    public static int Current(DateTime now) => now.Month == 1 ? now.Year - 1 : now.Year;

    public static YearReview Build(int year, Config config, IReadOnlyList<Game> games, IReadOnlyList<UnlockedTrophy> trophies)
    {
        var known = games.DistinctBy(g => g.Id).ToDictionary(g => g.Id);
        var days = config.Days.Select(d => (Day: PlayDiary.Day(d.Key), Played: d.Value)).Where(d => d.Day?.Year == year).Select(d => (Day: d.Day!.Value, d.Played)).OrderBy(d => d.Day).ToList();
        var perGame = days.SelectMany(d => d.Played).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Sum(p => p.Value));
        var total = perGame.Values.Sum();
        var firstEver = config.Days.Keys.Select(PlayDiary.Day).OfType<DateTime>().DefaultIfEmpty(DateTime.MaxValue).Min();
        var won = trophies.Where(t => t.At.Year == year).OrderBy(t => t.At).ToList();
        var rarest = won.Where(t => t.Trophy.Percent is > 0).MinBy(t => t.Trophy.Percent);

        // Wer Gameview gerade erst benutzt, soll trotzdem etwas sehen, aber ehrlich beschriftet
        var older = games.Where(g => g.LastPlayed?.ToLocalTime().Year == year && g.PlaySeconds >= 600).ToList();
        if (total < 5 * 3600 && older.Sum(g => g.PlaySeconds) > total)
            return new YearReview
            {
                Year = year, Lifetime = true, Seconds = older.Sum(g => g.PlaySeconds), GamesPlayed = older.Count, Trophies = won, Rarest = rarest,
                Top = older.OrderByDescending(g => g.PlaySeconds).Take(5).Select(g => (g, g.PlaySeconds)).ToList(),
                Style = StyleOf(older.Select(g => g.PlaySeconds).ToList(), won.Count, null)
            };

        var perDay = days.Select(d => (d.Day, Seconds: d.Played.Values.Sum())).Where(d => d.Seconds > 0).ToList();
        var months = new long[12];
        foreach (var d in perDay) months[d.Day.Month - 1] += d.Seconds;
        DayOfWeek? weekday = perDay.Count == 0 ? null : perDay.GroupBy(d => d.Day.DayOfWeek).MaxBy(g => g.Sum(d => d.Seconds))!.Key;
        return new YearReview
        {
            Year = year, Seconds = total, GamesPlayed = perGame.Count(p => p.Value >= 60), DaysPlayed = perDay.Count, Months = months, Trophies = won, Rarest = rarest,
            Since = firstEver.Year == year && firstEver.DayOfYear > 7 ? firstEver : null,
            Top = perGame.Where(p => known.ContainsKey(p.Key)).OrderByDescending(p => p.Value).Take(5).Select(p => (known[p.Key], p.Value)).ToList(),
            Longest = perDay.Count == 0 ? null : perDay.MaxBy(d => d.Seconds), Weekday = weekday,
            Style = StyleOf(perGame.Values.ToList(), won.Count, weekday)
        };
    }

    private static string StyleOf(List<long> perGame, int trophies, DayOfWeek? weekday)
    {
        var total = perGame.Sum();
        if (trophies >= 50) return T("TROPHÄENJAGD");
        if (total > 0 && perGame.Count > 1 && perGame.Max() > total * 0.6) return T("EINE GROSSE LIEBE");
        if (perGame.Count >= 12) return T("ENTDECKUNGSLUST");
        if (weekday is DayOfWeek.Saturday or DayOfWeek.Sunday) return T("WOCHENENDPROFI");
        return total >= 200 * 3600 ? T("VOLLGAS") : T("GENUSSMODUS");
    }
}
