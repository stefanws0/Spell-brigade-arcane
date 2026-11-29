namespace SpellBrigadeArcane.Core;

using System;
using System.Collections.Generic;

/// <summary>
/// Numbers and rules of the seventh tier's damage enchantments (spec 29 Nov): Minionmancer (summon and turret Damage,
/// Mastery Bloodthirst) and Overkill (Damage to elites, Mastery Overkill). Pure logic; the patch is Game/TierSevenHook.
/// </summary>
public static class TierSeven
{
    /// <summary>Minionmancer's stat levels: the mod's own stat, applied to hits from the owner's summons and turrets.</summary>
    public const string MinionDamageStat = "MinionDamage";

    /// <summary>Overkill's stat levels: the mod's own stat, applied to the owner's hits on elites and bosses.</summary>
    public const string EliteDamageStat = "EliteDamage";

    /// <summary>Bloodthirst: the most kill stacks one summon or turret can hold.</summary>
    public const int MaxStacks = 5;

    /// <summary>Bloodthirst: size and Damage per stack, as a fraction (0.10 = +10%).</summary>
    public const float PerStack = 0.10f;

    /// <summary>Overkill: how far the leftover damage of a kill can jump, in world units (the Dash mod's dash is 3).</summary>
    public const float OverkillReach = 4f;

    /// <summary>Overkill: leftovers smaller than this are not worth a jump (and keep popups clean).</summary>
    public const float MinOverkill = 1f;

    /// <summary>Bloodthirst's Damage and size multiplier for a stack count (clamped to 0..<see cref="MaxStacks"/>).</summary>
    public static float StackMultiplier(int stacks) => 1f + PerStack * Math.Clamp(stacks, 0, MaxStacks);

    /// <summary>
    /// A hit's damage after the seventh tier: × (1 + minion%) for summon/turret hits, × (1 + elite%) on elites, and ×
    /// Bloodthirst's stack multiplier. Percents are percent points (25 = +25%). Bad input leaves the amount alone: the
    /// patch must never make a hit worse or break one.
    /// </summary>
    public static float ScaleHit(float amount, bool fromMinion, float minionPercent, bool onElite, float elitePercent, int stacks)
    {
        if (!(amount > 0f) || !float.IsFinite(amount)) return amount;
        var factor = 1f;
        if (fromMinion && minionPercent > 0f && float.IsFinite(minionPercent)) factor *= 1f + minionPercent / 100f;
        if (onElite && elitePercent > 0f && float.IsFinite(elitePercent)) factor *= 1f + elitePercent / 100f;
        if (fromMinion) factor *= StackMultiplier(stacks);
        var scaled = amount * factor;
        return float.IsFinite(scaled) && scaled >= amount ? scaled : amount;
    }

    /// <summary>
    /// Overkill's leftover: what a killing hit had beyond the enemy's Health before it. 0 when the hit didn't kill, the
    /// leftover is under <see cref="MinOverkill"/>, or the numbers are bad.
    /// </summary>
    public static float Leftover(float amount, float healthBefore)
    {
        if (!float.IsFinite(amount) || !float.IsFinite(healthBefore) || !(healthBefore > 0f)) return 0f;
        var left = amount - healthBefore;
        return left >= MinOverkill ? left : 0f;
    }

    /// <summary>The game's elites are their own enemy types (EliteTeethyWorm, EliteExplodingTick, EliteBuffer).</summary>
    public static bool IsEliteType(string? enemyType) => enemyType != null && enemyType.StartsWith("Elite", StringComparison.Ordinal);

    /// <summary>
    /// The candidate nearest to (<paramref name="x"/>, <paramref name="z"/>) on the ground plane within
    /// <paramref name="reach"/>, skipping <paramref name="exclude"/>; null when none is close enough.
    /// Used for Overkill's jump target and for crediting a kill to the summon that made it.
    /// </summary>
    public static int? Nearest(float x, float z, IEnumerable<(int Id, float X, float Z)> candidates, float reach, int? exclude = null)
    {
        if (!float.IsFinite(x) || !float.IsFinite(z) || !(reach > 0f)) return null;
        int? best = null;
        var bestSq = reach * reach;
        foreach (var (id, cx, cz) in candidates)
        {
            if (exclude == id || !float.IsFinite(cx) || !float.IsFinite(cz)) continue;
            var dx = cx - x;
            var dz = cz - z;
            var sq = dx * dx + dz * dz;
            if (sq > bestSq) continue;
            bestSq = sq;
            best = id;
        }

        return best;
    }
}

/// <summary>Bloodthirst's kill stacks per summon or turret (by Unity instance id), for one mission.</summary>
public sealed class BloodthirstStacks
{
    private readonly Dictionary<int, int> _stacks = new();

    public int Count => _stacks.Count;

    public int Get(int minion) => _stacks.TryGetValue(minion, out var n) ? n : 0;

    /// <summary>Adds a kill to a minion; returns its stack count now (never above <see cref="TierSeven.MaxStacks"/>).</summary>
    public int AddKill(int minion)
    {
        var n = Math.Min(TierSeven.MaxStacks, Get(minion) + 1);
        _stacks[minion] = n;
        return n;
    }

    /// <summary>Drops the stacks of minions that are gone (expired, despawned).</summary>
    public void KeepOnly(ICollection<int> alive)
    {
        var gone = new List<int>();
        foreach (var id in _stacks.Keys)
            if (!alive.Contains(id)) gone.Add(id);
        foreach (var id in gone) _stacks.Remove(id);
    }

    public void Clear() => _stacks.Clear();
}
