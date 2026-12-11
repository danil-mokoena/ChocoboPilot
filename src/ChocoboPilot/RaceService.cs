using ChocoboPilot.Core;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using System.Diagnostics;

namespace ChocoboPilot;

// Runs once per frame: reads the race, lets the pilot decide, applies it, and moves the queue loop along.
internal sealed class RaceService : IDisposable
{
    private readonly Configuration config;
    private readonly Pilot pilot = new();
    private readonly RaceLoop loop = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private double lastItemTry = double.NegativeInfinity;
    private bool wasRacing;
    private (int Rank, int Experience, int Max)? atStart;
    private (Turn Turn, bool Accelerate, bool Jump, double Until)? test;

    public RaceGame Game { get; } = new();
    public RaceSnapshot? Snapshot { get; private set; }
    public RaceCommand Command { get; private set; } = RaceCommand.Idle;
    public LoopAction LastAction { get; private set; }
    public string LastActionText { get; private set; } = "";
    public bool Armed => loop.Armed;
    public int RacesRun => loop.RacesRun;
    public string StopReason => loop.StopReason;
    public LagCompensator Lag => pilot.Lag;
    public LatherWatch Lather => pilot.Lather;
    public TurnCheck TurnCheck => pilot.TurnCheck;
    public double Now => clock.Elapsed.TotalSeconds;

    public RaceService(Configuration config)
    {
        this.config = config;
        pilot.Lag.Load(config.LearnedLeadMs);
        Services.Client.Logout += OnLogout;
    }

    public float LeadSeconds => (config.AutoLead ? pilot.Lag.LeadMs : config.LeadMs) / 1000f;

    public string Status =>
        Armed ? RaceGame.InRace ? L.T("pilotando") : RaceGame.Queued ? L.T("na fila") : !config.Queue ? L.T("esperando você entrar na fila")
            : RaceGame.Busy() is { } busy ? L.T("esperando: {0}", busy)
            : loop.WaitingForSelection ? L.T("marque uma corrida de chocobo no Duty Finder") : L.T("entrando na fila")
        : StopReason.Length > 0 ? L.T("parado: {0}", StopReason) : L.T("parado");

    private bool toldToTick;

    public void Start()
    {
        if (RaceGame.Chocobo() == null) RaceGame.RequestChocobo();
        loop.Start();
        toldToTick = false;
        Services.Chat.Print("ChocoboPilot: " + Status);
    }

    public void Stop(string reason)
    {
        if (!loop.Armed) return;
        loop.Stop(reason);
        Game.Control = null;
        Services.Chat.Print("ChocoboPilot: " + Status);
    }

    private void OnLogout(int type, int code) => Stop(L.T("logout"));

    // Diagnostics: hold one input for a second while on a track, to check that steering reaches the game.
    public void TestInput(Turn turn, bool accelerate, bool jump = false) => test = (turn, accelerate, jump, Now + (jump ? .3 : 1));

    public void Update()
    {
        var now = Now;
        var racing = RaceGame.State == RaceChocoboDirector.RaceState.Racing;
        Snapshot = RaceGame.InRace ? Game.Read(now) : null;
        if (racing && !wasRacing) OnRaceStart();
        if (!racing && wasRacing) OnRaceEnd();
        wasRacing = racing;
        Game.SwapTurnKeys = config.SwapTurnKeys;

        if (test is { } t)
        {
            if (now > t.Until || !RaceGame.InRace) { test = null; Game.Control = null; }
            else { Game.Control = new(t.Accelerate, t.Turn, false, 0, "test", t.Jump); return; }
        }

        if (Armed && racing && Snapshot != null)
        {
            Command = pilot.Decide(Snapshot, config.Pilot(), LeadSeconds);
            Game.Control = Command;
            if (Command.UseItem && now - lastItemTry > 2) { lastItemTry = now; Game.UseItem(); }
            if (Command.UseAbility != 0) Game.UseAbility(Command.UseAbility);
        }
        else { Game.Control = null; Command = RaceCommand.Idle; }

        var chocobo = RaceGame.Chocobo();
        var action = loop.Next(new LoopInput(now, RaceGame.InRace, RaceGame.ResultsVisible, RaceGame.Queued, RaceGame.PopVisible,
            RaceGame.DutyFinderOpen, RaceGame.Busy() != null, chocobo?.Rank ?? 0, Armed && Game.RaceTicked()), config.Loop());
        if (action != LoopAction.None) Perform(action);
        if (loop.WaitingForSelection && !toldToTick) { toldToTick = true; Services.Chat.Print("ChocoboPilot: " + L.T("marque uma corrida de chocobo no Duty Finder; o ChocoboPilot só aperta Join com uma corrida marcada.")); }
        if (!loop.WaitingForSelection) toldToTick = false;
    }

    private void Perform(LoopAction action)
    {
        var done = action switch
        {
            LoopAction.OpenDutyFinder => Game.OpenDutyFinder(config.DutyId),
            LoopAction.Join => Game.Join(),
            LoopAction.AcceptPop => Game.AcceptPop(),
            LoopAction.CloseResults => Game.CloseResults(),
            _ => true,
        };
        LastAction = action;
        LastActionText = $"{DateTime.Now:HH:mm:ss} {action}{(done ? "" : " (not available)")}";
        if (action == LoopAction.Stop) { Game.Control = null; Services.Chat.Print("ChocoboPilot: " + Status); }
    }

    private void OnRaceStart()
    {
        pilot.Reset();
        var c = RaceGame.Chocobo();
        atStart = c == null ? null : (c.Rank, c.Experience, c.ExperienceMax);
    }

    private void OnRaceEnd()
    {
        var (place, racers) = Game.Placing();
        var gained = 0;
        if (atStart is { } before && RaceGame.Chocobo() is { } after)
            gained = after.Rank > before.Rank ? before.Max - before.Experience + after.Experience : Math.Max(0, after.Experience - before.Experience);
        config.History.Insert(0, new RaceRecord(DateTime.UtcNow, Game.TrackName(), place, racers, gained, (int)(LeadSeconds * 1000)));
        if (config.History.Count > 30) config.History.RemoveRange(30, config.History.Count - 30);
        config.LearnedLeadMs = pilot.Lag.LeadMs;
        config.Save();
    }

    public void Dispose()
    {
        Services.Client.Logout -= OnLogout;
        Game.Dispose();
    }
}
