using System.Text;
using System.Text.RegularExpressions;
using Gameview.Core;

namespace Gameview.Tests;

/// <summary>Zu jedem deutschen Text im Code gibt es einen englischen, und umgekehrt.</summary>
public sealed partial class LangTests
{
    private static readonly string Source = FindSource();

    private static string FindSource()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "src", "Gameview.Core"))) return Path.Combine(dir.FullName, "src");
        throw new DirectoryNotFoundException("Der Quelltext liegt nicht neben den Tests.");
    }

    private static IEnumerable<string> Files() => Directory.EnumerateFiles(Source, "*.cs", SearchOption.AllDirectories)
        .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    /// <summary>Liest ab dem Anführungszeichen einen Text. Eingesetzte Werte werden zu {0}, {1} und so weiter.</summary>
    private static string Read(string code, ref int at, bool filled)
    {
        var text = new StringBuilder();
        var holes = 0;
        for (at++; code[at] != '"'; at++)
        {
            if (code[at] == '\\')
            {
                at++;
                if (code[at] == 'u') { text.Append((char)Convert.ToInt32(code.Substring(at + 1, 4), 16)); at += 4; }
                else text.Append(code[at] switch { 'n' => '\n', 't' => '\t', var c => c });
            }
            else if (filled && code[at] == '{' && code[at + 1] != '{')
            {
                for (var depth = 0; ; at++)
                {
                    if (code[at] == '"') Read(code, ref at, code[at - 1] == '$');
                    else if (code[at] == '{') depth++;
                    else if (code[at] == '}' && --depth == 0) break;
                }
                text.Append('{').Append(holes++).Append('}');
            }
            else
            {
                if (filled && code[at] is '{' or '}') at++;
                text.Append(code[at]);
            }
        }
        return text.ToString();
    }

    [Fact]
    public void Jeder_Text_ist_uebersetzt()
    {
        var missing = new List<string>();
        foreach (var file in Files())
        {
            var code = File.ReadAllText(file);
            foreach (Match m in Call().Matches(code))
            {
                var at = m.Index + m.Length - 1;
                var text = Read(code, ref at, m.Value.Contains('$'));
                if (code[at + 1] == ',') continue; // das Englische steht gleich daneben
                if (!Lang.All.ContainsKey(text)) missing.Add($"{Path.GetFileName(file)}: {text}");
            }
        }
        Assert.Empty(missing);
    }

    [Fact]
    public void Keine_Uebersetzung_ist_uebrig()
    {
        var code = string.Concat(Files().Select(File.ReadAllText));
        // Vom längsten festen Stück an gesucht, die eingesetzten Werte heißen im Code ja anders
        var unused = Lang.All.Keys.Where(k => !code.Contains(Hole().Split(k).MaxBy(p => p.Length)!.Replace("\n", "\\n"))).ToList();
        Assert.Empty(unused);
    }

    [Fact]
    public void Eingesetzte_Werte_gehen_nicht_verloren() => Assert.All(Lang.All, p =>
    {
        Assert.Equal(Hole().Matches(p.Key).Select(m => m.Value).Order(), Hole().Matches(p.Value).Select(m => m.Value).Order());
        Assert.False(string.IsNullOrWhiteSpace(p.Value));
        Assert.Equal((p.Key[0] == ' ', p.Key[^1] == ' '), (p.Value[0] == ' ', p.Value[^1] == ' ')); // Stücke, die an andere gehängt werden
        Assert.DoesNotContain('„', p.Value);
    });

    [GeneratedRegex(@"(?<![\w.])T\(\$?""")]
    private static partial Regex Call();
    [GeneratedRegex(@"\{\d\}")]
    private static partial Regex Hole();
}
