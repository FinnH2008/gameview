using System.Diagnostics;
using Gameview.Core;
using Gameview.Core.Host;
using Gameview.Core.Library;

namespace Gameview.Tests;

sealed class FakeRegistry : IRegistry
{
    public Dictionary<string, Dictionary<string, string>> Keys { get; } = [];
    public void Set(string key, string name, string value)
    {
        if (!Keys.TryGetValue(key, out var k)) Keys[key] = k = [];
        k[name] = value;
    }
    public string? Read(string key, string name) => Keys.GetValueOrDefault(key)?.GetValueOrDefault(name);
    public IReadOnlyList<string> SubKeys(string key) => Keys.Keys.Where(k => k.StartsWith(key + "\\"))
        .Select(k => k[(key.Length + 1)..].Split('\\')[0]).Distinct().ToList();
}

sealed class FakeSystem : ISystem
{
    public sealed class Proc { public required string Name; public string? Path; public DateTime Started = DateTime.UnixEpoch; public ProcessPriorityClass Priority = ProcessPriorityClass.Normal; public bool Closed, Throttled; }
    public Dictionary<int, Proc> List { get; } = [];
    public Guid Plan = Guid.Parse("381b4222-f694-41f0-9685-ff5bb260df2e");
    public bool HasHighPerformance = true;
    public Action<Game>? OnLaunch;

    public IReadOnlyList<ProcessInfo> Processes() { lock (List) return List.Select(p => new ProcessInfo(p.Key, p.Value.Name, p.Value.Started)).ToList(); }
    public IReadOnlyList<int> Pids() { lock (List) return List.Keys.ToList(); }
    public string? PathOf(int pid) { lock (List) return List.GetValueOrDefault(pid)?.Path; }
    public ProcessPriorityClass? GetPriority(int pid) => List.GetValueOrDefault(pid)?.Priority;
    public bool SetPriority(int pid, ProcessPriorityClass p) { if (!List.TryGetValue(pid, out var x)) return false; x.Priority = p; return true; }
    public Guid? GetPowerPlan() => Plan;
    public bool SetPowerPlan(Guid plan) { if (plan == Optimizer.HighPerformance && !HasHighPerformance) return false; Plan = plan; return true; }
    public Guid? Mode;
    public Guid? GetPowerMode() => Mode;
    public bool SetPowerMode(Guid mode) { Mode = mode; return true; }
    public bool Throttle(int pid, bool on) { if (!List.TryGetValue(pid, out var x)) return false; x.Throttled = on; return true; }
    public void StayAwake() { }
    public bool RequestClose(int pid) => List[pid].Closed = true;
    public void Kill(int pid) { lock (List) List.Remove(pid); }
    public void Launch(Game game) => OnLaunch?.Invoke(game);
}

sealed class TempDir : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("gvtest").FullName;
    public string File(string relative, string content = "x")
    {
        var p = Path.GetFullPath(Path.Combine(Root, relative)); // einheitliche Trennzeichen unter Windows
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, content);
        return p;
    }
    public string Dir(string relative) => Directory.CreateDirectory(Path.Combine(Root, relative)).FullName;
    public void Dispose() => Directory.Delete(Root, true);
}
