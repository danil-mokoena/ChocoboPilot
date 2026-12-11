using ChocoboPilot.Core;
using Dalamud.Game;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using FFXIVClientStructs.FFXIV.Client.System.Input;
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
    private delegate byte InputQueryDelegate(InputData* input, int inputId);
    private delegate int AxisQueryDelegate(InputData* input, int axis);
    private readonly Hook<HandleInputDelegate>? inputHook;
    private readonly Hook<InputQueryDelegate>? downHook, heldHook, pressedHook, downNoModHook;
    private readonly Hook<AxisQueryDelegate>? axisHook;

    // Movement InputIds (FFXIVClientStructs InputId): forward, back, left, right, strafe left, strafe right, jump.
    private const int MoveFore = 321, MoveBack = 322, MoveLeft = 323, MoveRight = 324, StrafeLeft = 325, StrafeRight = 326, Jump = 348, PadJump = 526;
    private static readonly int[] Steered = [MoveFore, MoveBack, MoveLeft, MoveRight, StrafeLeft, StrafeRight, Jump, PadJump];
    // True only while the game runs the race's own input step; the key answers are changed only then.
    private bool inRaceInput;
    // What the pilot held during the previous race input step: "pressed" means held now and not then.
    private readonly Dictionary<int, bool> heldBefore = [];
    private readonly Dictionary<string, int> asked = [];
    public IReadOnlyDictionary<string, int> AskedInRace => asked;
    private readonly Dictionary<byte, (string Name, ItemKind Kind)> items = [];
    private readonly Dictionary<uint, (string Name, bool Active)> abilities = [];
    private readonly Dictionary<(uint, bool), TrackObjectKind?> objectKinds = [];
    private readonly Dictionary<uint, string> objectNames = [];
    private uint harmfulStatusMask;
    private Vector3? lastPosition;
    private double lastPositionAt;
    private float speed, heading;

    // What the hook writes into the director each frame while the pilot drives. Null = the player drives.
    public RaceCommand? Control
    {
        get => control;
        set { control = value; TrackJumpEdge(value); }
    }
    private RaceCommand? control;
    public string? HookError { get; }
    public bool HookActive => inputHook?.IsEnabled == true;
    public int HookCalls { get; private set; }

    public RaceGame()
    {
        LoadSheets();
        try
        {
            // The race's input step asks the game's input system "is forward / left / right held?". While the pilot
            // drives, those answers come from the pilot, and only inside that step: the rest of the game keeps
            // reading the real keyboard. No keys are simulated and nothing is sent to the window.
            inputHook = Services.Interop.HookFromAddress<HandleInputDelegate>((nint)RaceChocoboDirector.Addresses.HandleInput.Value, OnHandleInput);
            downHook = Services.Interop.HookFromAddress<InputQueryDelegate>((nint)InputData.Addresses.IsInputIdDown.Value, (i, id) => Answer(downHook!, i, id, "down"));
            heldHook = Services.Interop.HookFromAddress<InputQueryDelegate>((nint)InputData.Addresses.IsInputIdHeld.Value, (i, id) => Answer(heldHook!, i, id, "held"));
            pressedHook = Services.Interop.HookFromAddress<InputQueryDelegate>((nint)InputData.Addresses.IsInputIdPressed.Value, (i, id) => Answer(pressedHook!, i, id, "pressed"));
            downNoModHook = Services.Interop.HookFromAddress<InputQueryDelegate>((nint)InputData.Addresses.IsInputIdDownIgnoreGamepadModifier.Value, (i, id) => Answer(downNoModHook!, i, id, "down*"));
            axisHook = Services.Interop.HookFromAddress<AxisQueryDelegate>((nint)InputData.Addresses.GetAxisInput.Value, OnAxis);
            downHook.Enable(); heldHook.Enable(); pressedHook.Enable(); downNoModHook.Enable(); axisHook.Enable();
            inputHook.Enable();
        }
        catch (Exception ex) { HookError = ex.Message; Services.Log.Error(ex, "ChocoboPilot could not hook the race input"); }
    }

    private void OnHandleInput(RaceChocoboDirector* director)
    {
        HookCalls++;
        inRaceInput = true;
        try { inputHook!.Original(director); }
        finally
        {
            inRaceInput = false;
            foreach (var id in Steered) heldBefore[id] = Wanted(id) == true;
        }
    }

    // In the race, answering "left" to the race's input step turned the chocobo right and the other way round
    // (seen in game through 0.3.2: the rider went for purple panels and round the blue ones, and into a red
    // panel on the side it meant to leave). So the race keys are answered crosswise. SwapTurnKeys (a setting,
    // off by default) goes back to the straight answer, in case a game setting makes it differ for someone.
    public bool SwapTurnKeys { get; set; }

    // What the pilot holds for one movement input, or null to leave the player's real key alone.
    private bool? Wanted(int inputId)
    {
        var c = Control;
        if (c == null) return null;
        var leftKey = SwapTurnKeys ? Turn.Left : Turn.Right;
        var rightKey = SwapTurnKeys ? Turn.Right : Turn.Left;
        return inputId switch
        {
            MoveFore => c.Accelerate,
            MoveBack => false,
            Jump or PadJump => c.Jump,
            MoveLeft or StrafeLeft => c.Turn == leftKey,
            MoveRight or StrafeRight => c.Turn == rightKey,
            _ => null,
        };
    }

    // Jump is not read in the race's input step (the pilot never jumped through 0.3.2): the game's own movement
    // code reads it, outside that step. So while the pilot drives on a track, the jump keys alone are answered
    // there too; every other key, and every key off the track, stays the real keyboard's. "Pressed" is true on
    // the frame the pilot starts a jump and the next one.
    private uint jumpFrame;
    private bool jumpWas;

    private void TrackJumpEdge(RaceCommand? c)
    {
        var jumping = c?.Jump == true;
        if (jumping && !jumpWas) jumpFrame = Frame();
        jumpWas = jumping;
    }

    private static uint Frame()
    {
        var fw = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
        return fw == null ? 0 : fw->FrameCounter;
    }

    private byte AnswerJumpOutside(Hook<InputQueryDelegate> hook, InputData* input, int inputId, string kind)
    {
        var c = Control;
        if (c == null || (inputId != Jump && inputId != PadJump) || !InRace) return hook.Original(input, inputId);
        var key = "outside " + kind + " " + inputId;
        asked[key] = asked.GetValueOrDefault(key) + 1;
        if (!c.Jump) return hook.Original(input, inputId);
        return (byte)(kind != "pressed" || Frame() - jumpFrame <= 1 ? 1 : 0);
    }

    private byte Answer(Hook<InputQueryDelegate> hook, InputData* input, int inputId, string kind)
    {
        if (!inRaceInput)
        {
            try { return AnswerJumpOutside(hook, input, inputId, kind); }
            catch (Exception ex) { Services.Log.Error(ex, "ChocoboPilot jump failed"); return hook.Original(input, inputId); }
        }
        try
        {
            var key = kind + " " + inputId;
            asked[key] = asked.GetValueOrDefault(key) + 1;
            if (Wanted(inputId) is not { } held) return hook.Original(input, inputId);
            return (byte)((kind == "pressed" ? held && !heldBefore.GetValueOrDefault(inputId) : held) ? 1 : 0);
        }
        catch (Exception ex) { Services.Log.Error(ex, "ChocoboPilot steering failed"); Control = null; return hook.Original(input, inputId); }
    }

    // Axis reads are only counted (shown in Diagnostics), never changed.
    private int OnAxis(InputData* input, int axis)
    {
        var value = axisHook!.Original(input, axis);
        if (inRaceInput) { var key = "axis " + axis; asked[key] = asked.GetValueOrDefault(key) + 1; }
        return value;
    }

    public void Dispose()
    {
        Control = null;
        foreach (var hook in new IDalamudHook?[] { axisHook, downNoModHook, pressedHook, heldHook, downHook, inputHook }) hook?.Dispose();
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
            held != 0 && d->State == RaceChocoboDirector.RaceState.Racing, list, Objects(position), (me->StatusFlags & harmfulStatusMask) != 0,
            me->StatusFlags, LatheredOnHud());
    }

    // The race HUD (_RaceChocoboParameter) shows a "Lathered" mark. It is looked for two ways: a visible text
    // node with the game's own "Lathered" text, or a visible image whose texture path contains 180043 (the
    // part players report for it). Until one of them has been seen this session the answer is "unknown", so
    // the pilot falls back to watching how fast stamina drains.
    private bool latherMarkSeen;
    private string? latheredText;
    public string LatherMarkSource { get; private set; } = "none yet";

    public bool? LatheredOnHud()
    {
        var addon = (AtkUnitBase*)Services.GameGui.GetAddonByName("_RaceChocoboParameter").Address;
        if (addon == null || !addon->IsVisible) return null;
        latheredText ??= Services.Data.GetExcelSheet<Addon>().GetRowOrDefault(9136)?.Text.ExtractText() ?? "Lathered";
        try
        {
            foreach (var (address, text, texture) in HudNodeList(addon))
            {
                var node = (AtkResNode*)address;
                if (!Shown(node)) continue;
                var byText = text != null && text.Equals(latheredText, StringComparison.OrdinalIgnoreCase);
                var byImage = texture != null && texture.Contains("180043", StringComparison.Ordinal);
                if (!byText && !byImage) continue;
                latherMarkSeen = true;
                LatherMarkSource = byText ? "text node " + node->NodeId : "image node " + node->NodeId;
                return true;
            }
        }
        catch (Exception ex) { Services.Log.Debug(ex, "ChocoboPilot could not read the race HUD"); return null; }
        return latherMarkSeen ? false : null;
    }

    public static bool Shown(AtkResNode* node)
    {
        for (var n = node; n != null; n = n->ParentNode)
            if (!n->IsVisible()) return false;
        return true;
    }

    // Every node of the HUD with its text (text nodes) or texture path (image nodes).
    public static List<(nint Node, string? Text, string? Texture)> HudNodeList(AtkUnitBase* addon)
    {
        var found = new List<(nint, string?, string?)>();
        var uld = addon->UldManager;
        if (uld.NodeList == null) return found;
        for (var i = 0; i < uld.NodeListCount; i++)
        {
            var node = uld.NodeList[i];
            if (node == null) continue;
            string? text = null, texture = null;
            if (node->Type == NodeType.Text) text = node->GetAsAtkTextNode()->NodeText.ToString();
            else if (node->Type == NodeType.Image) texture = TexturePath(node->GetAsAtkImageNode());
            found.Add(((nint)node, text, texture));
        }
        return found;
    }

    private static string? TexturePath(AtkImageNode* image)
    {
        if (image == null || image->PartsList == null || image->PartId >= image->PartsList->PartCount) return null;
        var asset = image->PartsList->Parts[image->PartId].UldAsset;
        if (asset == null) return null;
        var resource = asset->AtkTexture.Resource;
        if (resource == null || resource->TexFileResourceHandle == null) return null;
        return resource->TexFileResourceHandle->ResourceHandle.FileName.ToString();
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
