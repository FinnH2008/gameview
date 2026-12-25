using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Gameview.Core.Compat;

namespace Gameview.Core.Host;

/// <summary>WLAN unter Linux über nmcli, das zum NetworkManager gehört.</summary>
public sealed class LinuxWifi : IWifi
{
    public static bool Available => WindowsRunner.Which("nmcli") is not null;

    private static (int Exit, string Text) Run(string? input, params string[] args)
    {
        if (WindowsRunner.Which("nmcli") is not { } path) return (-1, "");
        var info = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, Environment = { ["LC_ALL"] = "C.UTF-8" } };
        foreach (var a in args) info.ArgumentList.Add(a);
        try
        {
            using var p = Process.Start(info)!;
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            // Das Passwort kommt über die Eingabe: In der Befehlszeile könnte es jedes Programm lesen
            if (input is not null) p.StandardInput.WriteLine(input);
            p.StandardInput.Close();
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, text);
        }
        catch (Exception e) when (e is Win32Exception or IOException) { return (-1, ""); }
    }

    /// <summary>nmcli trennt mit Doppelpunkten und schreibt echte als „\:“.</summary>
    internal static string[] Cells(string line, int count)
    {
        var cells = new List<StringBuilder> { new() };
        for (var i = 0; i < line.Length; i++)
        {
            if (line[i] == '\\' && i + 1 < line.Length) cells[^1].Append(line[++i]);
            else if (line[i] == ':' && cells.Count < count) cells.Add(new());
            else cells[^1].Append(line[i]);
        }
        while (cells.Count < count) cells.Add(new());
        return [.. cells.Select(c => c.ToString())];
    }

    private static IEnumerable<string[]> Table(string text, int count) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => Cells(l.TrimEnd('\r'), count));

    internal static List<WifiNet> Read(string list, string connections)
    {
        var known = Table(connections, 2).Where(c => c[1].Contains("wireless")).Select(c => c[0]).ToHashSet();
        return WifiNet.Tidy(Table(list, 4).Select(c => new WifiNet(c[3], int.TryParse(c[1], out var s) ? s : 0,
            c[2] is "" or "--" or "OWE" ? WifiLock.Open : c[2].Contains("802.1X") ? WifiLock.Company : WifiLock.Key, c[0].Trim() == "*", known.Contains(c[3]) ? c[3] : null)));
    }

    public WifiView Look(bool search)
    {
        if (!Table(Run(null, "-t", "-f", "DEVICE,TYPE", "device").Text, 2).Any(d => d[1] == "wifi")) return new(AirState.Missing, []);
        if (Run(null, "-t", "-f", "WIFI", "radio").Text.Trim() == "disabled") return new(AirState.Off, []);
        if (search) Run(null, "device", "wifi", "rescan"); // lehnt zu häufiges Suchen ab, das ist in Ordnung
        return new(AirState.Ready, Read(Run(null, "-t", "-f", "IN-USE,SIGNAL,SECURITY,SSID", "device", "wifi", "list", "--rescan", "no").Text, Run(null, "-t", "-f", "NAME,TYPE", "connection", "show").Text));
    }

    public bool Join(WifiNet net, string? key)
    {
        if (net.Known && key is null) return Run(null, "-w", "30", "connection", "up", "id", net.Profile!).Exit == 0;
        if (net.Known) Forget(net);
        if (Run(key, key is null ? ["-w", "30", "device", "wifi", "connect", net.Name] : ["--ask", "-w", "30", "device", "wifi", "connect", net.Name]).Exit == 0) return true;
        Run(null, "connection", "delete", "id", net.Name); // falsches Passwort nicht behalten
        return false;
    }

    public bool Leave() => Table(Run(null, "-t", "-f", "DEVICE,TYPE", "device").Text, 2).FirstOrDefault(d => d[1] == "wifi") is { } card && Run(null, "device", "disconnect", card[0]).Exit == 0;
    public bool Forget(WifiNet net) => net.Profile is { } profile && Run(null, "connection", "delete", "id", profile).Exit == 0;
    public bool TurnOn() => Run(null, "radio", "wifi", "on").Exit == 0;
}

/// <summary>Bluetooth unter Linux: ein offenes bluetoothctl, das meldet, was es sieht.</summary>
public sealed partial class LinuxBluetooth : IBluetooth
{
    public static bool Available => WindowsRunner.Which("bluetoothctl") is not null;

    private sealed class Seen { public string Name = ""; public int Class, Look; public string Icon = ""; public bool Paired, Connected, Near; }
    private readonly Dictionary<string, Seen> _seen = [];
    private readonly Lock _lock = new();
    private Process? _tool;
    private bool _adapter, _powered, _ready;
    private string? _about;
    private (string Good, string Bad, TaskCompletionSource<bool> Done)? _waiting;
    private Func<BlueAsk, string, Task<bool>>? _ask;

    public event Action? Changed;
    public bool CanConnect => true;
    public AirState State => !_adapter ? AirState.Missing : _powered ? AirState.Ready : AirState.Off;

    public IReadOnlyList<BlueDevice> Devices
    {
        get
        {
            lock (_lock) return BlueDevice.Tidy(_seen.Where(s => s.Value.Paired || s.Value.Near).Select(s => new BlueDevice(s.Key, s.Value.Name, KindOf(s.Value), s.Value.Paired, s.Value.Connected)));
        }
    }

    private static BlueKind KindOf(Seen s) => s.Icon switch
    {
        "input-gaming" => BlueKind.Pad, "input-keyboard" => BlueKind.Keyboard, "input-mouse" => BlueKind.Mouse, _ when s.Icon.StartsWith("audio") => BlueKind.Audio,
        _ => BlueDevice.KindOf(s.Class >> 8 & 31, s.Class >> 2 & 63, s.Look, s.Name)
    };

    public async Task Start()
    {
        if (_tool is not null || WindowsRunner.Which("bluetoothctl") is not { } path) return;
        var info = new ProcessStartInfo(path) { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, Environment = { ["LC_ALL"] = "C.UTF-8" } };
        try { _tool = Process.Start(info)!; }
        catch (Win32Exception) { return; }
        _tool.ErrorDataReceived += (_, _) => { };
        _tool.BeginErrorReadLine();
        _ = Task.Run(() => Listen(_tool.StandardOutput));
        await Task.Delay(400); // vorher kennt bluetoothctl den Adapter noch nicht
        Say("agent KeyboardDisplay", "default-agent", "show", "devices", "scan on");
        await Task.Delay(600);
        _ready = true;
        Changed?.Invoke();
    }

    private void Say(params string[] commands)
    {
        try { foreach (var c in commands) _tool?.StandardInput.WriteLine(c); _tool?.StandardInput.Flush(); }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException) { }
    }

    private void Listen(StreamReader from)
    {
        var line = new StringBuilder();
        var buffer = new char[512];
        try
        {
            for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
            {
                foreach (var c in buffer.AsSpan(0, n))
                {
                    if (c != '\n') { line.Append(c); continue; }
                    Hear(line.ToString());
                    line.Clear();
                }
                // Fragen enden ohne neue Zeile
                if (line.Length > 0 && Question().IsMatch(Clean(line.ToString()))) { Hear(line.ToString()); line.Clear(); }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { }
        _waiting?.Done.TrySetResult(false);
    }

    [GeneratedRegex(@"\x1b\[[0-9;?]*[A-Za-z]|[\x01\x02]")] private static partial Regex Colors();
    [GeneratedRegex(@"^(\[[^\]]*\][#>] ?)+")] private static partial Regex Prompt();
    [GeneratedRegex(@"^\[agent\] .*(\(yes/no\)|Enter PIN code|Enter passkey[^:]*):\s*$")] private static partial Regex Question();
    [GeneratedRegex(@"^(?:\[(NEW|CHG|DEL)\] )?Device ((?:[0-9A-F]{2}:){5}[0-9A-F]{2}) ?(.*)$")] private static partial Regex DeviceLine();
    [GeneratedRegex(@"\d{4,6}")] private static partial Regex Code();

    private static string Clean(string line)
    {
        line = Colors().Replace(line, "").TrimEnd('\r');
        return Prompt().Replace(line[(line.LastIndexOf('\r') + 1)..], "");
    }

    /// <summary>Eine Zeile von bluetoothctl verstehen.</summary>
    internal void Hear(string raw)
    {
        var line = Clean(raw);
        if (line.StartsWith("[agent] ")) { Agent(line[8..]); return; }
        if (_waiting is { } w)
        {
            if (w.Good.Split('|').Any(line.StartsWith)) w.Done.TrySetResult(true);
            else if (line.StartsWith(w.Bad) || line.StartsWith("Device ") && line.EndsWith("not available")) w.Done.TrySetResult(false);
        }
        if (line.StartsWith("Controller ") || line.StartsWith("[NEW] Controller ")) { _adapter = true; _about = null; return; }
        if (line.StartsWith("[CHG] Controller ")) { _adapter = true; if (line.Contains("Powered: ")) { _powered = line.EndsWith("yes"); Tell(); } return; }
        if (DeviceLine().Match(line) is { Success: true } m)
        {
            var (what, id, text) = (m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value);
            if (text.EndsWith("not available")) return;
            var ask = false;
            lock (_lock)
            {
                if (what == "DEL") { _seen.Remove(id); }
                else
                {
                    if (!_seen.TryGetValue(id, out var s)) { _seen[id] = s = new Seen(); ask = true; }
                    if (what == "CHG") { s.Near = true; Learn(s, text); }
                    else if (text is "(public)" or "(random)") _about = id;
                    else { s.Name = Human(id, text); s.Near |= what == "NEW"; }
                }
            }
            if (ask) Say("info " + id);
            Tell();
            return;
        }
        if (line.StartsWith('\t')) About(line.Trim());
    }

    private void About(string fact)
    {
        lock (_lock)
        {
            if (_about is { } id) { if (_seen.TryGetValue(id, out var s)) Learn(s, fact); }
            else if (fact.StartsWith("Powered: ")) _powered = fact.EndsWith("yes");
        }
        Tell();
    }

    private void Tell() { if (_ready) Changed?.Invoke(); }

    /// <summary>Ohne Namen meldet bluetoothctl nur die Adresse.</summary>
    private static string Human(string id, string name) => name.Replace('-', ':') == id ? "" : name;

    private static void Learn(Seen s, string fact)
    {
        if (fact.Split(": ", 2) is not [var key, var value]) return;
        int Number() => int.TryParse(value.Split(' ')[0].Replace("0x", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var n) ? n : 0;
        switch (key)
        {
            case "Alias" or "Name": if (!Regex.IsMatch(value, "^([0-9A-F]{2}-){5}")) s.Name = value; break;
            case "Icon": s.Icon = value; break;
            case "Class": s.Class = Number(); break;
            case "Appearance": s.Look = Number(); break;
            case "Paired": s.Paired = value == "yes"; break;
            case "Connected": s.Connected = value == "yes"; break;
            case "RSSI": s.Near = !value.StartsWith("is nil"); break;
        }
    }

    private async void Agent(string text)
    {
        var code = Code().Match(text) is { Success: true } m && !text.Contains("0-999999") ? m.Value : null;
        var ask = _ask;
        if (text.StartsWith("Confirm passkey")) Say(ask is not null && await ask(BlueAsk.Same, code ?? "") ? "yes" : "no");
        else if (text.Contains("(yes/no)")) Say(ask is not null ? "yes" : "no"); // nur, solange hier jemand koppelt
        else if (text.StartsWith("Enter PIN")) Say("0000");
        else if (text.StartsWith("Enter passkey")) Say("0");
        else if (code is not null && ask is not null) _ = ask(BlueAsk.Type, code);
    }

    private async Task<bool> Do(string command, string good, string bad, int seconds)
    {
        if (_tool is null || _waiting is not null) return false;
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _waiting = (good, bad, done);
        try
        {
            Say(command);
            return await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(seconds))) == done.Task && await done.Task;
        }
        finally { _waiting = null; }
    }

    public Task<bool> TurnOn() => Do("power on", "Changing power on succeeded", "Failed to set power", 6);

    public async Task<bool> Pair(BlueDevice device, Func<BlueAsk, string, Task<bool>> ask)
    {
        _ask = ask;
        try
        {
            if (!await Do("pair " + device.Id, "Pairing successful", "Failed to pair", 60)) return false;
            Say("trust " + device.Id); // damit sich der Controller künftig von selbst verbindet
            await Do("connect " + device.Id, "Connection successful", "Failed to connect", 20);
            return true;
        }
        finally { _ask = null; }
    }

    public Task<bool> Unpair(BlueDevice device) => Do("remove " + device.Id, "Device has been removed", "Failed to remove", 10);
    public Task<bool> Connect(BlueDevice device, bool on) => on ? Do("connect " + device.Id, "Connection successful", "Failed to connect", 20) : Do("disconnect " + device.Id, "Successful disconnected|Disconnection successful", "Failed to disconnect", 10);

    public void Dispose()
    {
        if (_tool is not { } tool) return;
        _tool = null;
        try { tool.StandardInput.WriteLine("scan off"); tool.StandardInput.WriteLine("quit"); tool.StandardInput.Close(); if (!tool.WaitForExit(500)) tool.Kill(); }
        catch (Exception e) when (e is IOException or InvalidOperationException) { }
        tool.Dispose();
    }
}
