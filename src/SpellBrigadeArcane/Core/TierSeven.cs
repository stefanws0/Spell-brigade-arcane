namespace SpellBrigadeArcane.Core;

using System;
using System.Collections.Generic;

/// <summary>
/// Numbers and rules of the seventh tier's damage enchantment (spec 29 Nov): Minionmancer (summon and turret Damage,
/// Mastery Bloodthirst). Pure logic; the patch is Game/TierSevenHook. (Overkill was replaced by Gamble on 30 Nov.)
/// </summary>
public static class TierSeven
{
    /// <summary>Minionmancer's stat levels: the mod's own stat, applied to hits from the owner's summons and turrets.</summary>
    public const string MinionDamageStat = "MinionDamage";

    /// <summary>Bloodthirst: the most kill stacks one summon or turret can hold.</summary>
    public const int MaxStacks = 5;

    /// <summary>Bloodthirst: size and Damage per stack, as a fraction (0.10 = +10%).</summary>
    public const float PerStack = 0.10f;

    /// <summary>Bloodthirst's Damage and size multiplier for a stack count (clamped to 0..<see cref="MaxStacks"/>).</summary>
    public static float StackMultiplier(int stacks) => 1f + PerStack * Math.Clamp(stacks, 0, MaxStacks);

    /// <summary>
    /// A summon or turret hit's damage after Minionmancer: × (1 + minion%) × Bloodthirst's stack multiplier. Percents are
    /// percent points (25 = +25%). Bad input leaves the amount alone: the patch must never make a hit worse or break one.
    /// </summary>
    public static float ScaleHit(float amount, bool fromMinion, float minionPercent, int stacks)
    {
        if (!(amount > 0f) || !float.IsFinite(amount) || !fromMinion) return amount;
        var factor = StackMultiplier(stacks);
        if (minionPercent > 0f && float.IsFinite(minionPercent)) factor *= 1f + minionPercent / 100f;
        var scaled = amount * factor;
        return float.IsFinite(scaled) && scaled >= amount ? scaled : amount;
    }

    /// <summary>
    /// The candidate nearest to (<paramref name="x"/>, <paramref name="z"/>) on the ground plane within
    /// <paramref name="reach"/>, skipping <paramref name="exclude"/>; null when none is close enough.
    /// Used for crediting a kill to the summon that made it.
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
