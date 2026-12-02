namespace SpellBrigadeArcane.Core;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>
/// What the player owns in the sixth row: per enchantment, the gold paid for each bought level. Gold itself, the
/// "can afford" check and the game save are the caller's job (Game layer); this class only keeps the books.
/// </summary>
public sealed class Progress
{
    /// <summary>Spec: the row opens at 12 Masteries (game enchantments at max level). Row V opens at 8.</summary>
    public const int UnlockMasteries = 12;

    /// <summary>Spec (29 Nov): the seventh tier opens at 16 Masteries, the game's and the sixth tier's together.</summary>
    public const int UnlockMasteriesSeventh = 16;

    /// <summary>The Masteries a tier needs before it opens.</summary>
    public static int UnlockThreshold(int tier) => tier >= Catalog.SeventhTier ? UnlockMasteriesSeventh : UnlockMasteries;

    /// <summary>Prices above this are rejected (TryBuy) or clamped (FromSave), so the sums of a tampered save can't overflow.</summary>
    public const int MaxPrice = 10_000_000;

    private readonly IReadOnlyList<EnchantmentDef> _catalog;
    private readonly Dictionary<ArcaneId, List<int>> _paid = new();

    public Progress(IReadOnlyList<EnchantmentDef> catalog)
    {
        _catalog = catalog;
        foreach (var def in catalog) _paid[def.Id] = new List<int>();
    }

    public int TotalLevels => _paid.Values.Sum(p => p.Count);

    public int TotalPaid => _paid.Values.Sum(p => p.Sum());

    public static bool IsUnlocked(int gameMasteries, int threshold, bool debugUnlock) => debugUnlock || gameMasteries >= threshold;

    public int Level(ArcaneId id) => _paid.TryGetValue(id, out var paid) ? paid.Count : 0;

    /// <summary>This mod's enchantments at max level (with their Mastery) in <paramref name="tier"/>.</summary>
    public int Masteries(int tier) => _catalog.Count(d => d.Tier == tier && IsMaxed(d.Id));

    /// <summary>All levels bought in one tier (each tier's prices grow with its own levels, like a game tier).</summary>
    public int LevelsInTier(int tier) => _catalog.Where(d => d.Tier == tier).Sum(d => Level(d.Id));

    public bool IsMaxed(ArcaneId id) => Level(id) >= Catalog.Get(_catalog, id).MaxLevel;

    public IReadOnlyList<int> Paid(ArcaneId id) => _paid.TryGetValue(id, out var paid) ? paid.AsReadOnly() : Array.Empty<int>();

    /// <summary>Records one bought level at <paramref name="price"/>. False (nothing changes) if it is already maxed.</summary>
    public bool TryBuy(ArcaneId id, int price)
    {
        if (price < 0 || price > MaxPrice) throw new ArgumentOutOfRangeException(nameof(price), price, "must be between 0 and MaxPrice");
        if (IsMaxed(id)) return false;
        _paid[id].Add(price);
        return true;
    }

    /// <summary>Removes the top level of <paramref name="id"/> and returns the gold paid for it (0 at level 0).</summary>
    public int RefundLast(ArcaneId id)
    {
        var paid = _paid[id];
        if (paid.Count == 0) return 0;
        var gold = paid[paid.Count - 1];
        paid.RemoveAt(paid.Count - 1);
        return gold;
    }

    /// <summary>Removes every level and returns all the gold paid.</summary>
    public int RefundAll()
    {
        var gold = TotalPaid;
        foreach (var paid in _paid.Values) paid.Clear();
        return gold;
    }

    public SaveData ToSave()
    {
        var data = new SaveData();
        foreach (var pair in _paid) data.Paid[pair.Key.ToString()] = new List<int>(pair.Value);
        return data;
    }

    /// <summary>
    /// Rebuilds progress from a save. Unknown names are skipped (noted). Levels above an enchantment's max level are
    /// dropped and their gold is returned in <paramref name="excessGold"/> for the caller to give back (noted).
    /// Prices are clamped to 0..MaxPrice; excessGold is clamped to int.MaxValue; a missing list counts as level 0.
    /// Caller contract: write the trimmed save BEFORE giving back <paramref name="excessGold"/>; otherwise the same gold
    /// would be refunded again on every load.
    /// </summary>
    public static Progress FromSave(IReadOnlyList<EnchantmentDef> catalog, SaveData data, out int excessGold, out List<string> notes)
    {
        var progress = new Progress(catalog);
        long excess = 0;
        notes = new List<string>();
        var known = Enum.GetNames(typeof(ArcaneId));
        foreach (var pair in data.Paid)
        {
            if (!known.Contains(pair.Key))
            {
                notes.Add($"unknown enchantment '{pair.Key}' ignored");
                continue;
            }

            var id = (ArcaneId)Enum.Parse(typeof(ArcaneId), pair.Key);
            if (pair.Value == null) continue;
            if (!progress._paid.ContainsKey(id))
            {
                // An enchantment the mod no longer has (Overkill, 30 Nov): every level bought is refunded.
                foreach (var paid in pair.Value) excess += Math.Clamp(paid, 0, MaxPrice);
                if (pair.Value.Count > 0) notes.Add($"{id} was removed: {pair.Value.Count} level(s) refunded");
                continue;
            }

            var max = Catalog.Get(catalog, id).MaxLevel;
            for (var i = 0; i < pair.Value.Count; i++)
            {
                var price = Math.Clamp(pair.Value[i], 0, MaxPrice);
                if (i < max) progress._paid[id].Add(price);
                else excess += price;
            }

            if (pair.Value.Count > max) notes.Add($"{id}: {pair.Value.Count - max} level(s) above max level {max} refunded");
        }

        excessGold = (int)Math.Min(excess, int.MaxValue);
        return progress;
    }
}
