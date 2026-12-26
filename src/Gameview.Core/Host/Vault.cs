using System.Runtime.InteropServices;

namespace Gameview.Core.Host;

/// <summary>Legt Anmeldungen so ab, dass nur dieses Benutzerkonto sie lesen kann.</summary>
public static partial class Vault
{
    public static void Save(string file, byte[] secret)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        if (OperatingSystem.IsWindows()) { File.WriteAllBytes(file, Turn(secret, true) ?? throw new IOException(T("Windows konnte die Anmeldung nicht verschlüsseln."))); return; }
        using var to = new FileStream(file, new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write, UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite });
        to.Write(secret);
    }

    public static byte[]? Load(string file)
    {
        try { return !File.Exists(file) ? null : OperatingSystem.IsWindows() ? Turn(File.ReadAllBytes(file), false) : File.ReadAllBytes(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static unsafe byte[]? Turn(byte[] data, bool hide)
    {
        fixed (byte* p = data)
        {
            var from = new Blob { Length = data.Length, Data = (nint)p };
            var ok = hide ? CryptProtectData(ref from, 0, 0, 0, 0, 1, out var to) : CryptUnprotectData(ref from, 0, 0, 0, 0, 1, out to);
            if (!ok) return null;
            try { return new ReadOnlySpan<byte>((void*)to.Data, to.Length).ToArray(); }
            finally { LocalFree(to.Data); }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Length; public nint Data; }

    [LibraryImport("crypt32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptProtectData(ref Blob from, nint name, nint entropy, nint reserved, nint prompt, int flags, out Blob to);
    [LibraryImport("crypt32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CryptUnprotectData(ref Blob from, nint name, nint entropy, nint reserved, nint prompt, int flags, out Blob to);
    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint memory);
}
