using System.Runtime.InteropServices;
using System.Security;
using System.Text;

namespace Gameview.Core.Host;

/// <summary>WLAN über die Schnittstelle, die auch Windows selbst benutzt. Passwörter merkt sich nur Windows.</summary>
public sealed unsafe partial class WindowsWifi : IWifi
{
    // Lage der Felder aus wlanapi.h
    internal const int NetSize = 628;

    /// <summary>Ein Eintrag aus der Netzliste.</summary>
    internal static WifiNet Read(ReadOnlySpan<byte> net)
    {
        int Number(ReadOnlySpan<byte> n, int at) => MemoryMarshal.Read<int>(n[at..]);
        var profile = new string(MemoryMarshal.Cast<byte, char>(net[..512])).Split('\0')[0];
        var name = Encoding.UTF8.GetString(net.Slice(516, Math.Clamp(Number(net, 512), 0, 32)));
        var (auth, cipher, flags) = (Number(net, 612), Number(net, 616), Number(net, 620));
        var kind = auth switch { 1 => "open", 4 => "WPAPSK", 7 => "WPA2PSK", 9 => "WPA3SAE", 10 => "OWE", _ => "" };
        var secure = Number(net, 608) != 0 && auth != 10;
        return new WifiNet(name, Number(net, 604), !secure ? WifiLock.Open : kind.Length > 0 && kind != "open" ? WifiLock.Key : WifiLock.Company, (flags & 1) != 0,
            (flags & 2) != 0 && profile.Length > 0 ? profile : null, $"{kind}/{(auth is 1 ? "none" : cipher == 2 ? "TKIP" : "AES")}");
    }

    internal static string Profile(WifiNet net, string? key)
    {
        var name = SecurityElement.Escape(net.Name);
        var kind = net.Kind.Split('/');
        var secret = net.Lock != WifiLock.Key ? "" : $"<sharedKey><keyType>{(key!.Length == 64 ? "networkKey" : "passPhrase")}</keyType><protected>false</protected><keyMaterial>{SecurityElement.Escape(key)}</keyMaterial></sharedKey>";
        return "<?xml version=\"1.0\"?><WLANProfile xmlns=\"http://www.microsoft.com/networking/WLAN/profile/v1\">"
            + $"<name>{name}</name><SSIDConfig><SSID><hex>{Convert.ToHexString(Encoding.UTF8.GetBytes(net.Name))}</hex><name>{name}</name></SSID></SSIDConfig>"
            + $"<connectionType>ESS</connectionType><connectionMode>auto</connectionMode><MSM><security><authEncryption><authentication>{kind[0]}</authentication><encryption>{kind[^1]}</encryption>"
            + $"<useOneX>false</useOneX></authEncryption>{secret}</security></MSM></WLANProfile>";
    }

    /// <summary>Öffnet den Dienst für einen Auftrag und nimmt das erste WLAN-Gerät.</summary>
    private static T With<T>(T missing, Func<nint, Guid, T> work)
    {
        if (!OperatingSystem.IsWindows()) return missing;
        nint handle = 0, list = 0;
        try
        {
            if (WlanOpenHandle(2, 0, out _, out handle) != 0 || WlanEnumInterfaces(handle, 0, out list) != 0 || Marshal.ReadInt32(list) == 0) return missing;
            return work(handle, Marshal.PtrToStructure<Guid>(list + 8));
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return missing; } // Windows Server ohne WLAN-Dienst
        finally
        {
            if (list != 0) WlanFreeMemory(list);
            if (handle != 0) _ = WlanCloseHandle(handle, 0);
        }
    }

    public WifiView Look(bool search) => With(new WifiView(AirState.Missing, []), (handle, card) =>
    {
        if (search) _ = WlanScan(handle, card, 0, 0, 0);
        var error = WlanGetAvailableNetworkList(handle, card, 0, 0, out var list);
        if (error != 0) return new(error switch { 5 => AirState.Locked, 0x80342002 => AirState.Off, _ => AirState.Ready }, []);
        try
        {
            var all = new List<WifiNet>();
            for (var i = 0; i < Marshal.ReadInt32(list); i++) all.Add(Read(new ReadOnlySpan<byte>((void*)(list + 8 + i * NetSize), NetSize)));
            return new WifiView(AirState.Ready, WifiNet.Tidy(all));
        }
        finally { WlanFreeMemory(list); }
    });

    public bool Join(WifiNet net, string? key) => With(false, (handle, card) =>
    {
        var profile = net.Profile;
        var fresh = profile is null || key is not null;
        if (fresh)
        {
            profile = net.Name;
            var text = Profile(net, key);
            var error = WlanSetProfile(handle, card, 0, text, null, true, 0, out _);
            if (error == 5) error = WlanSetProfile(handle, card, 2, text, null, true, 0, out _); // nur für dieses Konto
            if (error != 0) return false;
        }
        fixed (char* name = profile)
        {
            var wish = new Wish { Mode = 0, Profile = (nint)name, Kind = 1 };
            if (WlanConnect(handle, card, ref wish, 0) == 0)
                for (var i = 0; i < 50; i++)
                {
                    Thread.Sleep(500);
                    if (Current(handle, card) == profile) return true;
                }
        }
        if (fresh) _ = WlanDeleteProfile(handle, card, profile!, 0); // falsches Passwort nicht behalten
        return false;
    });

    /// <summary>Name des Profils, mit dem die Verbindung steht.</summary>
    private static string? Current(nint handle, Guid card)
    {
        if (WlanQueryInterface(handle, card, 7, 0, out _, out var data, 0) != 0) return null;
        try { return Marshal.ReadInt32(data) == 1 ? Marshal.PtrToStringUni(data + 8) : null; }
        finally { WlanFreeMemory(data); }
    }

    public bool Leave() => With(false, (handle, card) => WlanDisconnect(handle, card, 0) == 0);
    public bool Forget(WifiNet net) => net.Profile is { } profile && With(false, (handle, card) => WlanDeleteProfile(handle, card, profile, 0) == 0);

    public bool TurnOn() => With(false, (handle, card) =>
    {
        if (WlanQueryInterface(handle, card, 4, 0, out _, out var data, 0) != 0) return false;
        var count = Marshal.ReadInt32(data);
        WlanFreeMemory(data);
        var ok = false;
        var radio = stackalloc int[3];
        for (var i = 0; i < count; i++)
        {
            (radio[0], radio[1], radio[2]) = (i, 1, 0);
            ok |= WlanSetInterface(handle, card, 4, 12, (nint)radio, 0) == 0;
        }
        return ok;
    });

    [StructLayout(LayoutKind.Sequential)]
    private struct Wish { public int Mode; public nint Profile, Ssid, Stations; public int Kind, Flags; }

    [LibraryImport("wlanapi.dll")] private static partial uint WlanOpenHandle(uint version, nint reserved, out uint negotiated, out nint handle);
    [LibraryImport("wlanapi.dll")] private static partial uint WlanCloseHandle(nint handle, nint reserved);
    [LibraryImport("wlanapi.dll")] private static partial uint WlanEnumInterfaces(nint handle, nint reserved, out nint list);
    [LibraryImport("wlanapi.dll")] private static partial void WlanFreeMemory(nint memory);
    [LibraryImport("wlanapi.dll")] private static partial uint WlanScan(nint handle, in Guid card, nint ssid, nint data, nint reserved);
    [LibraryImport("wlanapi.dll")] private static partial uint WlanGetAvailableNetworkList(nint handle, in Guid card, uint flags, nint reserved, out nint list);
    [LibraryImport("wlanapi.dll")] private static partial uint WlanConnect(nint handle, in Guid card, ref Wish wish, nint reserved);
    [LibraryImport("wlanapi.dll")] private static partial uint WlanDisconnect(nint handle, in Guid card, nint reserved);
    [LibraryImport("wlanapi.dll")] private static partial uint WlanQueryInterface(nint handle, in Guid card, int what, nint reserved, out uint size, out nint data, nint type);
    [LibraryImport("wlanapi.dll")] private static partial uint WlanSetInterface(nint handle, in Guid card, int what, uint size, nint data, nint reserved);
    [LibraryImport("wlanapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint WlanSetProfile(nint handle, in Guid card, uint flags, string profile, string? security, [MarshalAs(UnmanagedType.Bool)] bool overwrite, nint reserved, out uint reason);
    [LibraryImport("wlanapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint WlanDeleteProfile(nint handle, in Guid card, string profile, nint reserved);
}
