namespace SpellBrigadeArcane.Core;

using System;

/// <summary>The Collector's numbers (spec 29 Nov) and its orb-value rule.</summary>
public static class CollectorRules
{
    /// <summary>The Collector's stat levels: not a game stat, applied by the mod to orbs the bird brings.</summary>
    public const string OrbValueStat = "CollectorOrbValue";

    /// <summary>A Hoarder hit by the owner below this share of its Health is charmed instead of killed.</summary>
    public const float CharmHealthFraction = 0.30f;

    /// <summary>Extra XP for orbs cashed in at the charmed Hoarder's altar.</summary>
    public const float AltarBonus = 0.20f;

    /// <summary>The altar's Health. Enemies touching it wear it down; at 0 it breaks for the rest of the stage.</summary>
    public const float AltarMaxHealth = 100f;

    /// <summary>Health per second each enemy touching the altar takes off it (one enemy breaks it in about 12 s).</summary>
    public const float AltarDamagePerEnemy = 8f;

    /// <summary>The altar's Health after <paramref name="seconds"/> with <paramref name="enemies"/> enemies on it (never below 0).</summary>
    public static float AltarHealthAfter(float health, int enemies, float seconds) =>
        enemies <= 0 || seconds <= 0f ? health : Math.Max(0f, health - enemies * AltarDamagePerEnemy * seconds);

    /// <summary>Orbs the bird carries per trip at a Collector level: 1 at levels 1-2, 2 at 3-4, 3 from level 5 on; 0 without the enchantment.</summary>
    public static int Capacity(int level) => level <= 0 ? 0 : System.Math.Min(3, 1 + (level - 1) / 2);

    /// <summary>The bird's look stage at a Collector level, in step with its capacity: 1 at levels 1-2, 2 at 3-4, 3 from 5 on.</summary>
    public static int Stage(int level) => Math.Max(1, Capacity(level));

    /// <summary>How big the bird is at a stage (1, 2 or 3).</summary>
    public static float StageScale(int stage) => stage switch { <= 1 => 1f, 2 => 1.15f, _ => 1.3f };

    /// <summary>
    /// An orb's XP after the Collector's level bonus (<paramref name="percent"/>, e.g. 25 for +25%). Bad input (negative,
    /// NaN, infinite) leaves the value unchanged.
    /// </summary>
    public static float OrbValue(float baseValue, float percent)
    {
        if (!float.IsFinite(baseValue) || !float.IsFinite(percent) || percent <= 0f) return baseValue;
        var value = baseValue * (1f + percent / 100f);
        return float.IsFinite(value) ? value : baseValue;
    }

    /// <summary>
    /// Which of the game's orb looks the bird's load shows, as a rank (1 small/blue, 2 medium/purple, 3 big/pink), by the
    /// XP it carries: a purple only once the load is worth as much as a purple orb, a pink once it is worth a pink one
    /// (values as seen on the map; an unknown value never upgrades). -1 when it carries nothing.
    /// </summary>
    public static int CarryRank(float carriedXp, float purpleXp, float pinkXp)
    {
        if (!(carriedXp > 0f)) return -1;
        if (pinkXp > 0f && carriedXp >= pinkXp - 0.001f) return 3;
        if (purpleXp > 0f && carriedXp >= purpleXp - 0.001f) return 2;
        return 1;
    }
}
