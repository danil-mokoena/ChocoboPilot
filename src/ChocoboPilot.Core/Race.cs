using System.Numerics;

namespace ChocoboPilot.Core;

// What lies on the track. Traps, slow zones and monsters are avoided; pickups (coffers, boosts,
// stamina) are approached; other racers are only drawn.
public enum TrackObjectKind { Trap, Slow, Monster, Pickup, Racer }

public sealed record TrackObject(TrackObjectKind Kind, Vector3 Position, uint DataId)
{
    public bool IsHazard => Kind is TrackObjectKind.Trap or TrackObjectKind.Slow or TrackObjectKind.Monster;
}

// What a held race item is good for, worked out from its (English) name in the client data.
public enum ItemKind { Unknown, Stamina, Speed, Attack, Shield }

// When an active race ability pays off. Passive ones are never used by hand.
public enum AbilityRole { Passive, Dash, Cure, Esuna, Ease, Calm, Steal, Reflect, ParadigmShift, SuperSprint, Anytime }

public sealed record RaceAbility(uint Id, bool Active, bool Used, bool Ready);

// One frame of race state, read from the game. Times are monotonic seconds.
public sealed record RaceSnapshot(
    double Now,
    float Progress,
    float Stamina,
    Vector3 Position,
    float Heading,
    float Speed,
    byte HeldItem,
    ItemKind HeldItemKind,
    bool CanUseItem,
    IReadOnlyList<RaceAbility> Abilities,
    IReadOnlyList<TrackObject> Objects,
    bool Harmed,
    // Bit N = ChocoboRaceStatus row N (see Knowledge).
    uint Statuses = 0,
    // The race HUD's "Lathered" mark: true/false when the HUD could be read, null when it could not.
    bool? Lathered = null)
{
    public bool Has(int status) => (Statuses & (1u << status)) != 0;
}

// One finished race, kept locally for the history card.
public sealed record RaceRecord(DateTime FinishedUtc, string Track, int Place, int Racers, int ExpGained, int LeadMs);

public enum Turn { None, Left, Right }

// What the pilot wants this frame. UseAbility is a ChocoboRaceAbility row id (0 = none).
public sealed record RaceCommand(bool Accelerate, Turn Turn, bool UseItem, uint UseAbility, string Reason, bool Jump = false)
{
    public static readonly RaceCommand Idle = new(false, Turn.None, false, 0, "");
}

public static class Geometry
{
    // The game's rotation: 0 faces +Z (south) and grows towards +X (east), on the X/Z ground plane.
    public static Vector2 Forward(float heading) => new(MathF.Sin(heading), MathF.Cos(heading));

    // The rider's right hand: facing south (+Z) it points west (-X); facing east (+X) it points south (+Z).
    public static Vector2 Right(float heading) => new(-MathF.Cos(heading), MathF.Sin(heading));

    // Where a point lies seen from the rider: metres ahead (negative = behind) and to the side (positive = right).
    public static (float Ahead, float Side) Local(Vector3 from, float heading, Vector3 to)
    {
        var d = new Vector2(to.X - from.X, to.Z - from.Z);
        return (Vector2.Dot(d, Forward(heading)), Vector2.Dot(d, Right(heading)));
    }

    public static Vector3 Project(Vector3 from, float heading, float distance)
    {
        var f = Forward(heading) * distance;
        return from + new Vector3(f.X, 0, f.Y);
    }

    // Heading of a movement on the ground plane, in the game's rotation convention.
    public static float HeadingOf(Vector3 delta) => MathF.Atan2(delta.X, delta.Z);
}
