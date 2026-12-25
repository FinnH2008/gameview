using System.Diagnostics;

namespace Gameview.Core.Host;

public sealed record ProcessInfo(int Pid, string Name, DateTime Started);

/// <summary>Alles, womit Gameview in Windows eingreift. In Tests durch eine Attrappe ersetzt.</summary>
public interface ISystem
{
    IReadOnlyList<ProcessInfo> Processes();
    /// <summary>Nur die Nummern. Deutlich billiger als <see cref="Processes"/>, läuft während des Spielens alle paar Sekunden.</summary>
    IReadOnlyList<int> Pids();
    /// <summary>Voller Pfad der .exe, null wenn nicht lesbar.</summary>
    string? PathOf(int pid);
    ProcessPriorityClass? GetPriority(int pid);
    bool SetPriority(int pid, ProcessPriorityClass priority);
    Guid? GetPowerPlan();
    bool SetPowerPlan(Guid plan);
    /// <summary>Energiemodus, den Windows zusätzlich zum Plan kennt. Viele Notebooks haben nur diesen.</summary>
    Guid? GetPowerMode();
    bool SetPowerMode(Guid mode);
    /// <summary>Effizienzmodus: sparsame Kerne, niedriger Takt, Speicher wird zuerst ausgelagert.</summary>
    bool Throttle(int pid, bool on);
    /// <summary>Bildschirmschoner und Standby aufschieben. Windows zählt Controller nicht als Eingabe.</summary>
    void StayAwake();
    /// <summary>Bittet das Programm, sich zu schließen (wie ein Klick auf X).</summary>
    bool RequestClose(int pid);
    void Kill(int pid);
    void Launch(Game game);
    /// <summary>Zeigt eines dieser Programme schon ein richtiges Fenster? null, wenn sich das hier nicht feststellen lässt.</summary>
    bool? ShowsWindow(IReadOnlyList<int> pids) => null;
}
