namespace SpellBrigadeArcane.Core;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// The mod's enchantments: the sixth tier top to bottom, then the seventh. The names are save keys (save.json): never
/// rename or remove one, and only add new ones at the end.
/// </summary>
public enum ArcaneId
{
    Volley,
    Reach,
    Attunement,
    Alchemy,
    Collector,
    Taskmaster,
    Minionmancer,
    /// <summary>Removed 30 Nov (replaced by Gamble); kept only as a save key so its levels are refunded on load.</summary>
    Overkill,
    Gamble,
}

/// <summary>
/// One game stat an enchantment raises: the game's <c>StatType</c> name, the total at the last stat level in percent,
/// and the label the details panel shows.
/// </summary>
public sealed class StatGain
{
    public StatGain(string stat, float totalPercent, string label, bool isGameStat = true, bool isCount = false)
    {
        Stat = stat;
        TotalPercent = totalPercent;
        Label = label;
        IsGameStat = isGameStat;
        IsCount = isCount;
    }

    /// <summary>A plain count (e.g. Gamble's gambles per mission, "+3"), not a percentage; <see cref="TotalPercent"/> holds the count at the last stat level.</summary>
    public bool IsCount { get; }

    public string Stat { get; }

    /// <summary>
    /// True for the game's own StatType (sent to the game each mission); false for a stat only this mod uses (the
    /// seventh tier's, e.g. the Collector's orb value), which the mod applies itself.
    /// </summary>
    public bool IsGameStat { get; }

    public float TotalPercent { get; }

    public string Label { get; }
}

public sealed class EnchantmentDef
{
    public EnchantmentDef(ArcaneId id, string name, string description, string masteryName, string masteryText, int maxLevel, params StatGain[] gains)
        : this(id, Catalog.SixthTier, false, name, description, masteryName, masteryText, maxLevel, gains)
    {
    }

    public EnchantmentDef(ArcaneId id, int tier, bool comingSoon, string name, string description, string masteryName, string masteryText, int maxLevel, params StatGain[] gains)
    {
        if (maxLevel < 2) throw new ArgumentOutOfRangeException(nameof(maxLevel), maxLevel, "needs at least one stat level plus the Mastery level");
        if (tier != Catalog.SixthTier && tier != Catalog.SeventhTier) throw new ArgumentOutOfRangeException(nameof(tier), tier, "the mod has tiers 6 and 7");
        Id = id;
        Tier = tier;
        ComingSoon = comingSoon;
        Name = name;
        Description = description;
        MasteryName = masteryName;
        MasteryText = masteryText;
        MaxLevel = maxLevel;
        Gains = gains.ToArray();
    }

    public ArcaneId Id { get; }

    /// <summary>6 or 7: the column on the Enchantments screen, its unlock rule and its prices.</summary>
    public int Tier { get; }

    /// <summary>Shown in its column but not for sale yet (its effect isn't built).</summary>
    public bool ComingSoon { get; }

    /// <summary>The stat levels are for sale but the Mastery level isn't yet (it has no effect so far).</summary>
    public bool MasteryLocked { get; init; }

    public string Name { get; }

    public string Description { get; }

    public string MasteryName { get; }

    public string MasteryText { get; }

    /// <summary>All levels; the last one is the Mastery (game: 6 = 5 stat levels + the Mastery).</summary>
    public int MaxLevel { get; }

    /// <summary>The levels that raise the stats; the Mastery level adds no stats.</summary>
    public int StatLevels => MaxLevel - 1;

    /// <summary>From this level on the details panel shows the Mastery text (game: "Upgrade to LVL 5 to reveal").</summary>
    public int MasteryRevealLevel => StatLevels;

    public IReadOnlyList<StatGain> Gains { get; }

    public bool HasMastery(int level) => level >= MaxLevel;

    /// <summary>Percent of <paramref name="stat"/> given at <paramref name="level"/>: the total spread evenly over the stat levels.</summary>
    public float PercentAt(string stat, int level)
    {
        var gain = Gains.FirstOrDefault(g => g.Stat == stat);
        if (gain == null) return 0f;
        return gain.TotalPercent * Math.Clamp(level, 0, StatLevels) / StatLevels;
    }
}

public static class Catalog
{
    /// <summary>5 stat levels + the Mastery, like every game enchantment (scan, 18 Nov).</summary>
    public const int DefaultMaxLevel = 6;

    public const int SixthTier = 6;

    public const int SeventhTier = 7;

    /// <summary>The enchantments of one tier, top to bottom (catalog order).</summary>
    public static IReadOnlyList<EnchantmentDef> InTier(IReadOnlyList<EnchantmentDef> all, int tier) => all.Where(d => d.Tier == tier).ToArray();

    public static IReadOnlyList<EnchantmentDef> Build(int maxLevel = DefaultMaxLevel) => new[]
    {
        new EnchantmentDef(ArcaneId.Volley, "Volley",
            "Increase your <b>Projectile Speed</b>, so your projectiles reach enemies sooner.",
            "+1 Projectile",
            "Spells that fire several Projectiles fire <b>1 more</b>.",
            maxLevel, new StatGain("Speed", 30f, "Projectile Speed")),
        new EnchantmentDef(ArcaneId.Reach, "Reach",
            "Increase your <b>Spell Range</b>, so you can hit enemies from farther away.",
            "Long Shot",
            FormattableString.Invariant($"You deal up to <b>{LongShot.DefaultMaxBonus * 100f:0}% more Damage</b> the farther away an enemy is."),
            maxLevel, new StatGain("Range", 30f, "Spell Range")),
        new EnchantmentDef(ArcaneId.Attunement, "Attunement",
            "Increase your <b>Elemental Damage</b>, so your infused Spells hit harder.",
            "Prism",
            FormattableString.Invariant($"Your Elemental Damage is increased by <b>{Prism.DefaultPercentPerElement:0}%</b> for every different Element across your Spells."),
            maxLevel, new StatGain("ElementStrengthMultiplier", 25f, "Elemental Damage")),
        new EnchantmentDef(ArcaneId.Alchemy, "Alchemy",
            "<b>Health Potions</b> heal more and drop more often.",
            "Potion Belt",
            FormattableString.Invariant($"A Health Potion picked up at full Health is <b>saved</b> and drunk automatically when your Health drops below <b>{PotionBelt.DefaultThreshold * 100f:0}%</b>."),
            maxLevel,
            new StatGain("HealthPotionAmountMultiplier", 50f, "Potion Healing"),
            new StatGain("DropChance", 25f, "Potion Drop Chance")),

        // Seventh tier (spec 29 Nov): levels raise new stats only, each Mastery adds a mechanic the game lacks.
        new EnchantmentDef(ArcaneId.Collector, SeventhTier, false, "Collector",
            "A <b>bird</b> flies out to grab XP orbs beyond your reach and brings them to you. Each level makes the orbs it brings worth more, and it carries more per trip at levels 3 and 5.",
            "Magpie",
            FormattableString.Invariant($"The bird also fetches <b>health potions</b>, and every <b>{CollectorRules.DiveInterval:0} s</b> it dives onto the nearest elite or boss and <b>marks</b> it for <b>{CollectorRules.MarkSeconds:0} s</b>: every hit on a marked enemy is a <b>critical hit</b>."),
            maxLevel, new StatGain(CollectorRules.OrbValueStat, 25f, "Collector Orb Value", isGameStat: false)),
        new EnchantmentDef(ArcaneId.Taskmaster, SeventhTier, false, "Taskmaster",
            "Side objectives <b>progress faster</b>: circles fill, altars charge, sludge needs less cleaning and herded llamas walk faster. Item, statue and pillar objectives get more time instead.",
            "Objective Upgrades",
            "Every side objective gets its own helper: <b>crabs kick cores</b>, circles <b>pulse</b>, altars <b>lure</b> enemies, a <b>sniffer</b> finds items, killing the hunt target starts a <b>golden frenzy</b>, kills leave <b>statues</b>, spells <b>clean</b> sludge, pillars raise a <b>lightning fence</b> and penned llamas stay put.",
            maxLevel, new StatGain(TaskmasterRules.ProgressStat, 25f, "Objective Progress", isGameStat: false)),
        new EnchantmentDef(ArcaneId.Minionmancer, SeventhTier, true, "Minionmancer", // locked for 0.6.0 (Stefan, 30 Nov): first release is Collector + Gamble
            "Your <b>summons and turrets</b> deal more Damage.",
            "Bloodthirst",
            FormattableString.Invariant($"Each kill makes that summon or turret <b>{TierSeven.PerStack * 100f:0}% bigger and stronger</b>, up to {TierSeven.MaxStacks} times, until it expires."),
            maxLevel, new StatGain(TierSeven.MinionDamageStat, 30f, "Summon & Turret Damage", isGameStat: false)),
        new EnchantmentDef(ArcaneId.Gamble, SeventhTier, false, "Gamble",
            "A <b>slot machine</b> on level-ups: pull the lever and every stat card spins, landing <b>one rarity up</b> or <b>one down</b>. Each level gives 1 more pull per mission.",
            "Loaded Dice",
            FormattableString.Invariant($"Every gamble is <b>{Gamble.MasteryBonus * 100f:0}% more likely</b> to win."),
            maxLevel, new StatGain(Gamble.ChargesStat, Gamble.MaxCharges, "Pulls per Mission", isGameStat: false, isCount: true)),
    };

    public static EnchantmentDef Get(IReadOnlyList<EnchantmentDef> all, ArcaneId id) => all.First(d => d.Id == id);
}
