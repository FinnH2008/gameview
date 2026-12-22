using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace Gameview.Capture;

public sealed record AudioOutput(string Id, string Name, bool Active);

/// <summary>Lautsprecher, Kopfhörer und Fernseher, zwischen denen man umschalten kann.</summary>
public static class AudioOutputs
{
    public static IReadOnlyList<AudioOutput> List()
    {
        if (!OperatingSystem.IsWindows()) return [];
        try
        {
            using var all = new MMDeviceEnumerator();
            var now = all.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia) ? all.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID : null;
            return all.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active).Select(d => new AudioOutput(d.ID, d.FriendlyName, d.ID == now)).ToList();
        }
        catch (COMException) { return []; }
    }

    /// <summary>Wie „Als Standardgerät festlegen“ in Windows. Laufende Programme ziehen von selbst um.</summary>
    public static bool Use(string id)
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            foreach (var role in new[] { Role.Console, Role.Multimedia, Role.Communications }) Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(id, (int)role));
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or FileNotFoundException) { return false; }
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient;

    // Nur der vorletzte Eintrag wird gebraucht, die anderen halten seinen Platz
    [ComImport, Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void A(); void B(); void C(); void D(); void E(); void F(); void G(); void H(); void I(); void J();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
        void K();
    }
}
