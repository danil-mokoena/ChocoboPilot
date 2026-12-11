namespace ChocoboPilot.Core;

public enum LoopAction { None, OpenDutyFinder, Join, AcceptPop, CloseResults, Stop }

// What the game looks like right now, as far as queueing is concerned.
public sealed record LoopInput(
    double Now,
    bool InRace,
    bool ResultsVisible,
    bool Queued,
    bool PopVisible,
    bool DutyFinderOpen,
    bool Busy,
    int Rank,
    bool RaceTicked = false);

public sealed record LoopSettings
{
    // Queue through the Duty Finder. Off: the pilot only drives races you queue for yourself.
    public bool Queue { get; init; } = true;
    // Queue again after each race. Off: race once and stop.
    public bool Repeat { get; init; } = true;
    // Stop once the chocobo reaches this rank (0 = never).
    public int RankTarget { get; init; } = 40;
    // Stop after this many races (0 = no limit).
    public int MaxRaces { get; init; }
    public float QueueDelaySeconds { get; init; } = 4f;
    public float ResultsDelaySeconds { get; init; } = 3f;
}

// The session: nothing happens until Start is pressed. Loading the plugin, logging in, entering a
// track or changing zones never starts it; Stop, the rank target or the race limit end it.
public sealed class RaceLoop
{
    private const double Retry = 4;
    // How many times the Duty Finder is closed and reopened on the race before leaving the ticking to the player.
    public const int SelectTries = 4;
    private int selectTries;
    private bool wasInRace;
    private double leftRaceAt = double.NegativeInfinity;
    private double resultsSince = double.NaN;
    private double lastAction = double.NegativeInfinity;

    public bool Armed { get; private set; }
    public int RacesRun { get; private set; }
    public string StopReason { get; private set; } = "";
    // The Duty Finder is open but no chocobo race is ticked, and opening it on the race did not tick one:
    // the loop waits for the player to tick a race (Join is never pressed on anything else).
    public bool WaitingForSelection { get; private set; }

    public void Start()
    {
        Armed = true; RacesRun = 0; StopReason = "";
        lastAction = double.NegativeInfinity; resultsSince = double.NaN;
        selectTries = 0; WaitingForSelection = false;
    }

    public void Stop(string reason)
    {
        if (!Armed) return;
        Armed = false; StopReason = reason;
    }

    public LoopAction Next(LoopInput i, LoopSettings s)
    {
        if (wasInRace && !i.InRace) { RacesRun++; leftRaceAt = i.Now; }
        wasInRace = i.InRace;
        if (!Armed) return LoopAction.None;

        if (i.InRace)
        {
            if (!i.ResultsVisible) { resultsSince = double.NaN; return LoopAction.None; }
            if (double.IsNaN(resultsSince)) resultsSince = i.Now;
            if (i.Now - resultsSince < s.ResultsDelaySeconds) return LoopAction.None;
            return Throttle(i.Now, LoopAction.CloseResults);
        }

        if (s.RankTarget > 0 && i.Rank >= s.RankTarget) return Finish(L.T("o chocobo chegou ao rank {0}", s.RankTarget));
        if (s.MaxRaces > 0 && RacesRun >= s.MaxRaces) return Finish(L.T("{0} corridas concluídas", RacesRun));
        if (!s.Repeat && RacesRun > 0) return Finish(L.T("corrida concluída"));
        if (i.Busy || !s.Queue) return LoopAction.None;

        if (i.Queued) { selectTries = 0; WaitingForSelection = false; return i.PopVisible ? Throttle(i.Now, LoopAction.AcceptPop) : LoopAction.None; }
        if (i.Now - leftRaceAt < s.QueueDelaySeconds) return LoopAction.None;
        if (!i.DutyFinderOpen) return Throttle(i.Now, LoopAction.OpenDutyFinder);
        if (i.RaceTicked) { WaitingForSelection = false; return Throttle(i.Now, LoopAction.Join); }
        if (selectTries >= SelectTries) { WaitingForSelection = true; return LoopAction.None; }
        var action = Throttle(i.Now, LoopAction.OpenDutyFinder);
        if (action != LoopAction.None) selectTries++;
        return action;
    }

    private LoopAction Finish(string reason) { Stop(reason); return LoopAction.Stop; }

    private LoopAction Throttle(double now, LoopAction action)
    {
        if (now - lastAction < Retry) return LoopAction.None;
        lastAction = now;
        return action;
    }
}
