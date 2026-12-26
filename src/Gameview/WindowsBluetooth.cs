using System.Collections.Concurrent;
using System.Runtime.Versioning;
using Gameview.Core.Host;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace Gameview;

/// <summary>Bluetooth unter Windows, für klassische Geräte und für die sparsamen wie neuere Xbox-Controller.</summary>
[SupportedOSPlatform("windows10.0.19041.0")]
public sealed class WindowsBluetooth : IBluetooth
{
    private const string Link = "System.Devices.Aep.IsConnected", Near = "System.Devices.Aep.IsPresent", Major = "System.Devices.Aep.Bluetooth.Cod.Major",
        Minor = "System.Devices.Aep.Bluetooth.Cod.Minor", Look = "System.Devices.Aep.Bluetooth.Le.Appearance";
    private readonly ConcurrentDictionary<string, DeviceInformation> _found = new();
    private DeviceWatcher? _watcher;
    private Radio? _radio;

    /// <summary>Warum Windows nicht antwortet, für den Selbsttest.</summary>
    internal string? Trouble { get; private set; }

    public event Action? Changed;
    public bool CanConnect => false;
    public AirState State => _radio?.State switch { null => AirState.Missing, RadioState.On => AirState.Ready, _ => AirState.Off };

    private static int Number(DeviceInformation d, string key) => d.Properties.TryGetValue(key, out var v) && v is not null ? Convert.ToInt32(v) : 0;
    private static bool Yes(DeviceInformation d, string key) => d.Properties.TryGetValue(key, out var v) && v is true;

    public IReadOnlyList<BlueDevice> Devices => BlueDevice.Tidy(_found.Values.Where(d => d.Pairing.IsPaired || Yes(d, Near))
        .Select(d => new BlueDevice(d.Id, d.Name, BlueDevice.KindOf(Number(d, Major), Number(d, Minor), Number(d, Look), d.Name), d.Pairing.IsPaired, Yes(d, Link))));

    public async Task Start()
    {
        if (_watcher is not null) return;
        try
        {
            _radio = (await Radio.GetRadiosAsync()).FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
            if (_radio is null) return;
            _radio.StateChanged += (_, _) => Changed?.Invoke();
            // Beide Funkarten: klassisch und Low Energy
            var watcher = _watcher = DeviceInformation.CreateWatcher(
                "System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\"",
                [Link, Near, Major, Minor, Look], DeviceInformationKind.AssociationEndpoint);
            watcher.Added += (_, d) => { _found[d.Id] = d; Changed?.Invoke(); };
            watcher.Updated += (_, u) => { if (_found.TryGetValue(u.Id, out var d)) { d.Update(u); Changed?.Invoke(); } };
            watcher.Removed += (_, u) => { if (_found.TryRemove(u.Id, out DeviceInformation? gone)) Changed?.Invoke(); };
            // Windows hört nach einer Weile auf zu suchen
            watcher.EnumerationCompleted += (w, _) => w.Stop();
            watcher.Stopped += (w, _) => { if (_watcher == w) w.Start(); };
            watcher.Start();
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or TypeInitializationException or UnauthorizedAccessException or DllNotFoundException or InvalidCastException) { (_radio, Trouble) = (null, e.Message); }
        Changed?.Invoke();
    }

    public async Task<bool> TurnOn()
    {
        if (_radio is null) return false;
        await Radio.RequestAccessAsync();
        return await _radio.SetStateAsync(RadioState.On) == RadioAccessStatus.Allowed;
    }

    public async Task<bool> Pair(BlueDevice device, Func<BlueAsk, string, Task<bool>> ask)
    {
        if (!_found.TryGetValue(device.Id, out var d)) return false;
        async void Answer(DeviceInformationCustomPairing _, DevicePairingRequestedEventArgs a)
        {
            var wait = a.GetDeferral();
            switch (a.PairingKind)
            {
                case DevicePairingKinds.ConfirmOnly: a.Accept(); break;
                case DevicePairingKinds.ProvidePin: a.Accept("0000"); break; // alte Geräte ohne eigene Zahl
                case DevicePairingKinds.DisplayPin: a.Accept(); _shown = ask(BlueAsk.Type, a.Pin); break;
                case DevicePairingKinds.ConfirmPinMatch: if (await ask(BlueAsk.Same, a.Pin)) a.Accept(); break;
            }
            wait.Complete();
        }
        var custom = d.Pairing.Custom;
        custom.PairingRequested += Answer;
        try
        {
            var result = await custom.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.ProvidePin | DevicePairingKinds.DisplayPin | DevicePairingKinds.ConfirmPinMatch);
            return result.Status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired;
        }
        catch (System.Runtime.InteropServices.COMException) { return false; }
        finally { custom.PairingRequested -= Answer; }
    }

    private Task? _shown;

    public async Task<bool> Unpair(BlueDevice device) => _found.TryGetValue(device.Id, out var d)
        && (await d.Pairing.UnpairAsync()).Status is DeviceUnpairingResultStatus.Unpaired or DeviceUnpairingResultStatus.AlreadyUnpaired;

    public Task<bool> Connect(BlueDevice device, bool on) => Task.FromResult(false);

    public void Dispose()
    {
        var watcher = _watcher;
        _watcher = null;
        if (watcher?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop();
    }
}
