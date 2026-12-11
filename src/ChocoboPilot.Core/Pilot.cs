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
    // Lathered: above a hidden speed (raised by Endurance) the chocobo burns stamina much faster. The pilot
    // lets go of the accelerator while it is lathered, so the speed settles just under that line.
    // Off by default: it does what it says, but in races it lost more time than the stamina it saved.
    public bool AvoidLathered { get; init; }
    // Choco Cure waits until the bar is at or below this (or for the final stretch).
    public float CureAt { get; init; } = .35f;
    public bool UseItems { get; init; } = true;
    public float ItemDelaySeconds { get; init; } = 1f;
    public bool UseAbilities { get; init; } = true;
    public bool Dodge { get; init; } = true;
    // Jump over a trap or slow zone still in the way when it gets close, and up to the floating golden coffers.
    public bool Jump { get; init; } = true;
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
    // Slow zones are wide floor panels, not points: give them more room, and see them earlier, because
    // getting a chocobo clear of something that wide takes longer than a sidestep.
    public const float SlowClearance = 5.5f, SlowReachFactor = 1.5f;
    public const float PickupLane = 8f;

    private byte lastItem;
    private double itemSince;
    private double lastAbilityTry = double.NegativeInfinity;
    private Vector3? dodging;
    private Turn dodgeTurn;
    private bool harmedDuringDodge;
    private bool wasHarmed;

    public LagCompensator Lag { get; } = new();
    public LatherWatch Lather { get; } = new();
    public TurnCheck TurnCheck { get; } = new();

    public void Reset()
    {
        TurnCheck.Reset();
        PastFirstCoffer = false;
        lastItem = 0; itemSince = 0; lastAbilityTry = double.NegativeInfinity;
        dodging = null; dodgeTurn = Turn.None; harmedDuringDodge = false; wasHarmed = false;
        lastJump = double.NegativeInfinity;
        Lather.Reset();
    }

    public RaceCommand Decide(RaceSnapshot s, PilotSettings p, float leadSeconds)
    {
        var reasons = new List<string>(3);
        var accelerate = ShouldSprint(s, p);
        if (accelerate && p.AvoidLathered && Lather.Coast(s, p))
        {
            accelerate = false;
            reasons.Add(s.Lathered == null ? "ease off: stamina draining fast (lathered?)" : "ease off: lathered");
        }
        else if (accelerate) reasons.Add(s.Progress >= p.FinalStretch ? "sprint: final stretch" : "sprint: stamina above reserve");
        Lather.Observe(s, accelerate);

        var turn = p.Dodge || p.Collect ? Steer(s, p, leadSeconds, reasons) : Turn.None;
        // The pilot decides in its own left/right; the check learns whether the race's keys agree.
        TurnCheck.Observe(s);
        if (TurnCheck.Inverted) reasons.Add("keys swapped");
        turn = TurnCheck.Map(turn);
        TurnCheck.Pressed(s, turn);
        var jump = ShouldJump(s, p, leadSeconds, reasons);
        TrackCoffers(s);
        var useItem = ShouldUseItem(s, p);
        if (useItem) reasons.Add("item " + s.HeldItemKind);
        var ability = ChooseAbility(s, p);
        if (ability != 0) reasons.Add("ability " + ability);
        return new(accelerate, turn, useItem, ability, string.Join("; ", reasons), jump);
    }

    // How long before reaching something the jump starts (on top of the lead time), how long the button is
    // held, how soon another jump may follow, and how far to the side something still counts as in our path.
    // Golden coffers get a wider lane: the collect steering only lines up to within about a lane of them,
    // and missing the jump means missing the coffer.
    public const float JumpLeadSeconds = .3f, JumpHoldSeconds = .15f, JumpCooldown = .8f, JumpLane = 2.2f, CofferJumpLane = 3.2f;
    private double lastJump = double.NegativeInfinity;

    private bool ShouldJump(RaceSnapshot s, PilotSettings p, float leadSeconds, List<string> reasons)
    {
        if (!p.Jump) return false;
        if (s.Now - lastJump < JumpHoldSeconds) { reasons.Add("jump"); return true; }
        if (s.Now - lastJump < JumpCooldown || s.Speed < 3) return false;
        var trigger = s.Speed * (leadSeconds + JumpLeadSeconds) + 1;
        foreach (var o in s.Objects)
        {
            var hazard = p.Dodge && o.Kind is TrackObjectKind.Trap or TrackObjectKind.Slow;
            var coffer = p.Collect && o.DataId == Knowledge.YellowCoffer;
            if (!hazard && !coffer) continue;
            var (ahead, side) = Geometry.Local(s.Position, s.Heading, o.Position);
            var lane = coffer ? CofferJumpLane : o.Kind == TrackObjectKind.Slow ? SlowClearance * .6f : JumpLane;
            if (ahead < .5f || ahead > trigger || MathF.Abs(side) > lane) continue;
            lastJump = s.Now;
            reasons.Add($"jump {(coffer ? "golden coffer" : o.Kind.ToString())} {ahead:0}y");
            return true;
        }
        return false;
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
                var clearance = o.Kind switch { TrackObjectKind.Monster => MonsterClearance, TrackObjectKind.Slow => SlowClearance, _ => HazardClearance };
                var lookAhead = o.Kind == TrackObjectKind.Slow ? MathF.Min(reach * SlowReachFactor, MaxReach * SlowReachFactor) : reach;
                if (ahead < -1 || ahead > lookAhead || MathF.Abs(side) > clearance) continue;
                if (ahead < threatAhead) { threat = o; threatAhead = ahead; threatSide = side; }
            }
            if (threat != null)
            {
                // Keep the side chosen when the dodge started, so a hazard drifting across the centre line
                // does not make the rider zig-zag into it.
                var same = dodging is { } d && Vector3.Distance(d, threat.Position) < 2f;
                if (!same)
                {
                    var (turn, left, right) = ChooseSide(s, origin, reach, threat, threatSide);
                    // A second hazard while still going round the first (two panels in one lane): keep
                    // going the same way unless the other side is clearly cheaper, so the rider does not
                    // swing back across.
                    if (dodging != null && dodgeTurn != Turn.None && turn != dodgeTurn)
                    {
                        var kept = dodgeTurn == Turn.Left ? left : right;
                        var other = dodgeTurn == Turn.Left ? right : left;
                        if (kept <= other + SwitchMargin) turn = dodgeTurn;
                    }
                    CloseDodge(s); dodging = threat.Position; dodgeTurn = turn; harmedDuringDodge = false; Lag.OnDodge(s.Now);
                    dodgeCosts = $"L {left:0.0} / R {right:0.0}";
                }
                reasons.Add($"dodge {threat.Kind} {threatAhead:0}y {(dodgeTurn == Turn.Left ? "left" : "right")} ({dodgeCosts})");
                return dodgeTurn;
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

    // Crossing in front of a hazard (going round it on its own side) is riskier than stepping away, so its
    // sideways distance counts half again.
    public const float BlockedSidePenalty = 8f, PickupSideBonus = 4f, CrossingFactor = 1.5f, SwitchMargin = 4f;
    private string dodgeCosts = "";

    public static float ClearanceOf(TrackObjectKind kind) =>
        kind switch { TrackObjectKind.Monster => MonsterClearance, TrackObjectKind.Slow => SlowClearance, _ => HazardClearance };

    // Which way round a hazard: each side costs the sideways distance needed to clear it, plus a penalty if
    // another hazard waits where we would end up, minus a bonus for a coffer or boost on that side.
    // The cheaper side wins; on a tie, away from the hazard. Side is positive to the right.
    public static (Turn Turn, float Left, float Right) ChooseSide(RaceSnapshot s, Vector3 origin, float reach, TrackObject threat, float threatSide)
    {
        var clearance = ClearanceOf(threat.Kind);
        float Cost(int dir)
        {
            var move = MathF.Max(0, clearance + dir * threatSide);
            var cost = MathF.Sign(threatSide) == dir ? move * CrossingFactor : move;
            var landing = dir * MathF.Max(move, 1f);
            foreach (var o in s.Objects)
            {
                if (ReferenceEquals(o, threat) || o.Kind == TrackObjectKind.Racer) continue;
                var (ahead, side) = Geometry.Local(origin, s.Heading, o.Position);
                if (ahead < -1 || ahead > reach * 1.3f) continue;
                if (o.IsHazard && MathF.Abs(side - landing) < ClearanceOf(o.Kind)) cost += BlockedSidePenalty;
                else if (o.Kind == TrackObjectKind.Pickup && MathF.Sign(side) == dir && MathF.Abs(side) <= PickupLane) cost -= PickupSideBonus;
            }
            return cost;
        }
        var left = Cost(-1);
        var right = Cost(1);
        var turn = MathF.Abs(left - right) < .01f ? (threatSide >= 0 ? Turn.Left : Turn.Right) : left < right ? Turn.Left : Turn.Right;
        return (turn, left, right);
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
        // Stamina items wait until the bar is low, or until the race is nearly over and there is room to fill;
        // everything else goes at once.
        return s.HeldItemKind != ItemKind.Stamina || s.Stamina < .5f || (s.Progress > .8f && s.Stamina < .9f);
    }

    private uint ChooseAbility(RaceSnapshot s, PilotSettings p)
    {
        if (!p.UseAbilities || s.Now - lastAbilityTry < 3 || s.Progress < .05f) return 0;
        var ability = s.Abilities.FirstOrDefault(a => a.Active && !a.Used && a.Ready && Worth(a.Id, s, p, PastFirstCoffer));
        if (ability == null) return 0;
        lastAbilityTry = s.Now;
        return ability.Id;
    }

    // Choco Reflect sends back what the others throw, and they only have something to throw once the first
    // coffers are behind: holding an item ourselves, a coffer passed, or a third of the race run all count.
    public const float ReflectFallbackProgress = .35f;
    public bool PastFirstCoffer { get; private set; }

    private void TrackCoffers(RaceSnapshot s)
    {
        if (PastFirstCoffer) return;
        if (s.HeldItem != 0 || s.Progress >= ReflectFallbackProgress) { PastFirstCoffer = true; return; }
        foreach (var o in s.Objects)
        {
            if (o.DataId is not (Knowledge.YellowCoffer or Knowledge.SilverCoffer)) continue;
            var (ahead, side) = Geometry.Local(s.Position, s.Heading, o.Position);
            if (ahead is < -1 and > -15 && MathF.Abs(side) < 15) { PastFirstCoffer = true; return; }
        }
    }

    // Each ability once per race, at the moment it pays off.
    public static bool Worth(uint id, RaceSnapshot s, PilotSettings p, bool pastFirstCoffer = true) => Knowledge.RoleOf(id) switch
    {
        AbilityRole.Reflect => pastFirstCoffer,
        // A cure never goes to waste: only with room for all of it, and only when the bar is low
        // or in the final stretch (its last chance to be used at all).
        AbilityRole.Cure => s.Stamina <= 1 - Knowledge.CureAmount(id) && (s.Stamina <= p.CureAt || s.Progress >= p.FinalStretch),
        AbilityRole.Dash => s.Progress >= .1f && !s.Has(Knowledge.Lamed) && !s.Has(Knowledge.Frenzied),
        AbilityRole.Esuna => s.Harmed,
        AbilityRole.Ease => s.Has(Knowledge.Heavy),
        AbilityRole.Calm => s.Has(Knowledge.Frenzied),
        AbilityRole.Steal => s.HeldItem == 0,
        AbilityRole.SuperSprint => s.Progress >= p.FinalStretch,
        AbilityRole.Anytime => true,
        _ => false,
    };
}

// Checks in the race that the left/right keys turn the chocobo the way the pilot means. After a key has been
// held a moment, the change in heading (worked out from movement, so it is in the same frame the pilot sees
// the track in) says which way the chocobo actually turned. Heading grows when turning left. If the keys keep
// turning it the other way, the pilot's left and right are swapped from then on; the verdict is kept between
// races and can swing back on the same evidence. Track curves add noise, hence the votes and the margin.
public sealed class TurnCheck
{
    public const float HoldSeconds = .3f, MinTurn = .05f, MinSpeed = 5f;
    public const int Needed = 3, Cap = 20;

    public bool Inverted { get; private set; }
    public int Agree { get; private set; }
    public int Disagree { get; private set; }

    private Turn held;
    private double since;
    private float startHeading;
    private bool sampled;

    // Between races only the sample in progress is dropped.
    public void Reset() { held = Turn.None; sampled = false; }

    public Turn Map(Turn turn) => !Inverted || turn == Turn.None ? turn : turn == Turn.Left ? Turn.Right : Turn.Left;

    public void Observe(RaceSnapshot s)
    {
        if (held == Turn.None || sampled || s.Now - since < HoldSeconds) return;
        sampled = true;
        if (s.Speed < MinSpeed) return;
        var dh = Wrap(s.Heading - startHeading);
        if (MathF.Abs(dh) < MinTurn) return;
        if (dh > 0 == (held == Turn.Left)) Agree++; else Disagree++;
        if (Agree + Disagree > Cap) { Agree = (Agree + 1) / 2; Disagree = (Disagree + 1) / 2; }
        if (!Inverted && Disagree >= Needed && Disagree >= 3 * Agree) Inverted = true;
        else if (Inverted && Agree >= Needed && Agree >= 3 * Disagree) Inverted = false;
    }

    // The key actually sent this frame (after Map).
    public void Pressed(RaceSnapshot s, Turn key)
    {
        if (key == held) return;
        held = key; since = s.Now; startHeading = s.Heading; sampled = false;
    }

    private static float Wrap(float a)
    {
        while (a > MathF.PI) a -= 2 * MathF.PI;
        while (a < -MathF.PI) a += 2 * MathF.PI;
        return a;
    }
}

// Tells when to let go of the accelerator because the chocobo is lathered. The race HUD's mark is used when
// it can be read; otherwise lathering is inferred from stamina draining much faster than the calmest sprint
// seen this race. After easing off the pilot coasts a moment so it does not flicker on and off.
public sealed class LatherWatch
{
    public const float CoastSeconds = 1.2f, Window = .6f, FastFactor = 1.6f, MinRate = .004f, Warmup = 1.5f;
    private readonly Queue<(double Now, float Stamina)> samples = new();
    private double coastUntil = double.NegativeInfinity, sprintSince = double.NaN;
    private float calmest = float.MaxValue;

    public float? Rate { get; private set; }
    public float? CalmestRate => calmest == float.MaxValue ? null : calmest;
    public int Easings { get; private set; }

    public void Reset()
    {
        samples.Clear(); coastUntil = double.NegativeInfinity; sprintSince = double.NaN;
        calmest = float.MaxValue; Rate = null; Easings = 0;
    }

    public bool Coast(RaceSnapshot s, PilotSettings p)
    {
        // Spend everything at the end; and stamina does not matter while tireless, super sprinting or frenzied.
        if (s.Progress >= p.FinalStretch || s.Has(Knowledge.Tireless) || s.Has(Knowledge.SuperSprinting) || s.Has(Knowledge.Frenzied)) return false;
        if (s.Now < coastUntil) return true;
        var lathered = s.Lathered ?? (Rate is { } rate && calmest != float.MaxValue && rate > MathF.Max(calmest * FastFactor, MinRate));
        if (!lathered) return false;
        coastUntil = s.Now + CoastSeconds;
        Easings++;
        samples.Clear(); sprintSince = double.NaN; Rate = null;
        return true;
    }

    // Called every frame with what the pilot decided: drain is only measured while sprinting.
    public void Observe(RaceSnapshot s, bool sprinting)
    {
        if (!sprinting) { samples.Clear(); sprintSince = double.NaN; Rate = null; return; }
        if (double.IsNaN(sprintSince)) sprintSince = s.Now;
        samples.Enqueue((s.Now, s.Stamina));
        while (samples.Count > 2 && s.Now - samples.Peek().Now > Window) samples.Dequeue();
        var (t0, st0) = samples.Peek();
        if (s.Now - t0 < Window * .8) return;
        var rate = (st0 - s.Stamina) / (float)(s.Now - t0);
        // A stamina gain (item, coffer) is not a drain rate.
        if (rate < 0) { Rate = null; return; }
        Rate = rate;
        if (s.Now - sprintSince >= Warmup && rate >= MinRate / 4) calmest = MathF.Min(calmest, rate);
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
