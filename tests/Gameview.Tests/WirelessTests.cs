using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using Gameview.Core.Host;

namespace Gameview.Tests;

/// <summary>WLAN und Bluetooth, soweit das ohne Funkgerät geht.</summary>
public class WirelessTests
{
    private static byte[] Entry(string profile, string name, int signal, bool secure, int auth, int cipher, int flags)
    {
        var net = new byte[WindowsWifi.NetSize];
        MemoryMarshal.AsBytes(profile.AsSpan()).CopyTo(net);
        void Set(int at, int value) => BitConverter.GetBytes(value).CopyTo(net, at);
        var bytes = Encoding.UTF8.GetBytes(name);
        Set(512, bytes.Length);
        bytes.CopyTo(net, 516);
        (int, int)[] rest = [(604, signal), (608, secure ? 1 : 0), (612, auth), (616, cipher), (620, flags)];
        foreach (var (at, value) in rest) Set(at, value);
        return net;
    }

    [Fact]
    public void Windows_Netzliste_wird_gelesen()
    {
        Assert.Equal(new WifiNet("Zuhause Süd", 81, WifiLock.Key, true, "Zuhause Süd 2", "WPA2PSK/AES"), WindowsWifi.Read(Entry("Zuhause Süd 2", "Zuhause Süd", 81, true, 7, 4, 3)));
        Assert.Equal(new WifiNet("Café", 30, WifiLock.Open, false, null, "open/none"), WindowsWifi.Read(Entry("", "Café", 30, false, 1, 0, 0)));
        Assert.Equal((WifiLock.Company, WifiLock.Key, "WPA3SAE/AES"), (WindowsWifi.Read(Entry("", "Uni", 30, true, 6, 4, 0)).Lock, WindowsWifi.Read(Entry("", "Neu", 30, true, 9, 8, 0)).Lock, WindowsWifi.Read(Entry("", "Neu", 30, true, 9, 8, 0)).Kind));
        Assert.Equal((WifiLock.Open, "OWE/AES"), (WindowsWifi.Read(Entry("", "Frei", 30, true, 10, 4, 0)).Lock, WindowsWifi.Read(Entry("", "Frei", 30, true, 10, 4, 0)).Kind));
    }

    [Fact]
    public void Profil_vertraegt_Sonderzeichen()
    {
        var ns = (XNamespace)"http://www.microsoft.com/networking/WLAN/profile/v1";
        var doc = XDocument.Parse(WindowsWifi.Profile(new("A&B <Süd>", 50, WifiLock.Key, false, null, "WPA2PSK/AES"), "geh\"eim&<>1"));
        string Of(string name) => doc.Descendants(ns + name).First().Value;
        Assert.Equal(("A&B <Süd>", "geh\"eim&<>1", "WPA2PSK", "AES", "passPhrase"), (Of("name"), Of("keyMaterial"), Of("authentication"), Of("encryption"), Of("keyType")));
        Assert.Equal("A&B <Süd>", Encoding.UTF8.GetString(Convert.FromHexString(Of("hex"))));
        Assert.Empty(XDocument.Parse(WindowsWifi.Profile(new("Offen", 50, WifiLock.Open, false, null, "open/none"), null)).Descendants(ns + "sharedKey"));
    }

    [Fact]
    public void Jedes_Netz_steht_einmal_in_der_Liste()
    {
        var list = LinuxWifi.Read(" :40:WPA2:Zuhause\\: 5 GHz\n*:82:WPA1 WPA2:Zuhause\\: 5 GHz\n :90::Café\n :20:WPA2 802.1X:Uni\n :55:WPA3:\n :70:WPA2:Alt\n", "Zuhause\\: 5 GHz:802-11-wireless\nAlt:802-11-wireless\nKabel:802-3-ethernet\n");
        Assert.Equal(["Zuhause: 5 GHz", "Alt", "Café", "Uni"], list.Select(n => n.Name)); // verbunden, bekannt, dann nach Empfang
        Assert.True(list[0] is { Connected: true, Known: true, Signal: 82, Bars: 4 });
        Assert.Equal((WifiLock.Open, WifiLock.Company), (list[2].Lock, list[3].Lock));
    }

    [Theory]
    [InlineData("1234567", false), InlineData("12345678", true), InlineData("", false)]
    public void Passwort_muss_lang_genug_sein(string key, bool ok) => Assert.Equal(ok, WifiNet.IsKey(key));

    [Theory]
    [InlineData(5, 2, 0, "Irgendwas", BlueKind.Pad), InlineData(0, 0, 0x3C4, "Irgendwas", BlueKind.Pad), InlineData(0, 0, 0, "Xbox Wireless Controller", BlueKind.Pad)]
    [InlineData(4, 6, 0, "WH-1000", BlueKind.Audio), InlineData(5, 0x10, 0, "K380", BlueKind.Keyboard), InlineData(5, 0x20, 0, "M720", BlueKind.Mouse), InlineData(2, 3, 0, "Handy", BlueKind.Phone), InlineData(0, 0, 0, "Waage", BlueKind.Other)]
    public void Geraete_werden_erkannt(int major, int minor, int look, string name, BlueKind kind) => Assert.Equal(kind, BlueDevice.KindOf(major, minor, look, name));

    [Fact]
    public void Doppelte_und_namenlose_Geraete_fallen_weg()
    {
        BlueDevice[] all = [new("1", "Buds", BlueKind.Audio, false, false), new("2", "Buds", BlueKind.Audio, true, true), new("3", "", BlueKind.Other, false, false), new("4", "Waage", BlueKind.Other, false, false), new("5", "Pad", BlueKind.Pad, false, false)];
        Assert.Equal(["2", "5", "4"], BlueDevice.Tidy(all).Select(d => d.Id));
    }

    [Fact]
    public void Bluetoothctl_wird_verstanden()
    {
        using var blue = new LinuxBluetooth();
        Assert.Equal(AirState.Missing, blue.State);
        const string mac = "11:22:33:44:55:66";
        foreach (var line in new[]
        {
            "\x1b[0;94m[bluetooth]\x1b[0m# Controller 00:01:02:03:04:05 (public)", "\tPowered: yes", $"Device {mac} Wireless Controller", $"Device {mac} (public)", "\tClass: 0x00002508 (9480)", "\tPaired: yes", "\tConnected: no",
            "[bluetooth]# [\x1b[0;92mNEW\x1b[0m] Device AA:BB:CC:DD:EE:FF AA-BB-CC-DD-EE-FF", "[NEW] Device AA:BB:CC:DD:EE:01 Kopfhörer Blau", "[CHG] Device AA:BB:CC:DD:EE:01 Icon: audio-headset",
            $"\x1b[0;94m[bluetooth]\x1b[0m# \x1b[C\x1b[CWireless Controller\r[\x1b[0;93mCHG\x1b[0m] Device {mac} Connected: yes"
        }) blue.Hear(line);
        Assert.Equal(AirState.Ready, blue.State);
        Assert.Equal([new BlueDevice(mac, "Wireless Controller", BlueKind.Pad, true, true), new("AA:BB:CC:DD:EE:01", "Kopfhörer Blau", BlueKind.Audio, false, false)], blue.Devices);
        blue.Hear("[CHG] Controller 00:01:02:03:04:05 Powered: no");
        blue.Hear("[DEL] Device AA:BB:CC:DD:EE:01 Kopfhörer Blau");
        Assert.Equal((AirState.Off, 1), (blue.State, blue.Devices.Count));
    }

    /// <summary>Läuft nur, wenn NetworkManager und BlueZ nachgestellt sind (GAMEVIEW_FUNK=1), sonst träfe es echte Geräte.</summary>
    [Fact]
    public async Task Echte_Werkzeuge_gegen_nachgestellte_Geraete()
    {
        if (Environment.GetEnvironmentVariable("GAMEVIEW_FUNK") != "1") return;
        var wifi = new LinuxWifi();
        var view = wifi.Look(true);
        Assert.Equal(AirState.Ready, view.State);
        var net = view.Nets.Single(n => n.Name == "Zuhause: 5 GHz");
        Assert.Equal((WifiLock.Key, WifiLock.Open), (net.Lock, view.Nets.Single(n => n.Name == "Café").Lock));
        Assert.True(wifi.Join(net, "geheim123"));
        Assert.True((net = wifi.Look(false).Nets.Single(n => n.Name == net.Name)).Known);
        Assert.True(wifi.Forget(net));
        Assert.False(wifi.Look(false).Nets.Single(n => n.Name == net.Name).Known);

        using var blue = new LinuxBluetooth();
        await blue.Start();
        await Task.Delay(500);
        Assert.Equal(AirState.Ready, blue.State);
        var pad = blue.Devices.Single(d => d.Name == "Wireless Controller"); // beim Koppeln meldet sich das Gerät
        Assert.Equal((BlueKind.Pad, false), (pad.Kind, pad.Paired));
        Assert.True(await blue.Pair(pad, (_, _) => Task.FromResult(true)));
        await Task.Delay(300);
        Assert.True(blue.Devices.Single(d => d.Id == pad.Id) is { Paired: true, Connected: true });
        Assert.True(await blue.Connect(pad, false));
        Assert.True(await blue.Unpair(pad));
        Assert.DoesNotContain(blue.Devices, d => d.Id == pad.Id);
    }
}
