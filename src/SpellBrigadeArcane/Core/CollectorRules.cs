namespace SpellBrigadeArcane.Core;

using System;

/// <summary>The Collector's numbers (spec 29 Nov) and its orb-value rule.</summary>
public static class CollectorRules
{
    /// <summary>The Collector's stat levels: not a game stat, applied by the mod to orbs the bird brings.</summary>
    public const string OrbValueStat = "CollectorOrbValue";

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

    // --- Mastery: Magpie (Stefan 12-02) -----------------------------------------------------------------------------

    /// <summary>The bird dives onto the nearest elite or boss this often (s) ...</summary>
    public const float DiveInterval = 12f;

    /// <summary>... within this distance of the wizard ...</summary>
    public const float DiveReach = 25f;

    /// <summary>... and marks it this long (s): every hit on a marked enemy is a critical hit.</summary>
    public const float MarkSeconds = 5f;

    /// <summary>The bird is ready to dive again: it has the Mastery, the cooldown is over and it isn't busy.</summary>
    public static bool CanDive(bool mastery, float now, float nextDive, bool idle) => mastery && idle && now >= nextDive;

    /// <summary>
    /// The damage multiplier of a crit from the hit's CriticalDamage value, whichever way the game writes it (a factor
    /// like 1.5, a bonus like 0.5, or a percent like 50), kept between 1.5x and 5x.
    /// </summary>
    public static float CritMultiplier(float criticalDamage)
    {
        if (!float.IsFinite(criticalDamage) || criticalDamage <= 0f) return 1.5f;
        var m = criticalDamage > 10f ? 1f + criticalDamage / 100f : criticalDamage > 1f ? criticalDamage : 1f + criticalDamage;
        return Math.Clamp(m, 1.5f, 5f);
    }
}
