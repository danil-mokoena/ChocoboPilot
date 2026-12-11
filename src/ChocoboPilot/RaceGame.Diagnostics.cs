using ChocoboPilot.Core;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.GoldSaucer;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System.Globalization;
using System.Numerics;
using System.Text;

namespace ChocoboPilot;

internal sealed unsafe partial class RaceGame
{
    // Plain-text report for the Diagnostics page: what is read from the game, nothing personal.
    public string Report(RaceService race)
    {
        var inv = CultureInfo.InvariantCulture;
        var s = new StringBuilder();
        s.AppendLine($"ChocoboPilot · client {Services.Client.ClientLanguage} · territory {Services.Client.TerritoryType}");
        s.AppendLine($"Hook: {(HookActive ? "active" : "inactive")}{(HookError != null ? " · error: " + HookError : "")} · calls {HookCalls}");
        s.AppendLine($"Race input asks: {(AskedInRace.Count == 0 ? "nothing yet" : string.Join(", ", AskedInRace.OrderBy(a => a.Key).Select(a => $"{a.Key}×{a.Value}")))}");
        s.AppendLine($"Session: armed {race.Armed} · races {race.RacesRun} · last action {race.LastActionText} · busy: {Busy() ?? "no"}");
        s.AppendLine($"Conditions: racing {InRace} · queued {Queued} · duty finder {DutyFinderOpen} · pop {PopVisible} · results {ResultsVisible}");
        var cf = FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentContentsFinder.Instance();
        if (cf != null) s.AppendLine($"Duty Finder: ticked [{string.Join(", ", Ticked().Select(t => $"{t.ContentType} {t.Id}"))}] · race ticked {RaceTicked()} · shown {cf->SelectedDuty.ContentType} {cf->SelectedDuty.Id} · roulette selected {cf->HasRouletteSelected}");
        s.AppendLine($"Last queue step: {(LastQueueStep.Length == 0 ? "none" : LastQueueStep)}");
        s.AppendLine($"Races offered: {string.Join(", ", Duties.Select(d => $"{d.Id} {d.Name}{(d.Random ? " (default)" : "")}"))}");
        s.AppendLine($"Lead: {(int)(race.LeadSeconds * 1000)} ms (learned {race.Lag.LeadMs}, hits {race.Lag.Hits}, clean {race.Lag.CleanDodges})");
        if (Chocobo() is { } c) s.AppendLine($"Chocobo: rank {c.Rank} · exp {c.Experience}/{c.ExperienceMax} · sessions {c.Sessions}");
        else s.AppendLine("Chocobo: not loaded");

        var d = Director();
        if (d != null)
        {
            s.AppendLine($"Director: state {d->State} · timer {d->StateTimer.ToString("0.0", inv)} · race {d->ChocoboRaceId} ({TrackName()}) · progress {d->Progress.ToString("0.000", inv)} · tutorial {d->IsTutorial}");
            s.AppendLine($"  intent: accel {d->IsAccelerating} · left {d->IsTurningLeft} · right {d->IsTurningRight} · decel {d->IsDecelerating}");
            s.AppendLine($"  held item {d->HeldItem} ({ItemName(d->HeldItem)}, {ItemKindOf(d->HeldItem)}) · reel index {d->ItemReelIndex}");
            for (var i = 0; i < d->Abilities.Length; i++)
                if (d->Abilities[i] != 0) s.AppendLine($"  ability {d->Abilities[i]} ({AbilityName(d->Abilities[i])}) used {d->AbilityUsed[i]}");
            for (var i = 0; i < Math.Min((int)d->RacerCount, d->Racers.Length); i++)
            {
                var r = d->Racers[i];
                s.AppendLine($"  racer {i}{(i == d->LocalRacerIndex ? " (you)" : "")}: place {r.CurrentPlace + 1} · stamina {r.Stamina.ToString("0.00", inv)} · status {r.StatusFlags:X8} · accel {r.IsAccelerating} · turn {r.Turn} · finished {r.HasFinished}");
            }
        }
        else s.AppendLine("Director: none (not on a track)");

        if (race.Snapshot is { } snap)
        {
            s.AppendLine($"Pilot: speed {snap.Speed.ToString("0.0", inv)} y/s · heading {snap.Heading.ToString("0.00", inv)} · harmed {snap.Harmed} · decision: {race.Command.Reason}");
            var tc = race.TurnCheck;
            s.AppendLine($"Turn keys: answered {(SwapTurnKeys ? "straight (setting)" : "crosswise (default since 0.3.3)")} · chocobo turned the way the pilot meant {tc.Agree}× · the other way {tc.Disagree}×{(tc.LooksSwapped ? " · looks swapped (hint only; curves add noise)" : "")}");
            var jumpAsks = string.Join(", ", asked.Where(a => a.Key.StartsWith("outside")).Select(a => $"{a.Key}×{a.Value}"));
            s.AppendLine($"Jump: answered outside the race step: {(jumpAsks.Length > 0 ? jumpAsks : "not asked yet")}");
            var w = race.Lather;
            s.AppendLine($"Lathered: HUD {snap.Lathered?.ToString() ?? "unknown"} (mark: {LatherMarkSource}) · drain {w.Rate?.ToString("0.0000", inv) ?? "-"}/s · calmest {w.CalmestRate?.ToString("0.0000", inv) ?? "-"}/s · eased off {w.Easings}×");
        }
        var hud = (AtkUnitBase*)Services.GameGui.GetAddonByName("_RaceChocoboParameter").Address;
        if (hud != null)
        {
            s.AppendLine($"Race HUD nodes (visible {hud->IsVisible}):");
            foreach (var (address, text, texture) in HudNodeList(hud).Where(n => n.Text != null || n.Texture != null).Take(40))
            {
                var node = (AtkResNode*)address;
                s.AppendLine($"  {node->NodeId} {node->Type} shown {Shown(node)}: {text ?? texture}");
            }
        }

        var player = Services.Objects.LocalPlayer;
        if (player != null)
        {
            s.AppendLine("Objects within 60 y (kind · base id · English name · distance · ahead/side):");
            var heading = race.Snapshot?.Heading ?? player.Rotation;
            foreach (var o in Services.Objects
                .Where(o => o.Address != 0 && o.Address != player.Address && o.ObjectKind is ObjectKind.EventObj or ObjectKind.BattleNpc)
                .Where(o => Vector3.Distance(o.Position, player.Position) <= ObjectRange)
                .OrderBy(o => Vector3.Distance(o.Position, player.Position)).Take(60))
            {
                var (ahead, side) = Geometry.Local(player.Position, heading, o.Position);
                s.AppendLine($"  {o.ObjectKind} {o.BaseId} \"{EnglishName(o)}\" → {KindOf(o)?.ToString() ?? "?"} · {Vector3.Distance(o.Position, player.Position).ToString("0.0", inv)} y · {ahead.ToString("0.0", inv)}/{side.ToString("0.0", inv)}");
            }
        }

        foreach (var name in new[] { "RaceChocoboResult", "ContentsFinder", "ContentsFinderConfirm" })
        {
            var addon = (AtkUnitBase*)Services.GameGui.GetAddonByName(name).Address;
            if (addon == null || !addon->IsVisible) continue;
            s.Append($"[{name}] values {addon->AtkValuesCount}:");
            for (var i = 0; i < Math.Min((int)addon->AtkValuesCount, 24); i++)
            {
                var v = addon->AtkValues[i];
                s.Append($" {i}={v.Type}:{(v.Type is AtkValueType.Int ? v.Int.ToString(inv) : v.Type is AtkValueType.UInt ? v.UInt.ToString(inv) : v.Type is AtkValueType.Bool ? v.Byte.ToString(inv) : "…")}");
            }
            s.AppendLine();
        }
        return s.ToString();
    }
}
