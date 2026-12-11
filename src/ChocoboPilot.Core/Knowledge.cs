namespace ChocoboPilot.Core;

// Facts about the race tracks. Object ids are game data ids (EventObj / BattleNpc base ids) seen on the
// three tracks; anything not listed is classified from its English name and shown in Diagnostics so the
// lists can be completed after a few races.
public static class Knowledge
{
    // Checked in the client data (EObj -> scene file -> its sound and effect names): these six are the only
    // EObj rows using the race's scene files.
    //   2005038 sgbg_w_chr_001  race_panel_blue    sprint panel (drive onto it)
    //   2005039 sgbg_w_chr_002  race_panel_purple  heavy / slow panel
    //   2005040 sgbg_w_chr_003  race_panel_red     bomb panel
    //   2005041 sgbg_w_chr_004  race_panel_green   stamina panel
    //   2005024 sgbg_w_chr_005  race_tbx_gold      golden coffer (floats)
    //   2005025 sgbg_w_chr_006  race_tbx_silv      silver coffer
    public const uint RedTrap = 2005040;
    public const uint PurpleSlow = 2005039;
    public static readonly IReadOnlySet<uint> Monsters = new HashSet<uint> { 3595, 3596 };
    public const uint Racer = 3705;
    // The track's own objects have no name in the client data, so they are known by id:
    // yellow coffer, blue coffer, speed boost, stamina refill.
    public static readonly IReadOnlySet<uint> Pickups = new HashSet<uint> { 2005024, 2005025, 2005038, 2005041 };
    // The yellow (golden) coffer floats: it is only reached with a jump.
    public const uint YellowCoffer = 2005024, SilverCoffer = 2005025;

    // ChocoboRaceStatus rows (bits of the racer's status flags).
    public const int Tireless = 3, Heavy = 6, Frenzied = 7, Lamed = 8, SuperSprinting = 23;

    // What each active ChocoboRaceAbility row does (game data rows 1–58), and the stamina share a cure restores.
    public static AbilityRole RoleOf(uint id) => id switch
    {
        >= 1 and <= 3 => AbilityRole.Dash,
        >= 4 and <= 6 => AbilityRole.Cure,
        >= 7 and <= 9 => AbilityRole.Esuna,
        >= 10 and <= 12 => AbilityRole.Ease,
        >= 13 and <= 15 => AbilityRole.Calm,
        >= 19 and <= 21 => AbilityRole.Steal,
        51 => AbilityRole.ParadigmShift,
        58 => AbilityRole.SuperSprint,
        >= 16 and <= 18 => AbilityRole.Reflect,
        (>= 22 and <= 27) or (>= 48 and <= 50) or (>= 52 and <= 57) => AbilityRole.Anytime,
        _ => AbilityRole.Passive,
    };

    // Choco Cure I/II/III restore 6 / 9 / 12 % of the bar.
    public static float CureAmount(uint id) => id switch { 4 => .06f, 5 => .09f, 6 => .12f, _ => 0 };

    public static TrackObjectKind? Classify(uint dataId, string englishName, bool battleNpc)
    {
        if (dataId == RedTrap) return TrackObjectKind.Trap;
        if (dataId == PurpleSlow) return TrackObjectKind.Slow;
        if (dataId == Racer) return TrackObjectKind.Racer;
        if (Monsters.Contains(dataId)) return TrackObjectKind.Monster;
        if (Pickups.Contains(dataId)) return TrackObjectKind.Pickup;
        var name = englishName.ToLowerInvariant();
        if (name.Length == 0) return null;
        if (name.Contains("trap")) return TrackObjectKind.Trap;
        if (name.Contains("coffer") || name.Contains("treasure") || name.Contains("chest") || name.Contains("gysahl")
            || name.Contains("boost") || name.Contains("dash panel")) return TrackObjectKind.Pickup;
        if (battleNpc && !name.Contains("chocobo")) return TrackObjectKind.Monster;
        return null;
    }

    public static ItemKind ClassifyItem(string englishName)
    {
        var name = englishName.ToLowerInvariant();
        if (name.Length == 0) return ItemKind.Unknown;
        if (name.Contains("cure") || name.Contains("ether") || name.Contains("stamina") || name.Contains("heal")) return ItemKind.Stamina;
        if (name.Contains("dash") || name.Contains("speed") || name.Contains("haste") || name.Contains("sprint")) return ItemKind.Speed;
        if (name.Contains("reflect") || name.Contains("shield") || name.Contains("protect") || name.Contains("barrier")) return ItemKind.Shield;
        if (name.Contains("meteor") || name.Contains("silence") || name.Contains("drain") || name.Contains("heavy")
            || name.Contains("ice") || name.Contains("stun") || name.Contains("paralysis") || name.Contains("slow")) return ItemKind.Attack;
        return ItemKind.Unknown;
    }
}
