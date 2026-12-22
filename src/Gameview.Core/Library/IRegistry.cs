using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Gameview.Core.Library;

/// <summary>Lesezugriff auf die Registry. Pfade beginnen mit HKLM\ oder HKCU\.</summary>
public interface IRegistry
{
    string? Read(string key, string name);
    IReadOnlyList<string> SubKeys(string key);
}

public sealed class EmptyRegistry : IRegistry
{
    public string? Read(string key, string name) => null;
    public IReadOnlyList<string> SubKeys(string key) => [];
}

[SupportedOSPlatform("windows")]
public sealed class WindowsRegistry : IRegistry
{
    private static RegistryKey? Open(string key)
    {
        var root = key.StartsWith(@"HKCU\") ? Registry.CurrentUser : Registry.LocalMachine;
        try { return root.OpenSubKey(key[5..]); }
        catch (System.Security.SecurityException) { return null; }
    }

    public string? Read(string key, string name)
    {
        using var k = Open(key);
        return k?.GetValue(name)?.ToString();
    }

    public IReadOnlyList<string> SubKeys(string key)
    {
        using var k = Open(key);
        return k?.GetSubKeyNames() ?? [];
    }
}
