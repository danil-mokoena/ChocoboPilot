using ChocoboPilot.Core;
using Dalamud.Game;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace ChocoboPilot;

public sealed record RaceDuty(uint Id, string Name, bool Random);
public sealed record ChocoboInfo(int Rank, int Experience, int ExperienceMax, int Sessions, int Speed, int Acceleration, int Endurance, int Stamina, int Cunning);

// Duty Finder, duty pop, results window and the chocobo's own data.
internal sealed unsafe partial class RaceGame
{
    private List<RaceDuty>? duties;

    // ContentType 19 = chocobo racing.
    private const uint ChocoboRaceContentType = 19;

    // The chocobo races the Duty Finder offers. In the game they are roulettes (Random, the three tracks,
    // with and without rewards), not regular duties: the ContentFinderCondition rows are internal per-rank brackets.
    public IReadOnlyList<RaceDuty> Duties
    {
        get
        {
            if (duties != null) return duties;
            var local = Services.Data.GetExcelSheet<ContentRoulette>();
            duties = Services.Data.GetExcelSheet<ContentRoulette>(ClientLanguage.English)
                .Where(r => r.ContentType.RowId == ChocoboRaceContentType && r.IsInDutyFinder)
                .Select(r => (r.RowId, English: r.Category.ExtractText()))
                .Select(r => new RaceDuty(r.RowId, Capitalised(local.GetRowOrDefault(r.RowId)?.Name.ExtractText() ?? r.English),
                    r.English.StartsWith("random", StringComparison.OrdinalIgnoreCase) && !r.English.Contains("no reward", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(d => d.Random ? 0 : 1).ThenBy(d => d.Id).ToList();
            return duties;
        }
    }

    // What is ticked in the Duty Finder right now (the entries Join would queue for).
    public static IReadOnlyList<ContentsId> Ticked()
    {
        var agent = AgentContentsFinder.Instance();
        if (agent == null) return [];
        return agent->SelectedContent.AsSpan().ToArray();
    }

    // Join is only pressed when everything ticked is a chocobo race; never another roulette or duty.
    public bool RaceTicked()
    {
        var ticked = Ticked();
        return ticked.Count > 0 && ticked.All(c => c.ContentType == ContentsType.Roulette && Duties.Any(d => d.Id == c.Id));
    }

    private static string Capitalised(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text[1..];

    public RaceDuty? Duty(uint id) => Duties.FirstOrDefault(d => d.Id == id) ?? Duties.FirstOrDefault(d => d.Random) ?? Duties.FirstOrDefault();

    private static AtkUnitBase* Addon(string name)
    {
        var addon = (AtkUnitBase*)Services.GameGui.GetAddonByName(name).Address;
        return addon != null && addon->IsVisible && addon->IsReady ? addon : null;
    }

    public static bool DutyFinderOpen => Addon("ContentsFinder") != null;
    public static bool PopVisible => Addon("ContentsFinderConfirm") != null;
    public static bool ResultsVisible => Addon("RaceChocoboResult") != null;
    public static bool Queued => Services.Conditions[ConditionFlag.InDutyQueue];

    // Why the loop must wait right now (null = free to queue).
    public static string? Busy()
    {
        var c = Services.Conditions;
        if (!Services.Client.IsLoggedIn || Services.Objects.LocalPlayer == null) return L.T("personagem indisponível");
        if (c[ConditionFlag.BetweenAreas] || c[ConditionFlag.BetweenAreas51]) return L.T("carregando a área");
        if (c[ConditionFlag.InCombat]) return L.T("em combate");
        if (c[ConditionFlag.BoundByDuty] && !c[ConditionFlag.ChocoboRacing]) return L.T("em outro conteúdo");
        if (c[ConditionFlag.WatchingCutscene] || c[ConditionFlag.OccupiedInCutSceneEvent]) return L.T("assistindo a uma cena");
        if (c[ConditionFlag.Crafting] || c[ConditionFlag.Gathering] || c[ConditionFlag.Fishing] || c[ConditionFlag.OccupiedInQuestEvent]) return L.T("ocupado com outra atividade");
        return null;
    }

    // Opens the Duty Finder on the chosen race roulette, the same as the game's own "open in Duty Finder" links.
    // That link selects the race only when it opens the window: with the Duty Finder already open (say on the
    // last thing the player queued for), it just brings the window forward. So an open Duty Finder with no race
    // ticked is closed first, and the next try opens it on the race.
    public bool OpenDutyFinder(uint dutyId)
    {
        var duty = Duty(dutyId);
        var agent = AgentContentsFinder.Instance();
        if (duty == null || agent == null) return false;
        if (DutyFinderOpen && !RaceTicked()) { agent->AgentInterface.Hide(); LastQueueStep = "closed the Duty Finder to reopen it on the race"; return true; }
        agent->OpenRouletteDuty((byte)duty.Id);
        LastQueueStep = $"opened the Duty Finder on {duty.Id} {duty.Name}";
        return true;
    }

    public string LastQueueStep { get; private set; } = "";

    // The Duty Finder's Join button, only with a chocobo race ticked.
    public bool Join()
    {
        var addon = Addon("ContentsFinder");
        if (addon == null || !RaceTicked()) return false;
        var values = stackalloc AtkValue[2];
        values[0].SetInt(12); values[1].SetInt(0);
        addon->FireCallback(2, values);
        return true;
    }

    // The duty pop's Commence button.
    public bool AcceptPop()
    {
        var addon = Addon("ContentsFinderConfirm");
        if (addon == null) return false;
        addon->FireCallbackInt(8);
        return true;
    }

    // The results window's Leave button.
    public bool CloseResults()
    {
        var addon = Addon("RaceChocoboResult");
        if (addon == null) return false;
        addon->FireCallbackInt(1);
        return true;
    }

    // The chocobo's rank and training data as the game last received it (Rank 0 = not loaded yet).
    public static ChocoboInfo? Chocobo()
    {
        var m = RaceChocoboManager.Instance();
        if (m == null || m->Rank == 0) return null;
        return new(m->Rank, m->ExperienceCurrent, m->ExperienceMax, m->SessionsAvailable,
            m->MaximumSpeed, m->Acceleration, m->Endurance, m->Stamina, m->Cunning);
    }

    // Asks the server for the chocobo's data, the same request the Gold Saucer's chocobo window makes.
    public static void RequestChocobo()
    {
        var m = RaceChocoboManager.Instance();
        if (m != null) m->RequestParameters();
    }
}
