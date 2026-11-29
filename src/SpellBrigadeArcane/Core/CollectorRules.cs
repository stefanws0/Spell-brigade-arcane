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

    /// <summary>The most XP the charmed Hoarder carries; when its sack is full it runs it to the altar.</summary>
    public const float HoarderSackCap = 75f;

    /// <summary>The altar's Health against your spells once it holds XP (smashing it spills the XP plus the bonus).</summary>
    public const float AltarSmashHealth = 200f;

    /// <summary>Seconds a smashed altar takes to rise again.</summary>
    public const float AltarRebuildSeconds = 8f;

    /// <summary>Whether a sack this full goes to the altar.</summary>
    public static bool SackFull(float sack) => sack >= HoarderSackCap - 0.001f;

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

    /// <summary>
    /// The orbs the altar shows for what it holds, biggest first, at most 3: as many pinks as the XP pays for, then purples,
    /// then blues (a little XP still shows one blue). 3 pinks is the most it shows. Unknown orb values count as never reached.
    /// </summary>
    public static int[] AltarOrbs(float xp, float blueXp, float purpleXp, float pinkXp)
    {
        var ranks = new System.Collections.Generic.List<int>(3);
        if (!(xp > 0f)) return ranks.ToArray();
        var left = xp;
        foreach (var (rank, value) in new[] { (3, pinkXp), (2, purpleXp), (1, blueXp) })
        {
            if (!(value > 0f)) continue;
            while (ranks.Count < 3 && left >= value - 0.001f)
            {
                ranks.Add(rank);
                left -= value;
            }
        }

        if (ranks.Count == 0) ranks.Add(1); // almost nothing: one blue
        return ranks.ToArray();
    }
}
