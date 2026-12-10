using ChocoboPilot.Core;
using Dalamud.Game;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using System.Numerics;

namespace ChocoboPilot;

// Everything that touches the game: reading the race director, steering through the director's own input
// handler, using items and abilities, and the Duty Finder. No simulated keyboard, no window messages.
internal sealed unsafe partial class RaceGame : IDisposable
{
    public const float ObjectRange = 60;
    private delegate void HandleInputDelegate(RaceChocoboDirector* director);
    private readonly Hook<HandleInputDelegate>? inputHook;
    private readonly Dictionary<byte, (string Name, ItemKind Kind)> items = [];
    private readonly Dictionary<uint, (string Name, bool Active)> abilities = [];
    private readonly Dictionary<(uint, bool), TrackObjectKind?> objectKinds = [];
    private readonly Dictionary<uint, string> objectNames = [];
    private uint harmfulStatusMask;
    private Vector3? lastPosition;
    private double lastPositionAt;
    private float speed, heading;

    // What the hook writes into the director each frame while the pilot drives. Null = the player drives.
    public RaceCommand? Control { get; set; }
    public string? HookError { get; }
    public bool HookActive => inputHook?.IsEnabled == true;
    public int HookCalls { get; private set; }

    public RaceGame()
    {
        LoadSheets();
        try
        {
            inputHook = Services.Interop.HookFromAddress<HandleInputDelegate>((nint)RaceChocoboDirector.Addresses.HandleInput.Value, OnHandleInput);
            inputHook.Enable();
        }
        catch (Exception ex) { HookError = ex.Message; Services.Log.Error(ex, "ChocoboPilot could not hook the race input handler"); }
    }

    // Runs inside the game's own race input step: let it read the player's keys, then overwrite the
    // resulting intent with the pilot's. Turning the pilot off hands control straight back.
    private void OnHandleInput(RaceChocoboDirector* director)
    {
        inputHook!.Original(director);
        HookCalls++;
        var command = Control;
        if (command == null || director == null) return;
        try
        {
            director->IsAccelerating = command.Accelerate;
            director->IsDecelerating = false;
            director->IsTurningLeft = command.Turn == Turn.Left;
            director->IsTurningRight = command.Turn == Turn.Right;
        }
        catch (Exception ex) { Services.Log.Error(ex, "ChocoboPilot steering failed"); Control = null; }
    }

    public void Dispose()
    {
        Control = null;
        inputHook?.Dispose();
    }

    private void LoadSheets()
    {
        foreach (var row in Services.Data.GetExcelSheet<ChocoboRaceItem>(ClientLanguage.English))
            if (row.RowId is > 0 and < 256) items[(byte)row.RowId] = ("", Knowledge.ClassifyItem(row.Name.ExtractText()));
        foreach (var row in Services.Data.GetExcelSheet<ChocoboRaceItem>())
            if (items.TryGetValue((byte)row.RowId, out var known)) items[(byte)row.RowId] = (row.Name.ExtractText(), known.Kind);
        foreach (var row in Services.Data.GetExcelSheet<ChocoboRaceAbility>())
            abilities[row.RowId] = (row.Name.ExtractText(), row.ChocoboRaceAbilityType.ValueNullable?.IsActive == true);
        // A race status counts as harm when the game files its status as detrimental (category 2).
        foreach (var row in Services.Data.GetExcelSheet<ChocoboRaceStatus>())
            if (row.RowId < 32 && row.Status.ValueNullable?.StatusCategory == 2) harmfulStatusMask |= 1u << (int)row.RowId;
    }

    public string ItemName(byte id) => items.TryGetValue(id, out var item) ? item.Name : "";
    public ItemKind ItemKindOf(byte id) => items.TryGetValue(id, out var item) ? item.Kind : ItemKind.Unknown;
    public string AbilityName(uint id) => abilities.TryGetValue(id, out var ability) ? ability.Name : id.ToString();

    public static bool InRace => Services.Conditions[ConditionFlag.ChocoboRacing];

    public static RaceChocoboDirector* Director()
    {
        if (!InRace) return null;
        var manager = RaceChocoboManager.Instance();
        return manager == null ? null : manager->GetDirector();
    }

    private static RaceChocoboDirector.Racer* Local(RaceChocoboDirector* d)
    {
        if (d == null || !d->RacersLoaded) return null;
        int index = d->LocalRacerIndex;
        if (index < 0 || index >= d->RacerCount || index >= d->Racers.Length) return null;
        fixed (RaceChocoboDirector.Racer* racers = d->Racers) return racers + index;
    }

    public static RaceChocoboDirector.RaceState State
    {
        get { var d = Director(); return d == null ? RaceChocoboDirector.RaceState.None : d->State; }
    }

    // One frame of race state for the pilot. Null when not on a track or the racers are not loaded yet.
    public RaceSnapshot? Read(double now)
    {
        var d = Director();
        var me = Local(d);
        var player = Services.Objects.LocalPlayer;
        if (me == null || player == null) { lastPosition = null; return null; }
        var position = player.Position;
        if (lastPosition is { } previous && now > lastPositionAt)
        {
            var delta = position - previous;
            var dt = (float)(now - lastPositionAt);
            if (dt > .01f)
            {
                var flat = new Vector3(delta.X, 0, delta.Z);
                speed = flat.Length() / dt;
                heading = flat.Length() > .05f ? Geometry.HeadingOf(flat) : player.Rotation;
                lastPosition = position; lastPositionAt = now;
            }
        }
        else { lastPosition = position; lastPositionAt = now; heading = player.Rotation; speed = 0; }

        var held = d->HeldItem;
        var list = new List<RaceAbility>(3);
        for (var i = 0; i < d->Abilities.Length; i++)
        {
            uint id = d->Abilities[i];
            if (id == 0) continue;
            var used = d->AbilityUsed[i];
            list.Add(new(id, abilities.TryGetValue(id, out var a) && a.Active, used, !used));
        }
        return new RaceSnapshot(now, d->Progress, me->Stamina, position, heading, speed, held, ItemKindOf(held),
            held != 0 && d->State == RaceChocoboDirector.RaceState.Racing, list, Objects(position), (me->StatusFlags & harmfulStatusMask) != 0);
    }

    public List<TrackObject> Objects(Vector3 around)
    {
        var found = new List<TrackObject>();
        var self = Services.Objects.LocalPlayer?.Address ?? 0;
        foreach (var o in Services.Objects)
        {
            if (o.Address == 0 || o.Address == self || o.ObjectKind is not (ObjectKind.EventObj or ObjectKind.BattleNpc)) continue;
            if (Vector3.Distance(o.Position, around) > ObjectRange) continue;
            var kind = KindOf(o);
            if (kind != null) found.Add(new(kind.Value, o.Position, o.BaseId));
        }
        return found;
    }

    public TrackObjectKind? KindOf(IGameObject o)
    {
        var battle = o.ObjectKind == ObjectKind.BattleNpc;
        if (objectKinds.TryGetValue((o.BaseId, battle), out var cached)) return cached;
        var name = EnglishName(o);
        var kind = Knowledge.Classify(o.BaseId, name, battle);
        objectKinds[(o.BaseId, battle)] = kind;
        return kind;
    }

    public string EnglishName(IGameObject o)
    {
        var battle = o.ObjectKind == ObjectKind.BattleNpc;
        var nameId = battle && o is IBattleNpc npc ? npc.NameId : o.BaseId;
        var key = (battle ? 1u << 31 : 0) | nameId;
        if (objectNames.TryGetValue(key, out var name)) return name;
        name = battle
            ? Services.Data.GetExcelSheet<BNpcName>(ClientLanguage.English).GetRowOrDefault(nameId)?.Singular.ExtractText() ?? ""
            : Services.Data.GetExcelSheet<EObjName>(ClientLanguage.English).GetRowOrDefault(nameId)?.Singular.ExtractText() ?? "";
        objectNames[key] = name;
        return name;
    }

    // Item and ability use go through the director, after the game's own "can I?" check.
    public bool UseItem()
    {
        var d = Director();
        if (d == null || d->HeldItem == 0 || !d->CanUseItem()) return false;
        d->UseItem(d->HeldItem);
        return true;
    }

    public bool UseAbility(uint id)
    {
        var d = Director();
        if (d == null || id == 0 || !d->CanUseAbility(id)) return false;
        d->UseAbility(id);
        return true;
    }

    public (int Place, int Racers) Placing()
    {
        var d = Director();
        var me = Local(d);
        return me == null ? (0, 0) : (me->CurrentPlace + 1, d->RacerCount);
    }

    public string TrackName()
    {
        var d = Director();
        if (d == null) return "";
        var race = Services.Data.GetExcelSheet<ChocoboRace>().GetRowOrDefault(d->ChocoboRaceId);
        return race?.ChocoboRaceTerritory.ValueNullable?.Name.ValueNullable?.Text.ExtractText() ?? "";
    }
}
