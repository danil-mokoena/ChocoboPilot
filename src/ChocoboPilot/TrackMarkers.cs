using ChocoboPilot.Core;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using System.Numerics;

namespace ChocoboPilot;

// Rings on the track while racing: red traps, purple slow zones, orange monsters, gold coffers.
// The one the pilot is reacting to gets a thicker, pulsing ring.
internal sealed class TrackMarkers(Configuration config, RaceService race)
{
    public static readonly Vector4 TrapRed = new(.95f, .32f, .30f, 1);
    public static readonly Vector4 SlowPurple = new(.72f, .45f, .98f, 1);
    public static readonly Vector4 MonsterOrange = new(.98f, .62f, .25f, 1);
    public static readonly Vector4 PickupGold = new(.98f, .84f, .40f, 1);
    public static readonly Vector4 RacerGrey = new(.75f, .78f, .82f, .6f);

    public static Vector4 ColorOf(TrackObjectKind kind) => kind switch
    {
        TrackObjectKind.Trap => TrapRed,
        TrackObjectKind.Slow => SlowPurple,
        TrackObjectKind.Monster => MonsterOrange,
        TrackObjectKind.Pickup => PickupGold,
        _ => RacerGrey,
    };

    public void Draw()
    {
        if (!config.ShowMarkers || race.Snapshot is not { } s) return;
        var draw = ImGui.GetBackgroundDrawList();
        var scale = ImGuiHelpers.GlobalScale;
        var pulse = .5f + .5f * MathF.Sin((float)race.Now * 8);
        var reason = race.Command.Reason;
        foreach (var o in s.Objects)
        {
            if (o.Kind == TrackObjectKind.Racer) continue;
            var (ahead, _) = Geometry.Local(s.Position, s.Heading, o.Position);
            if (ahead < -3 || ahead > 45) continue;
            if (!Services.GameGui.WorldToScreen(o.Position, out var screen)) continue;
            var color = ColorOf(o.Kind);
            var near = Math.Clamp(1 - ahead / 45, .35f, 1);
            var radius = (8 + 10 * near) * scale;
            var active = race.Armed && ahead > 0 && ahead < Pilot.Reach(s.Speed, race.LeadSeconds) && reason.Contains(o.Kind.ToString());
            draw.AddCircleFilled(screen, radius, ImGui.ColorConvertFloat4ToU32(color with { W = .18f }));
            draw.AddCircle(screen, radius + (active ? 3 * pulse * scale : 0), ImGui.ColorConvertFloat4ToU32(color), 0, (active ? 3.5f : 2f) * scale);
        }
    }
}
