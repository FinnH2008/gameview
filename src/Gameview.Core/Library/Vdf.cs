using System.Text;

namespace Gameview.Core.Library;

/// <summary>Valves Textformat (libraryfolders.vdf, appmanifest_*.acf).</summary>
public sealed class Vdf
{
    public Vdf() { }
    internal Vdf(string value) => Value = value;

    public string? Value { get; private init; }
    public Dictionary<string, Vdf> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Vdf? this[string key] => Children.GetValueOrDefault(key);
    public string Text(string key) => this[key]?.Value ?? "";

    public static Vdf Parse(string text)
    {
        var pos = 0;
        return ParseBlock(text, ref pos);
    }

    private static Vdf ParseBlock(string s, ref int pos)
    {
        var node = new Vdf();
        while (Next(s, ref pos) is { } key && key != "}")
        {
            var value = Next(s, ref pos);
            if (value is null) break;
            node.Children[key.TrimStart('"')] = value == "{"
                ? ParseBlock(s, ref pos)
                : new Vdf { Value = value.TrimStart('"') };
        }
        return node;
    }

    // Zeichenketten bekommen ein führendes " als Kennzeichen, damit "{" als Wert nicht als Klammer gilt.
    private static string? Next(string s, ref int pos)
    {
        while (pos < s.Length)
        {
            var c = s[pos];
            if (char.IsWhiteSpace(c)) { pos++; continue; }
            if (c == '/' && pos + 1 < s.Length && s[pos + 1] == '/')
            {
                while (pos < s.Length && s[pos] != '\n') pos++;
                continue;
            }
            if (c is '{' or '}') { pos++; return c.ToString(); }
            var sb = new StringBuilder("\"");
            if (c == '"')
            {
                for (pos++; pos < s.Length && s[pos] != '"'; pos++)
                {
                    if (s[pos] == '\\' && pos + 1 < s.Length)
                    {
                        pos++;
                        sb.Append(s[pos] switch { 'n' => '\n', 't' => '\t', var e => e });
                    }
                    else sb.Append(s[pos]);
                }
                pos++;
            }
            else
            {
                while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] is not ('{' or '}' or '"')) sb.Append(s[pos++]);
            }
            return sb.ToString();
        }
        return null;
    }
}
