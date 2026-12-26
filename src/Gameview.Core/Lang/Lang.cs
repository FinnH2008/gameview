using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Gameview.Core;

/// <summary>
/// Die Sprache der Oberfläche. Im Code stehen die deutschen Texte in <c>T(…)</c>, die englischen dazu in en.json.
/// Fehlt dort einer, bleibt er deutsch. Ein Test meldet das.
/// </summary>
public static class Lang
{
    private static readonly Lazy<Dictionary<string, string>> Table = new(() =>
    {
        using var file = typeof(Lang).Assembly.GetManifestResourceStream("en.json")!;
        using var json = JsonDocument.Parse(file);
        return json.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
    });

    public static bool English { get; private set; }

    /// <summary>Für Zahlen, Uhrzeit und Datum.</summary>
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(English ? "en-US" : "de-DE");

    /// <summary>So nennen Steam und iTunes Sprache und Land.</summary>
    internal static string Steam => English ? "english" : "german";
    internal static string Country => English ? "US" : "DE";

    public static string Percent(double value, string format = "0") => value.ToString(format, Culture) + (English ? "%" : " %");

    /// <summary>Die Sprache des Systems. Wo kein Deutsch eingestellt ist, passt Englisch am besten.</summary>
    private static string Own => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "de" : "en";

    /// <summary>Zum Durchschalten: Der erste Druck wechselt gleich sichtbar die Sprache.</summary>
    public static string After(string choice) => choice == "auto" ? Own == "de" ? "en" : "de" : choice == Own ? "auto" : Own;

    /// <param name="choice">„de“, „en“ oder „auto“ für die Sprache des Systems.</param>
    public static void Use(string choice)
    {
        English = (choice == "auto" ? Own : choice) == "en";
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = Culture;
    }

    public static string T(string text) => English && Table.Value.TryGetValue(text, out var en) ? en : text;

    /// <summary>Für Wörter, die im Englischen je nach Stelle anders heißen.</summary>
    public static string T(string text, string english) => English ? english : text;

    public static string T(Filled text) => text.Finish();

    /// <summary>Alle Übersetzungen, für die Tests.</summary>
    public static IReadOnlyDictionary<string, string> All => Table.Value;

    /// <summary>Ein Text mit eingesetzten Werten, zum Beispiel <c>T($"{n} Spiele")</c>. In der Tabelle steht er als „{0} Spiele“.</summary>
    [InterpolatedStringHandler]
    public ref struct Filled(int literals, int holes)
    {
        private readonly StringBuilder _text = new(literals + holes * 3);
        private readonly List<string> _values = new(holes);

        public readonly void AppendLiteral(string part) => _text.Append(part);
        public readonly void AppendFormatted<TValue>(TValue value, string? format = null) => Put(value is IFormattable f ? f.ToString(format, CultureInfo.CurrentCulture) : value?.ToString());

        private readonly void Put(string? value)
        {
            _text.Append('{').Append(_values.Count).Append('}');
            _values.Add(value ?? "");
        }

        internal readonly string Finish()
        {
            var pattern = T(_text.ToString());
            var done = new StringBuilder(pattern.Length + 32);
            for (var i = 0; i < pattern.Length; i++)
            {
                if (pattern[i] == '{' && i + 2 < pattern.Length && pattern[i + 2] == '}' && pattern[i + 1] - '0' is var n && n >= 0 && n < _values.Count) { done.Append(_values[n]); i += 2; }
                else done.Append(pattern[i]);
            }
            return done.ToString();
        }
    }
}
