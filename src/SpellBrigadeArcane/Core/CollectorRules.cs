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
    /// Which of the game's orb looks the bird's load shows, as a rank (1 small/blue, 2 medium/purple, 3 big/pink): one
    /// orb is a small blue, two make a purple, three a pink, and it never shows less than the biggest orb it holds.
    /// -1 when it carries nothing.
    /// </summary>
    public static int CarryRank(int count, int biggestCarriedRank)
    {
        if (count <= 0) return -1;
        return Math.Clamp(Math.Max(count, biggestCarriedRank), 1, 3);
    }
}
