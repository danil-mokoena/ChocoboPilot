using ChocoboPilot.Core;
using Dalamud.Configuration;

namespace ChocoboPilot;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = CurrentVersion;
    public const int CurrentVersion = 2;

    // Version 2 (0.3.2): easing off while Lathered became opt-in. It worked, but races ended slower overall,
    // so settings saved by 0.3.0/0.3.1 (where it was on by default) are switched off once.
    public bool Migrate()
    {
        if (Version >= CurrentVersion) return false;
        if (Version < 2) AvoidLathered = false;
        Version = CurrentVersion;
        return true;
    }
    public string Language { get; set; } = "auto";
    public string Theme { get; set; } = "chocobo";

    // Driving.
    public bool Sprint { get; set; } = true;
    public float StaminaReserve { get; set; } = .55f;
    public bool AvoidLathered { get; set; }
    public float CureAt { get; set; } = .35f;
    public bool UseItems { get; set; } = true;
    public bool UseAbilities { get; set; } = true;
    public bool Dodge { get; set; } = true;
    public bool Collect { get; set; } = true;
    public bool Jump { get; set; } = true;
    // Goes back to the left/right answer used up to 0.3.2, for anyone whose race turns the other way.
    public bool SwapTurnKeys { get; set; }

    // Lag compensation: learned from dodges (AutoLead) or fixed by the slider.
    public bool AutoLead { get; set; } = true;
    public int LeadMs { get; set; } = LagCompensator.Default;
    public int LearnedLeadMs { get; set; } = LagCompensator.Default;

    // Session. Nothing here starts anything: the Start button does, every time.
    public bool Queue { get; set; } = true;
    public bool Repeat { get; set; } = true;
    public int RankTarget { get; set; } = 40;
    public int MaxRaces { get; set; }
    // ContentFinderCondition row of the race to queue for (0 = the random race).
    public uint DutyId { get; set; }

    // Coloured rings over traps, slow zones, monsters and coffers while racing.
    public bool ShowMarkers { get; set; } = true;

    // Last races, newest first. Local only.
    public List<RaceRecord> History { get; set; } = [];

    public PilotSettings Pilot() => new()
    {
        Sprint = Sprint, StaminaReserve = Math.Clamp(StaminaReserve, 0, 1), UseItems = UseItems,
        UseAbilities = UseAbilities, Dodge = Dodge, Collect = Collect, Jump = Jump,
        AvoidLathered = AvoidLathered, CureAt = Math.Clamp(CureAt, .05f, .9f),
    };

    public LoopSettings Loop() => new()
    {
        Queue = Queue, Repeat = Repeat, RankTarget = Math.Clamp(RankTarget, 0, 50), MaxRaces = Math.Max(0, MaxRaces),
    };

    public void Save() => Services.Plugin.SavePluginConfig(this);
}
