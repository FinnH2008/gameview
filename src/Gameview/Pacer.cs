namespace Gameview;

/// <summary>
/// Stellt die Schärfe einer Welt so ein, dass das Bild flüssig läuft.
/// Einzelne Hänger zählen nicht, nur wie lange ein Bild in der Regel braucht.
/// </summary>
internal sealed class Pacer
{
    /// <summary>Höhe der Welt und höchste Höhe des fertigen Bildes je Stufe.</summary>
    public static readonly (int World, int Film)[] Steps = [(216, 540), (270, 720), (360, 900), (450, 1080), (540, 1440), (648, 1440), (756, 1440), (900, 1440), (1080, 1440)];
    private const int First = 4, Sample = 24;
    private const double Goal = 1 / 60.0;

    private sealed class State
    {
        public int Level = First, Cap = Steps.Length - 1;
        public double CapUntil, Calm;
        /// <summary>Hier hilft weniger Schärfe nicht, also liegt es nicht an der Welt.</summary>
        public double Floor;
    }

    private readonly Dictionary<string, State> _places = [];
    private readonly double[] _times = new double[Sample];
    private int _count;
    private double _now, _quiet;
    private string _place = "";
    private double _start; // so langsam war es, bevor heruntergestellt wurde
    private int _from = -1;

    public int Level(string place) => _places.TryGetValue(place, out var s) ? s.Level : First;
    /// <summary>Übliche Zeit für ein Bild in Sekunden, 0 solange noch nichts gemessen ist.</summary>
    public double Usual { get; private set; }

    /// <summary>Ein Bild ist fertig.</summary>
    /// <returns>true, wenn sich die Stufe geändert hat.</returns>
    public bool Note(string place, double dt)
    {
        _now += dt;
        if (place != _place)
        {
            // Der Wechsel selbst kostet einmalig Zeit
            (_place, _count, _quiet, _from) = (place, 0, _now + 0.5, -1);
        }
        if (place == "" || _now < _quiet || dt is <= 0 or > 0.25) return false;
        _times[_count++] = dt;
        if (_count < Sample) return false;
        _count = 0;
        var sorted = (double[])_times.Clone();
        Array.Sort(sorted);
        Usual = sorted[Sample / 2];
        if (!_places.TryGetValue(place, out var s)) _places[place] = s = new();
        var goal = Math.Max(Goal, s.Floor);
        if (Usual > goal * 1.25)
        {
            s.Calm = 0;
            if (s.Level == 0)
            {
                // Auch ganz grob nicht flüssig: die Welt ist nicht schuld. Dann lieber wieder ansehnlich
                if (_from >= 0 && Usual > _start * 0.8) (s.Level, s.Floor) = (Math.Min(_from, 3), Usual);
                else s.Floor = Usual;
                _from = -1;
                return true;
            }
            if (_from < 0) (_from, _start) = (s.Level, Usual);
            (s.Cap, s.CapUntil) = (s.Level - 1, _now + 25);
            s.Level = Math.Max(0, s.Level - (Usual > goal * 2.2 ? 3 : Usual > goal * 1.6 ? 2 : 1));
            _quiet = _now + 0.1;
            return true;
        }
        _from = -1;
        s.Calm += Usual * Sample;
        if (_now > s.CapUntil) s.Cap = Steps.Length - 1;
        if (Usual > goal * 1.08 || s.Calm < 1.6 || s.Level >= s.Cap) return false;
        (s.Level, s.Calm, _quiet) = (s.Level + 1, 0, _now + 0.1);
        return true;
    }
}
