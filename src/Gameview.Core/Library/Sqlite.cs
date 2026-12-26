using System.Runtime.InteropServices;
using System.Text;

namespace Gameview.Core.Library;

/// <summary>Liest kleine SQLite-Datenbanken mit der Bibliothek, die Windows, macOS und Linux schon mitbringen.</summary>
internal static unsafe class Sqlite
{
    private static readonly nint Library = Load();
    public static bool Available => Library != 0;

    private static nint Load()
    {
        foreach (var name in OperatingSystem.IsWindows() ? ["winsqlite3.dll"] : OperatingSystem.IsMacOS() ? new[] { "/usr/lib/libsqlite3.dylib" } : ["libsqlite3.so.0", "libsqlite3.so"])
            if (NativeLibrary.TryLoad(name, out var found)) return found;
        return 0;
    }

    private static void* Function(string name) => (void*)NativeLibrary.GetExport(Library, name);
    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + '\0');

    /// <summary>Jede Zeile als Name → Text. Wirft nie: eine kaputte oder gesperrte Datei liefert keine Zeilen.</summary>
    public static List<Dictionary<string, string?>> Read(string file, string query) => File.Exists(file) ? Run(file, query, 1) : [];

    /// <summary>Legt die Datei auch an, nur für Tests.</summary>
    internal static void Write(string file, string statement) => Run(file, statement, 6);

    private static List<Dictionary<string, string?>> Run(string file, string text, int flags)
    {
        var rows = new List<Dictionary<string, string?>>();
        if (!Available) return rows;
        nint db = 0, statement = 0;
        try
        {
            fixed (byte* path = Utf8(file), sql = Utf8(text))
            {
                if (((delegate* unmanaged<byte*, nint*, int, byte*, int>)Function("sqlite3_open_v2"))(path, &db, flags, null) != 0) return rows;
                ((delegate* unmanaged<nint, int, int>)Function("sqlite3_busy_timeout"))(db, 500); // der Launcher schreibt vielleicht gerade
                if (((delegate* unmanaged<nint, byte*, int, nint*, byte**, int>)Function("sqlite3_prepare_v2"))(db, sql, -1, &statement, null) != 0) return rows;
            }
            var step = (delegate* unmanaged<nint, int>)Function("sqlite3_step");
            var name = (delegate* unmanaged<nint, int, nint>)Function("sqlite3_column_name");
            var value = (delegate* unmanaged<nint, int, nint>)Function("sqlite3_column_text");
            var count = ((delegate* unmanaged<nint, int>)Function("sqlite3_column_count"))(statement);
            while (step(statement) == 100 && rows.Count < 10_000)
            {
                var row = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                for (var i = 0; i < count; i++) row[Marshal.PtrToStringUTF8(name(statement, i))!] = Marshal.PtrToStringUTF8(value(statement, i));
                rows.Add(row);
            }
            return rows;
        }
        finally
        {
            if (statement != 0) ((delegate* unmanaged<nint, int>)Function("sqlite3_finalize"))(statement);
            if (db != 0) ((delegate* unmanaged<nint, int>)Function("sqlite3_close"))(db);
        }
    }
}
