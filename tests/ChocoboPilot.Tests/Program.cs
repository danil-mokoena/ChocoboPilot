using ChocoboPilot.Core;
using System.Numerics;

var tests = new List<(string, Action)>();
void Test(string name, Action run) => tests.Add((name, run));
void Assert(bool result, string message = "Assertion failed") { if (!result) throw new Exception(message); }

// Rider at the origin facing south (+Z): ahead is +Z, right is -X.
RaceSnapshot Snap(double now = 10, float progress = .3f, float stamina = .8f, float speed = 12, byte item = 0, ItemKind kind = ItemKind.Unknown,
    bool canUse = false, IReadOnlyList<RaceAbility>? abilities = null, IReadOnlyList<TrackObject>? objects = null, bool harmed = false, float z = 0) =>
    new(now, progress, stamina, new Vector3(0, 0, z), 0, speed, item, kind, canUse, abilities ?? [], objects ?? [], harmed);
TrackObject Obj(TrackObjectKind kind, float x, float z) => new(kind, new Vector3(x, 0, z), 0);
var defaults = new PilotSettings();

Test("Geometry: facing south, +Z is ahead and -X is to the right; facing east, +Z is to the right", () =>
{
    var (ahead, side) = Geometry.Local(Vector3.Zero, 0, new Vector3(-2, 0, 10));
    Assert(MathF.Abs(ahead - 10) < 1e-4 && MathF.Abs(side - 2) < 1e-4, $"{ahead} {side}");
    (ahead, side) = Geometry.Local(Vector3.Zero, MathF.PI / 2, new Vector3(5, 0, 3));
    Assert(MathF.Abs(ahead - 5) < 1e-4 && MathF.Abs(side - 3) < 1e-4, $"{ahead} {side}");
    Assert(MathF.Abs(Geometry.HeadingOf(new Vector3(1, 0, 0)) - MathF.PI / 2) < 1e-4);
});

Test("Sprint keeps a stamina reserve that shrinks towards the finish, then spends everything", () =>
{
    Assert(Pilot.ShouldSprint(Snap(progress: .1f, stamina: .9f), defaults));
    Assert(!Pilot.ShouldSprint(Snap(progress: .1f, stamina: .5f), defaults), "should keep the reserve early on");
    Assert(Pilot.ShouldSprint(Snap(progress: .6f, stamina: .5f), defaults), "reserve should have shrunk");
    Assert(Pilot.ShouldSprint(Snap(progress: .9f, stamina: .05f), defaults), "final stretch spends what is left");
    Assert(!Pilot.ShouldSprint(Snap(progress: .9f, stamina: .01f), defaults));
    Assert(!Pilot.ShouldSprint(Snap(stamina: 1), defaults with { Sprint = false }));
});

Test("A trap straight ahead and slightly right is dodged to the left, and the side is kept until it is passed", () =>
{
    var pilot = new Pilot();
    var trap = Obj(TrackObjectKind.Trap, -.5f, 12); // .5 to the right
    var first = pilot.Decide(Snap(objects: [trap]), defaults, 0);
    Assert(first.Turn == Turn.Left, first.Reason);
    // While turning, the trap drifts to our left side of the centre line: still keep going left.
    var drifted = Obj(TrackObjectKind.Trap, .4f, 12);
    var second = pilot.Decide(Snap(now: 10.1, objects: [drifted]), defaults, 0);
    Assert(second.Turn == Turn.Left, second.Reason);
});

Test("Dodge side is weighed: both directions happen, a coffer pulls the dodge its way, a second hazard pushes it away", () =>
{
    // x < 0 is to the right when facing +Z.
    var right = Obj(TrackObjectKind.Trap, -.5f, 12);
    var left = Obj(TrackObjectKind.Trap, .5f, 12);
    Assert(new Pilot().Decide(Snap(objects: [right]), defaults, 0).Turn == Turn.Left, "trap slightly right: go left");
    Assert(new Pilot().Decide(Snap(objects: [left]), defaults, 0).Turn == Turn.Right, "trap slightly left: go right");
    var coffer = new Pilot().Decide(Snap(objects: [right, Obj(TrackObjectKind.Pickup, -5, 16)]), defaults, 0);
    Assert(coffer.Turn == Turn.Right, "coffer on the right is worth the longer way: " + coffer.Reason);
    var blocked = new Pilot().Decide(Snap(objects: [left, Obj(TrackObjectKind.Trap, -3.5f, 15)]), defaults, 0);
    Assert(blocked.Turn == Turn.Left, "another trap waits on the right: " + blocked.Reason);
});

Test("Two panels in the left lane: the rider goes right and does not swing back left at the second one", () =>
{
    // x > 0 is to the left when facing +Z.
    var pilot = new Pilot();
    var near = Obj(TrackObjectKind.Slow, 3, 12);
    var far = Obj(TrackObjectKind.Slow, 3, 20);
    var first = pilot.Decide(Snap(objects: [near, far]), defaults, 0);
    Assert(first.Turn == Turn.Right, first.Reason);
    // Side by side, filling the lane.
    var pair = new Pilot().Decide(Snap(objects: [Obj(TrackObjectKind.Slow, 1.5f, 12), Obj(TrackObjectKind.Slow, 4.5f, 12)]), defaults, 0);
    Assert(pair.Turn == Turn.Right, pair.Reason);
    // Past the first one, after moving right, the second now reads about straight ahead: keep going right.
    var second = pilot.Decide(Snap(now: 10.5, z: 13, objects: [Obj(TrackObjectKind.Slow, 3, 11.5f), Obj(TrackObjectKind.Slow, -.2f, 20)]), defaults, 0);
    Assert(second.Turn == Turn.Right, second.Reason);
});

Test("Turn keys check: if holding left keeps turning the chocobo right, left and right are swapped", () =>
{
    var tc = new TurnCheck();
    var t = 0.0;
    void Sample(Turn key, float headingChange)
    {
        tc.Pressed(Snap(now: t), key);
        t += .4;
        tc.Observe(Snap(now: t) with { Heading = headingChange });
        tc.Pressed(Snap(now: t), Turn.None);
        t += .1;
    }
    Sample(Turn.Left, .2f);
    Assert(!tc.Inverted && tc.Agree == 1, "left turned left");
    Sample(Turn.Right, .01f); // too small to count
    Assert(tc.Agree + tc.Disagree == 1);
    Sample(Turn.Left, -.2f);
    Sample(Turn.Right, .2f);
    Assert(!tc.Inverted, "2 against 1 is not enough");
    Sample(Turn.Left, -.2f);
    Assert(tc.Inverted, "3 against 1");
    Assert(tc.Map(Turn.Left) == Turn.Right && tc.Map(Turn.None) == Turn.None);
    // Pilot output goes through it.
    var pilot = new Pilot();
    for (var i = 0; i < 4; i++)
    {
        pilot.TurnCheck.Pressed(Snap(now: t), Turn.Left); t += .4;
        pilot.TurnCheck.Observe(Snap(now: t) with { Heading = -.2f }); pilot.TurnCheck.Pressed(Snap(now: t), Turn.None); t += .1;
    }
    var swapped = pilot.Decide(Snap(now: t, objects: [Obj(TrackObjectKind.Trap, -.5f, 12)]), defaults, 0);
    Assert(swapped.Turn == Turn.Right && swapped.Reason.Contains("keys swapped"), swapped.Reason);
    for (var i = 0; i < 12; i++) Sample(Turn.Left, .2f);
    Assert(!tc.Inverted, "swings back on the same evidence");
});

Test("Slow zones are wide: dodged from farther out and with more room than a trap; speed panels are steered onto", () =>
{
    // 5 y to the side and 20 y ahead at 12 y/s: a trap there is ignored, a slow panel is not.
    Assert(new Pilot().Decide(Snap(objects: [Obj(TrackObjectKind.Trap, -5, 20)]), defaults, 0).Turn == Turn.None, "trap out of lane");
    var slow = new Pilot().Decide(Snap(objects: [Obj(TrackObjectKind.Slow, -5, 20)]), defaults, 0);
    Assert(slow.Turn == Turn.Left && slow.Reason.Contains("Slow"), slow.Reason);
    Assert(Knowledge.Classify(2005039, "", false) == TrackObjectKind.Slow && Knowledge.Classify(2005038, "", false) == TrackObjectKind.Pickup);
    var boost = new Pilot().Decide(Snap(objects: [Obj(TrackObjectKind.Pickup, 4, 15)]), defaults, 0);
    Assert(boost.Turn != Turn.None && boost.Reason.Contains("collect"), boost.Reason);
    // A sprint panel straight ahead is driven over: no dodge, no jump.
    var sprint = new Pilot().Decide(Snap(objects: [new(TrackObjectKind.Pickup, new Vector3(0, 0, 4), 2005038)]), defaults, 0);
    Assert(sprint.Turn == Turn.None && !sprint.Jump, sprint.Reason);
});

Test("Jumps: up to a golden coffer, over a trap still in the path; held briefly, then a cooldown; not for blue coffers", () =>
{
    TrackObject Id(uint id, TrackObjectKind kind, float x, float z) => new(kind, new Vector3(x, 0, z), id);
    // 12 y/s and no lead: the jump starts about 12 × 0.3 + 1 = 4.6 y before.
    var gold = new Pilot();
    Assert(!gold.Decide(Snap(now: 10, objects: [Id(Knowledge.YellowCoffer, TrackObjectKind.Pickup, 0, 8)]), defaults, 0).Jump, "still too far");
    var jumped = gold.Decide(Snap(now: 10.3, objects: [Id(Knowledge.YellowCoffer, TrackObjectKind.Pickup, 0, 4)]), defaults, 0);
    Assert(jumped.Jump && jumped.Reason.Contains("golden coffer"), jumped.Reason);
    Assert(gold.Decide(Snap(now: 10.4), defaults, 0).Jump, "button held a moment");
    Assert(!gold.Decide(Snap(now: 10.6, objects: [Id(Knowledge.YellowCoffer, TrackObjectKind.Pickup, 0, 3)]), defaults, 0).Jump, "cooldown");
    Assert(gold.Decide(Snap(now: 11.2, objects: [Id(Knowledge.YellowCoffer, TrackObjectKind.Pickup, 0, 3)]), defaults, 0).Jump, "next coffer after the cooldown");
    Assert(new Pilot().Decide(Snap(objects: [Id(Knowledge.YellowCoffer, TrackObjectKind.Pickup, 3, 4)]), defaults, 0).Jump, "golden coffer a lane off still gets the jump");
    Assert(!new Pilot().Decide(Snap(objects: [Id(2005025, TrackObjectKind.Pickup, 0, 4)]), defaults, 0).Jump, "blue coffer is on the ground");
    var trap = new Pilot().Decide(Snap(objects: [Id(Knowledge.RedTrap, TrackObjectKind.Trap, .5f, 4)]), defaults, 0);
    Assert(trap.Jump, trap.Reason);
    Assert(!new Pilot().Decide(Snap(objects: [Id(Knowledge.RedTrap, TrackObjectKind.Trap, 3, 4)]), defaults, 0).Jump, "beside the path");
    Assert(!new Pilot().Decide(Snap(objects: [Id(Knowledge.RedTrap, TrackObjectKind.Trap, 0, 4)]), defaults with { Jump = false }, 0).Jump, "switch off");
});

Test("Hazards outside the lane, behind, or beyond reach are ignored", () =>
{
    var pilot = new Pilot();
    Assert(pilot.Decide(Snap(objects: [Obj(TrackObjectKind.Trap, 6, 10)]), defaults, 0).Turn == Turn.None, "out of lane");
    Assert(pilot.Decide(Snap(objects: [Obj(TrackObjectKind.Trap, 0, -5)]), defaults, 0).Turn == Turn.None, "behind");
    Assert(pilot.Decide(Snap(objects: [Obj(TrackObjectKind.Trap, 0, 60)]), defaults, 0).Turn == Turn.None, "too far");
    Assert(pilot.Decide(Snap(objects: [Obj(TrackObjectKind.Trap, 0, 10)]), defaults with { Dodge = false, Collect = false }, 0).Turn == Turn.None, "dodge off");
});

Test("Lead time widens the look-ahead: a trap just out of reach is dodged once lead is added", () =>
{
    var speed = 20f;
    var without = Pilot.Reach(speed, 0);
    var trap = Obj(TrackObjectKind.Trap, -1, without + 5);
    Assert(new Pilot().Decide(Snap(speed: speed, objects: [trap]), defaults, 0).Turn == Turn.None);
    Assert(new Pilot().Decide(Snap(speed: speed, objects: [trap]), defaults, .4f).Turn == Turn.Left);
});

Test("A pickup to the right is collected, unless a hazard sits on the way", () =>
{
    var coffer = Obj(TrackObjectKind.Pickup, -4, 14);
    Assert(new Pilot().Decide(Snap(objects: [coffer]), defaults, 0).Turn == Turn.Right);
    var trapOnTheWay = Obj(TrackObjectKind.Slow, -3, 30); // on the right, but outside our own lane
    var blocked = new Pilot().Decide(Snap(objects: [coffer, trapOnTheWay with { Position = new Vector3(-6, 0, 10) }]), defaults, 0);
    Assert(blocked.Turn == Turn.None, blocked.Reason);
    Assert(new Pilot().Decide(Snap(objects: [coffer]), defaults with { Collect = false }, 0).Turn == Turn.None);
});

Test("Dodging beats collecting", () =>
{
    var pilot = new Pilot();
    var command = pilot.Decide(Snap(objects: [Obj(TrackObjectKind.Pickup, -4, 14), Obj(TrackObjectKind.Monster, -1, 9)]), defaults, 0);
    Assert(command.Turn == Turn.Left, command.Reason);
});

Test("Items wait a moment after pickup; stamina items wait for low stamina", () =>
{
    var pilot = new Pilot();
    Assert(!pilot.Decide(Snap(now: 10, item: 3, kind: ItemKind.Speed, canUse: true), defaults, 0).UseItem, "too soon");
    Assert(pilot.Decide(Snap(now: 11.5, item: 3, kind: ItemKind.Speed, canUse: true), defaults, 0).UseItem);
    var cure = new Pilot();
    cure.Decide(Snap(now: 0, item: 5, kind: ItemKind.Stamina, canUse: true, stamina: .9f), defaults, 0);
    Assert(!cure.Decide(Snap(now: 5, item: 5, kind: ItemKind.Stamina, canUse: true, stamina: .9f), defaults, 0).UseItem, "stamina is full");
    Assert(!cure.Decide(Snap(now: 5.5, item: 5, kind: ItemKind.Stamina, canUse: true, stamina: .55f), defaults, 0).UseItem, "not low yet");
    Assert(cure.Decide(Snap(now: 6, item: 5, kind: ItemKind.Stamina, canUse: true, stamina: .4f), defaults, 0).UseItem);
    var full = new Pilot();
    full.Decide(Snap(now: 8, progress: .9f, item: 5, kind: ItemKind.Stamina, canUse: true, stamina: .95f), defaults, 0);
    Assert(!full.Decide(Snap(now: 9.5, progress: .9f, item: 5, kind: ItemKind.Stamina, canUse: true, stamina: .95f), defaults, 0).UseItem, "no room at the end");
    Assert(full.Decide(Snap(now: 10, progress: .9f, item: 5, kind: ItemKind.Stamina, canUse: true, stamina: .8f), defaults, 0).UseItem, "room at the end");
    Assert(!new Pilot().Decide(Snap(now: 99, item: 3, canUse: false), defaults, 0).UseItem, "game says no");
});

Test("Abilities: only active, unused and ready ones, after the start; retries are throttled", () =>
{
    // 22 Choco Silence (any time); 9 Esuna used already; 2 Dash marked passive by the sheet.
    RaceAbility[] abilities = [new(2, false, false, true), new(9, true, true, true), new(22, true, false, true)];
    Assert(new Pilot().Decide(Snap(progress: .02f, abilities: abilities), defaults, 0).UseAbility == 0, "too early");
    var pilot = new Pilot();
    Assert(pilot.Decide(Snap(progress: .3f, stamina: .5f, abilities: abilities), defaults, 0).UseAbility == 22);
    Assert(pilot.Decide(Snap(now: 11, progress: .3f, stamina: .5f, abilities: abilities), defaults, 0).UseAbility == 0, "retry throttled");
    Assert(new Pilot().Decide(Snap(progress: .3f, abilities: [new(28, false, false, true)]), defaults, 0).UseAbility == 0, "passive never");
});

Test("Choco Cure waits for a low bar (no healing wasted), or for the final stretch if there is room for it", () =>
{
    RaceAbility[] cure = [new(6, true, false, true)]; // Choco Cure III, 12 %
    Assert(new Pilot().Decide(Snap(progress: .3f, stamina: .94f, abilities: cure), defaults, 0).UseAbility == 0, "nearly full: the old bug");
    Assert(new Pilot().Decide(Snap(progress: .3f, stamina: .6f, abilities: cure), defaults, 0).UseAbility == 0, "not low yet");
    Assert(new Pilot().Decide(Snap(progress: .3f, stamina: .3f, abilities: cure), defaults, 0).UseAbility == 6, "low bar");
    Assert(new Pilot().Decide(Snap(progress: .9f, stamina: .8f, abilities: cure), defaults, 0).UseAbility == 6, "final stretch, room for 12 %");
    Assert(new Pilot().Decide(Snap(progress: .9f, stamina: .95f, abilities: cure), defaults, 0).UseAbility == 0, "no room even at the end");
    Assert(new Pilot().Decide(Snap(progress: .3f, stamina: .5f, abilities: cure), defaults with { CureAt = .5f }, 0).UseAbility == 6, "slider");
});

Test("Situational abilities wait for their moment: cleanses on the matching effect, Steal empty-handed, Super Sprint at the end", () =>
{
    RaceSnapshot With(float progress = .3f, uint statuses = 0, bool harmed = false, byte item = 0, params RaceAbility[] a) =>
        Snap(progress: progress, harmed: harmed, item: item, abilities: a) with { Statuses = statuses };
    RaceAbility A(uint id) => new(id, true, false, true);
    Assert(!Pilot.Worth(13, With(), defaults) && Pilot.Worth(13, With(statuses: 1u << Knowledge.Frenzied), defaults), "Calm on Frenzied");
    Assert(!Pilot.Worth(11, With(), defaults) && Pilot.Worth(11, With(statuses: 1u << Knowledge.Heavy), defaults), "Ease on Heavy");
    Assert(!Pilot.Worth(8, With(), defaults) && Pilot.Worth(8, With(harmed: true), defaults), "Esuna when harmed");
    Assert(Pilot.Worth(20, With(), defaults) && !Pilot.Worth(20, With(item: 3), defaults), "Steal empty-handed");
    Assert(!Pilot.Worth(58, With(), defaults) && Pilot.Worth(58, With(progress: .9f), defaults), "Super Sprint at the end");
    Assert(!Pilot.Worth(51, With(), defaults), "Paradigm Shift is left to the player");
    Assert(!Pilot.Worth(17, With(), defaults, pastFirstCoffer: false) && Pilot.Worth(17, With(), defaults, pastFirstCoffer: true), "Reflect after the first coffer");
    // The pilot works out "past the first coffer" itself.
    var pilot = new Pilot();
    pilot.Decide(Snap(objects: [new(TrackObjectKind.Pickup, new Vector3(0, 0, 10), Knowledge.SilverCoffer)]), defaults, 0);
    Assert(!pilot.PastFirstCoffer, "coffer still ahead");
    pilot.Decide(Snap(now: 11, z: 14, objects: [new(TrackObjectKind.Pickup, new Vector3(0, 0, 10), Knowledge.SilverCoffer)]), defaults, 0);
    Assert(pilot.PastFirstCoffer, "coffer behind");
    var holding = new Pilot(); holding.Decide(Snap(item: 3), defaults, 0);
    Assert(holding.PastFirstCoffer, "holding an item");
    Assert(new Pilot().Decide(With(.3f, 0, false, 0, A(13), A(22)), defaults, 0).UseAbility == 22, "skips the one not worth it yet");
});

Test("Lathered: the pilot lets go while the HUD shows it, coasts a moment, then sprints again; not in the final stretch", () =>
{
    var on = defaults with { AvoidLathered = true };
    var pilot = new Pilot();
    var fresh = Snap(now: 10, progress: .3f, stamina: .95f) with { Lathered = false };
    Assert(pilot.Decide(fresh, on, 0).Accelerate);
    var lathered = pilot.Decide(Snap(now: 11, progress: .3f, stamina: .9f) with { Lathered = true }, on, 0);
    Assert(!lathered.Accelerate && lathered.Reason.Contains("lathered"), lathered.Reason);
    Assert(!pilot.Decide(Snap(now: 11.5, progress: .3f, stamina: .9f) with { Lathered = false }, on, 0).Accelerate, "coasts a moment");
    Assert(pilot.Decide(Snap(now: 12.5, progress: .3f, stamina: .9f) with { Lathered = false }, on, 0).Accelerate, "back on the gas");
    Assert(pilot.Decide(Snap(now: 13, progress: .9f, stamina: .5f) with { Lathered = true }, on, 0).Accelerate, "final stretch spends it all");
    Assert(new Pilot().Decide(Snap(now: 13, progress: .3f, stamina: .9f) with { Lathered = true, Statuses = 1u << Knowledge.Tireless }, on, 0).Accelerate, "tireless");
    Assert(new Pilot().Decide(Snap(now: 13, progress: .3f, stamina: .9f) with { Lathered = true }, defaults, 0).Accelerate, "off by default (0.3.2)");
});

Test("Lathered without a readable HUD: stamina draining far faster than the calmest sprint means ease off", () =>
{
    var pilot = new Pilot();
    var now = 10.0; var stamina = 1f;
    RaceCommand Step(float drainPerSecond)
    {
        now += .1; stamina -= drainPerSecond * .1f;
        return pilot.Decide(Snap(now: now, progress: .3f, stamina: stamina), defaults with { AvoidLathered = true }, 0);
    }
    for (var i = 0; i < 30; i++) Assert(Step(.01f).Accelerate, "calm sprint " + i);
    var eased = false;
    for (var i = 0; i < 10 && !eased; i++) eased = !Step(.03f).Accelerate;
    Assert(eased && pilot.Lather.Easings == 1, "three times the calm drain");
});

Test("Lag compensation: a hit during a dodge raises the lead; clean dodges lower it slowly", () =>
{
    var pilot = new Pilot();
    var start = pilot.Lag.LeadMs;
    pilot.Decide(Snap(now: 1, objects: [Obj(TrackObjectKind.Trap, 0, 8)]), defaults, 0);
    pilot.Decide(Snap(now: 1.4, harmed: true, objects: [Obj(TrackObjectKind.Trap, 0, 8)], z: 7.5f), defaults, 0);
    Assert(pilot.Lag.LeadMs == start + LagCompensator.StepUp && pilot.Lag.Hits == 1, pilot.Lag.LeadMs.ToString());

    var lag = new LagCompensator();
    lag.Load(300);
    for (var i = 0; i < LagCompensator.CleanRun; i++) lag.OnCleanDodge();
    Assert(lag.LeadMs == 300 - LagCompensator.StepDown);
    lag.OnHarm(100); // no dodge in progress: not our fault, nothing changes
    Assert(lag.LeadMs == 300 - LagCompensator.StepDown);
    lag.Load(10_000);
    Assert(lag.LeadMs == LagCompensator.Max);
});

Test("A dodge that passes the hazard without a hit counts as clean", () =>
{
    var pilot = new Pilot();
    var trap = Obj(TrackObjectKind.Trap, 0, 8);
    pilot.Decide(Snap(now: 1, objects: [trap]), defaults, 0);
    pilot.Decide(Snap(now: 2, objects: [], z: 12), defaults, 0);
    Assert(pilot.Lag.CleanDodges == 1 && pilot.Lag.Hits == 0);
});

LoopInput Idle(double now, int rank = 10) => new(now, false, false, false, false, false, false, rank);

Test("The loop does nothing until Start, and Start is never implied", () =>
{
    var loop = new RaceLoop();
    Assert(loop.Next(Idle(0), new()) == LoopAction.None && !loop.Armed);
    Assert(loop.Next(new LoopInput(1, true, true, false, false, false, false, 10), new()) == LoopAction.None, "results while not armed");
});

Test("Queue: open the Duty Finder, join, accept the pop, close the results, queue again", () =>
{
    var loop = new RaceLoop();
    var s = new LoopSettings();
    loop.Start();
    Assert(loop.Next(Idle(0), s) == LoopAction.OpenDutyFinder);
    Assert(loop.Next(Idle(1) with { DutyFinderOpen = true, RaceTicked = true }, s) == LoopAction.None, "throttled");
    Assert(loop.Next(Idle(5) with { DutyFinderOpen = true, RaceTicked = true }, s) == LoopAction.Join);
    Assert(loop.Next(Idle(10) with { Queued = true, PopVisible = true }, s) == LoopAction.AcceptPop);
    Assert(loop.Next(new LoopInput(20, true, false, false, false, false, false, 10), s) == LoopAction.None, "racing");
    Assert(loop.Next(new LoopInput(80, true, true, false, false, false, false, 10), s) == LoopAction.None, "results just appeared");
    Assert(loop.Next(new LoopInput(84, true, true, false, false, false, false, 10), s) == LoopAction.CloseResults);
    Assert(loop.Next(Idle(90), s) == LoopAction.None && loop.RacesRun == 1, "waits after leaving the track");
    Assert(loop.Next(Idle(95), s) == LoopAction.OpenDutyFinder);
});

Test("Track objects without a name are known by id: coffers, boosts and stamina are pickups, traps stay traps", () =>
{
    foreach (var id in new uint[] { 2005024, 2005025, 2005038, 2005041 })
        Assert(Knowledge.Classify(id, "", false) == TrackObjectKind.Pickup, id.ToString());
    Assert(Knowledge.Classify(2005040, "", false) == TrackObjectKind.Trap);
    Assert(Knowledge.Classify(2005039, "", false) == TrackObjectKind.Slow);
    Assert(Knowledge.Classify(2009999, "", false) == null);
});

Test("Join is never pressed unless a chocobo race is ticked; after a few tries the loop waits for the player", () =>
{
    var loop = new RaceLoop();
    var s = new LoopSettings();
    loop.Start();
    var open = Idle(0) with { DutyFinderOpen = true };
    for (var i = 0; i < RaceLoop.SelectTries; i++)
        Assert(loop.Next(open with { Now = i * 4 }, s) == LoopAction.OpenDutyFinder, "try " + i);
    for (var t = RaceLoop.SelectTries * 4; t < 40; t += 4)
        Assert(loop.Next(open with { Now = t }, s) == LoopAction.None, $"waits at {t}");
    Assert(loop.WaitingForSelection, "says it is waiting");
    Assert(loop.Next(open with { Now = 44, RaceTicked = true }, s) == LoopAction.Join && !loop.WaitingForSelection, "player ticked a race");
});

Test("The loop stops at the rank target, the race limit, or after one race when repeat is off", () =>
{
    var loop = new RaceLoop();
    loop.Start();
    Assert(loop.Next(Idle(0, rank: 40), new()) == LoopAction.Stop && !loop.Armed && loop.StopReason.Length > 0);
    loop.Start();
    Assert(loop.Next(Idle(0, rank: 40), new() { RankTarget = 0 }) == LoopAction.OpenDutyFinder, "no target");

    var once = new RaceLoop();
    once.Start();
    once.Next(new LoopInput(0, true, false, false, false, false, false, 1), new() { Repeat = false });
    Assert(once.Next(Idle(30, rank: 1), new() { Repeat = false }) == LoopAction.Stop);

    var limited = new RaceLoop();
    limited.Start();
    for (var i = 0; i < 2; i++)
    {
        limited.Next(new LoopInput(i * 100, true, false, false, false, false, false, 1), new() { MaxRaces = 2 });
        limited.Next(Idle(i * 100 + 50, rank: 1), new() { MaxRaces = 2 });
    }
    Assert(!limited.Armed && limited.RacesRun == 2);
});

Test("While busy or queued without a pop, the loop waits", () =>
{
    var loop = new RaceLoop();
    loop.Start();
    Assert(loop.Next(Idle(0) with { Busy = true }, new()) == LoopAction.None);
    Assert(loop.Next(Idle(10) with { Queued = true }, new()) == LoopAction.None);
});

Test("Drive-only mode never touches the Duty Finder but still closes results and stops at the rank target", () =>
{
    var loop = new RaceLoop();
    var s = new LoopSettings { Queue = false };
    loop.Start();
    Assert(loop.Next(Idle(0), s) == LoopAction.None && loop.Next(Idle(50) with { Queued = true, PopVisible = true }, s) == LoopAction.None);
    Assert(loop.Next(new LoopInput(60, true, true, false, false, false, false, 10), s) == LoopAction.None);
    Assert(loop.Next(new LoopInput(64, true, true, false, false, false, false, 10), s) == LoopAction.CloseResults);
    Assert(loop.Next(Idle(70, rank: 40), s) == LoopAction.Stop);
});

Test("Track objects: known ids, then English names; unknown objects stay unclassified", () =>
{
    Assert(Knowledge.Classify(Knowledge.RedTrap, "", false) == TrackObjectKind.Trap);
    Assert(Knowledge.Classify(Knowledge.PurpleSlow, "", false) == TrackObjectKind.Slow);
    Assert(Knowledge.Classify(3596, "", true) == TrackObjectKind.Monster);
    Assert(Knowledge.Classify(Knowledge.Racer, "", true) == TrackObjectKind.Racer);
    Assert(Knowledge.Classify(1, "Treasure Coffer", false) == TrackObjectKind.Pickup);
    Assert(Knowledge.Classify(1, "racing chocobo", true) == null);
    Assert(Knowledge.Classify(1, "", false) == null);
    Assert(Knowledge.ClassifyItem("Choco Cure") == ItemKind.Stamina && Knowledge.ClassifyItem("Choco Dash") == ItemKind.Speed
        && Knowledge.ClassifyItem("Choco Meteor") == ItemKind.Attack && Knowledge.ClassifyItem("Choco Reflect") == ItemKind.Shield
        && Knowledge.ClassifyItem("Mystery") == ItemKind.Unknown);
});

var failed = 0;
foreach (var (name, run) in tests)
{
    try { run(); Console.WriteLine("PASS " + name); }
    catch (Exception ex) { failed++; Console.WriteLine("FAIL " + name + ": " + ex.Message); }
}
var audited = false;
if (args.Length >= 3)
{
    try
    {
        PrivacyAudit.LocalizationCoverage(args[0], args[1]);
        PrivacyAudit.Source(args[1]);
        PrivacyAudit.Binary(args[2]);
        Console.WriteLine("PASS privacy audit and localization coverage");
        audited = true;
    }
    catch (Exception ex) { failed++; Console.WriteLine("FAIL audit: " + ex.Message); }
}
Console.WriteLine($"{tests.Count - failed + (audited ? 1 : 0)} passed, {failed} failed");
return failed == 0 ? 0 : 1;
