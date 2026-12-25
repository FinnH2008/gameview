using Xunit;
using static Gameview.Race;

namespace Gameview.UiTests;

public sealed class RaceTests
{
    private const double Dt = 1 / 60.0;

    /// <summary>Fährt bis zum Ende, höchstens zwei Minuten.</summary>
    private static (Race Race, List<(double At, News News)> Log) Drive(Func<Race, (double Gas, double Brake, double Steer)> pilot)
    {
        var race = new Race();
        var log = new List<(double, News)>();
        while (race.Now != Leg.Done && race.Age < 120)
        {
            var (gas, brake, steer) = pilot(race);
            if (race.Step(Dt, gas, brake, steer) is not News.None and var n) log.Add((race.Age, n));
        }
        return (race, log);
    }

    private static double Follow(Race r) => Math.Clamp((r.Line(r.Way + 2) - r.X) * 4 + r.Bend(r.Way) * 2, -1, 1);

    [Fact]
    public void Nur_Gas_und_Bremse_reichen()
    {
        var (race, log) = Drive(r => r.Now == Leg.Stop ? (0, 1, 0) : (1, 0, 0));
        Assert.Equal(Leg.Done, race.Now);
        Assert.InRange(race.Took!.Value, 8, 16);
        Assert.Contains(log, l => l.News.HasFlag(News.Through));
        Assert.Contains(log, l => l.News.HasFlag(News.Stopped));
        Assert.DoesNotContain(log, l => l.News.HasFlag(News.Edge)); // hält von selbst die Spur
        Assert.InRange(race.Age, 14, 32);
    }

    [Fact]
    public void Wer_Funke_folgt_ist_schneller()
    {
        var lazy = Drive(r => r.Now == Leg.Stop ? (0, 1, 0) : (1, 0, 0)).Race;
        var (good, log) = Drive(r => r.Now == Leg.Stop ? (0, 1, 0) : (r.Age > 3.1 ? 1 : 0, 0, Follow(r)));
        Assert.Contains(log, l => l.News.HasFlag(News.Perfect));
        Assert.True(good.Rings >= 4, $"{good.Rings} Ringe");
        Assert.True(good.Took < lazy.Took - 2, $"{good.Took:0.0} gegen {lazy.Took:0.0}, {good.Rings} und {lazy.Rings} Ringe");
        Assert.InRange(good.Took!.Value, 6, 10.5);
    }

    [Fact]
    public void Voll_dagegen_lenken_bringt_an_den_Rand_aber_nicht_hinaus()
    {
        var (race, log) = Drive(r => r.Now == Leg.Stop ? (0, 1, 0) : (1, 0, r.Age % 8 < 4 ? 1 : -1));
        Assert.Contains(log, l => l.News.HasFlag(News.Edge));
        Assert.Equal(Leg.Done, race.Now); // auch so kommt man an
        Assert.InRange(race.X, -1.5, 1.5);
    }

    /// <summary>Ausgeleierte Sticks melden oft dauerhaft ein paar Prozent.</summary>
    [Theory, InlineData(0.15), InlineData(-0.3), InlineData(1)]
    public void Schiefer_Stick_bringt_niemanden_um_das_Ziel(double drift)
    {
        var (race, log) = Drive(r => r.Now == Leg.Stop ? (0, 1, drift) : (1, 0, drift));
        Assert.InRange(race.Took!.Value, 6, 24);
        Assert.True(log[^1].News.HasFlag(News.Stopped));
        if (Math.Abs(drift) < 0.5) Assert.DoesNotContain(log, l => l.News.HasFlag(News.Edge));
    }

    [Fact]
    public void Wer_nicht_bremst_landet_in_der_Wand()
    {
        var (race, log) = Drive(_ => (1, 0, 0));
        Assert.True(log[^1].News.HasFlag(News.Crash));
        // Danach rollt der Wagen aus, und die Automatik schaltet mit herunter
        for (var i = 0; i < 240; i++) race.Step(Dt, 1, 0, 0);
        Assert.Equal((0, 1), (race.Speed, race.Gear));
    }

    [Fact]
    public void Spaet_bremsen_reicht_noch()
    {
        // 1,2 Sekunden Schreck, dann das Pedal
        var since = 0.0;
        var (race, log) = Drive(r => r.Now != Leg.Stop ? (1, 0, 0) : (since += Dt) < 1.2 ? (0, 0, 0) : (0, 1, 0));
        Assert.True(log[^1].News.HasFlag(News.Stopped), $"{race.Left:0} m");
        Assert.InRange(race.Left, 1, 200);
    }

    [Fact]
    public void Ohne_Gas_bleibt_der_Wagen_stehen()
    {
        var race = new Race();
        for (var i = 0; i < 600; i++) race.Step(Dt, 0, 0, 0);
        Assert.Equal((Leg.Run, 0d, 0d), (race.Now, race.Speed, race.Way));
    }
}
