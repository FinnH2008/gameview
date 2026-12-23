using Gameview.Core.Compat;

namespace Gameview.Tests;

public class TuningTests
{
    private static IEnumerable<string> Log(int rows, Func<int, double> fps) => new[]
    {
        "os,cpu,gpu,ram,kernel,driver,cpuscheduler",
        "Ubuntu 24.04.5 LTS,Intel Xeon Processor @ 2.30GHz,,16473148,6.18.44-fc-v5705,,",
        "fps,frametime,cpu_load,gpu_load,cpu_temp,gpu_temp,gpu_core_clock,gpu_mem_clock,gpu_vram_used,gpu_power,ram_used,elapsed"
    }.Concat(Enumerable.Range(1, rows).Select(i => FormattableString.Invariant($"{fps(i)},1.2,60,0,0,0,0,0,0,0,0.2,{i * 500_000_000L}")));

    [Fact]
    public void Messdatei_von_MangoHud_wird_gelesen()
    {
        var m = Tuning.ReadLog(Log(200, i => i <= 10 ? 20 : 60.5))!;
        Assert.Equal((200 * 60.5 - 10 * 40.5) / 200, m.Fps, 3);
        Assert.Equal(20, m.Low, 3);
        Assert.Equal(100, m.Seconds, 3);
        Assert.Null(Tuning.ReadLog(Log(50, _ => 60)));
    }

    [Fact]
    public void Jede_Einstellung_schreibt_in_ihren_Ordner_und_wird_getrennt_gesammelt()
    {
        var logs = Directory.CreateTempSubdirectory().FullName;
        var t = new GameTuning { Upscaling = true, FrameLimit = 60 };
        var env = Tuning.Environment(TuneKind.Proton, t, logs);
        Assert.Equal("1", env["WINE_FULLSCREEN_FSR"]);
        Assert.Equal("60", env["VKD3D_FRAME_RATE"]);
        Assert.Contains("no_display", env["MANGOHUD_CONFIG"]);
        var folder = Path.Combine(logs, "fsr-limit60");
        Assert.Contains($"output_folder={folder},", env["MANGOHUD_CONFIG"]);

        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder, "a.csv"), Log(200, _ => 60));
        File.WriteAllLines(Path.Combine(folder, "b.csv"), Log(600, _ => 40));
        Assert.Equal(2, Tuning.Collect(logs, t));
        var m = Assert.Single(t.Measured);
        Assert.Equal(("fsr-limit60", 45d, 400d), (m.Key, Math.Round(m.Fps, 3), Math.Round(m.Seconds, 3)));
        Assert.Equal("FSR + 60er-Limit", Tuning.Label(TuneKind.Proton, m.Key));
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public void Steam_bekommt_Startoptionen_und_der_Mac_eigene_Rezepte()
    {
        var line = Tuning.LaunchOptions(Tuning.Environment(TuneKind.LinuxSteam, new GameTuning { FrameLimit = 30 }, null));
        Assert.EndsWith(" %command%", line);
        Assert.Contains("VKD3D_FRAME_RATE=\"30\"", line);

        var mac = Tuning.Environment(TuneKind.MacWine, new GameTuning { Recipe = 1, Overlay = true, FrameLimit = 60 }, null);
        Assert.Equal(("0", "1", 3), (mac["WINEMSYNC"], mac["MTL_HUD_ENABLED"], mac.Count));
        Assert.Empty(Tuning.Environment(TuneKind.None, new GameTuning { Overlay = true }, null));
    }
}
