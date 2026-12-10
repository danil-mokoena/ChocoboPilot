using System.Numerics;

namespace ChocoboPilot.Core;

public sealed record PilotSettings
{
    public bool Sprint { get; init; } = true;
    // Share of the stamina bar kept back for the rest of the race: at the start the pilot only sprints
    // while stamina is above this; the reserve shrinks to nothing as the finish line gets closer.
    public float StaminaReserve { get; init; } = .55f;
    // From this point of the race on, sprint whenever there is any stamina left.
    public float FinalStretch { get; init; } = .85f;
    public bool UseItems { get; init; } = true;
    public float ItemDelaySeconds { get; init; } = 1f;
    public bool UseAbilities { get; init; } = true;
    public bool Dodge { get; init; } = true;
    public bool Collect { get; init; } = true;
}

// Decides, frame by frame, whether to sprint, where to steer and when to use the held item or an ability.
// Lead time is how early the pilot reacts: the delay between seeing something and the server agreeing that
// we moved (ping, frame time, the game's own input delay). It shifts the rider's observed position forward.
public sealed class Pilot
{
    // Time a sidestep of about one lane takes, plus a margin: what we look ahead even with no lag.
    public const float ReactionSeconds = .6f;
    public const float MinReach = 10, MaxReach = 40;
    public const float HazardClearance = 3.5f, MonsterClearance = 4.5f;
    public const float PickupLane = 8f;

    private byte lastItem;
    private double itemSince;
    private double lastAbilityTry = double.NegativeInfinity;
    private Vector3? dodging;
    private Turn dodgeTurn;
    private bool harmedDuringDodge;
    private bool wasHarmed;

    public LagCompensator Lag { get; } = new();

    public void Reset()
    {
        lastItem = 0; itemSince = 0; lastAbilityTry = double.NegativeInfinity;
        dodging = null; dodgeTurn = Turn.None; harmedDuringDodge = false; wasHarmed = false;
    }

    public RaceCommand Decide(RaceSnapshot s, PilotSettings p, float leadSeconds)
    {
        var reasons = new List<string>(3);
        var accelerate = ShouldSprint(s, p);
        if (accelerate) reasons.Add(s.Progress >= p.FinalStretch ? "sprint: final stretch" : "sprint: stamina above reserve");

        var turn = p.Dodge || p.Collect ? Steer(s, p, leadSeconds, reasons) : Turn.None;
        var useItem = ShouldUseItem(s, p);
        if (useItem) reasons.Add("item " + s.HeldItemKind);
        var ability = ChooseAbility(s, p);
        if (ability != 0) reasons.Add("ability " + ability);
        return new(accelerate, turn, useItem, ability, string.Join("; ", reasons));
    }

    public static float StaminaNeeded(float progress, PilotSettings p) =>
        progress >= p.FinalStretch ? 0 : Math.Clamp(1 - progress, 0, 1) * p.StaminaReserve;

    public static bool ShouldSprint(RaceSnapshot s, PilotSettings p)
    {
        if (!p.Sprint) return false;
        if (s.Progress >= p.FinalStretch) return s.Stamina > .02f;
        return s.Stamina > StaminaNeeded(s.Progress, p) + .05f;
    }

    // How far ahead to look: what we cover during reaction plus lead time, with a floor and a ceiling.
    public static float Reach(float speed, float leadSeconds) =>
        Math.Clamp(speed * (ReactionSeconds + leadSeconds) + 8, MinReach, MaxReach);

    private Turn Steer(RaceSnapshot s, PilotSettings p, float leadSeconds, List<string> reasons)
    {
        // Where the server will see us by the time a turn lands.
        var origin = Geometry.Project(s.Position, s.Heading, s.Speed * leadSeconds);
        var reach = Reach(s.Speed, leadSeconds);
        HarmTracking(s);

        if (p.Dodge)
        {
            TrackObject? threat = null;
            var threatAhead = float.MaxValue;
            var threatSide = 0f;
            foreach (var o in s.Objects)
            {
                if (!o.IsHazard) continue;
                var (ahead, side) = Geometry.Local(origin, s.Heading, o.Position);
                var clearance = o.Kind == TrackObjectKind.Monster ? MonsterClearance : HazardClearance;
                if (ahead < -1 || ahead > reach || MathF.Abs(side) > clearance) continue;
                if (ahead < threatAhead) { threat = o; threatAhead = ahead; threatSide = side; }
            }
            if (threat != null)
            {
                // Keep the side chosen when the dodge started, so a hazard drifting across the centre line
                // does not make the rider zig-zag into it.
                var same = dodging is { } d && Vector3.Distance(d, threat.Position) < 2f;
                var turn = same ? dodgeTurn : threatSide >= 0 ? Turn.Left : Turn.Right;
                if (!same) { CloseDodge(s); dodging = threat.Position; dodgeTurn = turn; harmedDuringDodge = false; Lag.OnDodge(s.Now); }
                reasons.Add($"dodge {threat.Kind} {threatAhead:0}y {(turn == Turn.Left ? "left" : "right")}");
                return turn;
            }
        }
        CloseDodge(s);

        if (p.Collect)
        {
            TrackObject? best = null;
            var bestAhead = float.MaxValue;
            var bestSide = 0f;
            foreach (var o in s.Objects)
            {
                if (o.Kind != TrackObjectKind.Pickup) continue;
                var (ahead, side) = Geometry.Local(origin, s.Heading, o.Position);
                if (ahead < 3 || ahead > reach * 1.3f || MathF.Abs(side) < 1.2f || MathF.Abs(side) > PickupLane) continue;
                if (HazardOnTheWay(s, origin, ahead, side)) continue;
                if (ahead < bestAhead) { best = o; bestAhead = ahead; bestSide = side; }
            }
            if (best != null)
            {
                var turn = bestSide > 0 ? Turn.Right : Turn.Left;
                reasons.Add($"collect {bestAhead:0}y {(turn == Turn.Left ? "left" : "right")}");
                return turn;
            }
        }
        return Turn.None;
    }

    // A hazard between us and the pickup, on the pickup's side of the lane.
    private static bool HazardOnTheWay(RaceSnapshot s, Vector3 origin, float pickupAhead, float pickupSide)
    {
        foreach (var o in s.Objects)
        {
            if (!o.IsHazard) continue;
            var (ahead, side) = Geometry.Local(origin, s.Heading, o.Position);
            if (ahead < -1 || ahead > pickupAhead + 3) continue;
            if (MathF.Sign(side) == MathF.Sign(pickupSide) && MathF.Abs(side) <= MathF.Abs(pickupSide) + 2) return true;
        }
        return false;
    }

    // A dodge ends when the hazard is behind us. Getting hurt during it means we turned too late.
    private void CloseDodge(RaceSnapshot s)
    {
        if (dodging is not { } hazard) return;
        var (ahead, _) = Geometry.Local(s.Position, s.Heading, hazard);
        if (ahead > -2 && !harmedDuringDodge) return;
        if (!harmedDuringDodge) Lag.OnCleanDodge();
        dodging = null; dodgeTurn = Turn.None; harmedDuringDodge = false;
    }

    private void HarmTracking(RaceSnapshot s)
    {
        if (s.Harmed && !wasHarmed && dodging != null && !harmedDuringDodge)
        {
            harmedDuringDodge = true;
            Lag.OnHarm(s.Now);
        }
        wasHarmed = s.Harmed;
    }

    private bool ShouldUseItem(RaceSnapshot s, PilotSettings p)
    {
        if (s.HeldItem != lastItem) { lastItem = s.HeldItem; itemSince = s.Now; }
        if (!p.UseItems || s.HeldItem == 0 || !s.CanUseItem) return false;
        if (s.Now - itemSince < p.ItemDelaySeconds) return false;
        // Stamina items wait until the bar is low (or the race is nearly over); everything else goes at once.
        return s.HeldItemKind != ItemKind.Stamina || s.Stamina < .6f || s.Progress > .8f;
    }

    private uint ChooseAbility(RaceSnapshot s, PilotSettings p)
    {
        if (!p.UseAbilities || s.Now - lastAbilityTry < 3) return 0;
        if (s.Progress < .05f || (s.Stamina <= .7f && s.Progress <= .75f)) return 0;
        var ability = s.Abilities.FirstOrDefault(a => a.Active && !a.Used && a.Ready);
        if (ability == null) return 0;
        lastAbilityTry = s.Now;
        return ability.Id;
    }
}

// Learns the lead time from outcomes, without measuring the network: when a dodge still ends in a hit,
// the turn came too late, so react earlier; after a run of clean dodges, ease back a little.
public sealed class LagCompensator
{
    public const int Min = 0, Max = 600, Default = 120, StepUp = 40, StepDown = 10, CleanRun = 5;
    private int clean;
    private double lastDodge = double.NegativeInfinity;

    public int LeadMs { get; private set; } = Default;
    public int Hits { get; private set; }
    public int CleanDodges { get; private set; }

    public void Load(int leadMs) => LeadMs = Math.Clamp(leadMs, Min, Max);
    public void OnDodge(double now) => lastDodge = now;

    public void OnHarm(double now)
    {
        if (now - lastDodge > 2) return;
        Hits++; clean = 0;
        LeadMs = Math.Min(Max, LeadMs + StepUp);
    }

    public void OnCleanDodge()
    {
        CleanDodges++;
        if (++clean < CleanRun) return;
        clean = 0;
        LeadMs = Math.Max(Min, LeadMs - StepDown);
    }
}
