using Gameview.Core.Host;

namespace Gameview;

/// <summary>Beispielnetze für die Demo und die Tests. Das Passwort ist überall „gameview“.</summary>
internal sealed class DemoWifi : IWifi
{
    private readonly List<WifiNet> _nets =
    [
        new(T("Wohnzimmer"), 88, WifiLock.Key, true, T("Wohnzimmer")), new(T("Wohnzimmer 5 GHz"), 74, WifiLock.Key, false, T("Wohnzimmer 5 GHz")), new(T("Nachbarn oben"), 52, WifiLock.Key, false),
        new(T("Café am Eck"), 34, WifiLock.Open, false), new("FRITZ!Box 7590", 28, WifiLock.Key, false), new(T("Uni-Netz"), 18, WifiLock.Company, false)
    ];
    internal AirState State { get; set; } = AirState.Ready;

    public WifiView Look(bool search) { lock (_nets) return new(State, State == AirState.Ready ? WifiNet.Tidy(_nets) : []); }

    private bool Set(Func<WifiNet, WifiNet> change) { lock (_nets) for (var i = 0; i < _nets.Count; i++) _nets[i] = change(_nets[i]); return true; }

    public bool Join(WifiNet net, string? key)
    {
        Thread.Sleep(300);
        return (net.Lock == WifiLock.Open || net.Known && key is null || key == "gameview") && Set(n => n.Name == net.Name ? n with { Connected = true, Profile = n.Name } : n with { Connected = false });
    }

    public bool Leave() => Set(n => n with { Connected = false });
    public bool Forget(WifiNet net) => Set(n => n.Name == net.Name ? n with { Connected = false, Profile = null } : n);
    public bool TurnOn() { State = AirState.Ready; return true; }
}

internal sealed class DemoBluetooth : IBluetooth
{
    private List<BlueDevice> _all = [new("1", "Wireless Controller", BlueKind.Pad, true, true), new("2", T("Kopfhörer Blau"), BlueKind.Audio, true, false)];
    public AirState State { get; internal set; } = AirState.Ready;
    public IReadOnlyList<BlueDevice> Devices => State == AirState.Ready ? BlueDevice.Tidy(_all) : [];
    public event Action? Changed;
    public bool CanConnect => true;

    public async Task Start()
    {
        foreach (var d in new BlueDevice[] { new("3", "Xbox Wireless Controller", BlueKind.Pad, false, false), new("4", "Pro Controller", BlueKind.Pad, false, false), new("5", T("Tastatur K380"), BlueKind.Keyboard, false, false), new("6", T("Küchenradio"), BlueKind.Audio, false, false) })
        {
            await Task.Delay(120);
            if (_all.All(x => x.Id != d.Id)) _all = [.. _all, d];
            Changed?.Invoke();
        }
    }

    public Task<bool> TurnOn() { State = AirState.Ready; Changed?.Invoke(); return Task.FromResult(true); }

    private bool Set(string id, Func<BlueDevice, BlueDevice> change) { _all = [.. _all.Select(d => d.Id == id ? change(d) : d)]; Changed?.Invoke(); return true; }

    public async Task<bool> Pair(BlueDevice device, Func<BlueAsk, string, Task<bool>> ask)
    {
        await Task.Delay(300);
        if (device.Kind == BlueKind.Keyboard && !await ask(BlueAsk.Same, "482913")) return false;
        return Set(device.Id, d => d with { Paired = true, Connected = true });
    }

    public Task<bool> Unpair(BlueDevice device) => Task.FromResult(Set(device.Id, d => d with { Paired = false, Connected = false }));
    public Task<bool> Connect(BlueDevice device, bool on) => Task.FromResult(Set(device.Id, d => d with { Connected = on }));
    public void Dispose() { }
}
