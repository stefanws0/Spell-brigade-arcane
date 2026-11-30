namespace SpellBrigadeArcane.Core;

/// <summary>Why a sixth-tier level can or can't be bought right now.</summary>
public enum BuyResult
{
    Ok,
    Locked,
    Maxed,
    TooExpensive,
}

/// <summary>
/// What one sixth-tier button shows and allows: computed from the books (level), the unlock state, the player's gold and
/// the next level's price. The game layer only draws it.
/// </summary>
public sealed class ButtonView
{
    public ButtonView(int level, int maxLevel, int masteryRevealLevel, bool unlocked, int gold, int price, bool comingSoon = false, bool masteryLocked = false)
    {
        MasteryLocked = masteryLocked;
        ComingSoon = comingSoon;
        Level = level;
        MaxLevel = maxLevel;
        MasteryRevealLevel = masteryRevealLevel;
        Unlocked = unlocked;
        Gold = gold;
        Price = price;
    }

    public int Level { get; }

    public int MaxLevel { get; }

    public int MasteryRevealLevel { get; }

    public bool Unlocked { get; }

    /// <summary>Shown but not for sale yet; counts as locked.</summary>
    public bool ComingSoon { get; }

    /// <summary>The stat levels are for sale, the Mastery level isn't yet (it has no effect so far).</summary>
    public bool MasteryLocked { get; }

    /// <summary>Not for sale right now: coming soon, or only the locked Mastery is left.</summary>
    public bool NotForSale => ComingSoon || (MasteryLocked && !Maxed && Level >= MaxLevel - 1);

    public int Gold { get; }

    /// <summary>Price of the next level (meaningless when maxed).</summary>
    public int Price { get; }

    public bool Maxed => Level >= MaxLevel;

    public bool MasteryRevealed => Level >= MasteryRevealLevel;

    /// <summary>Enough gold for the next level (whether or not it can be bought: locked or maxed is separate).</summary>
    public bool CanAfford => Gold >= Price;

    /// <summary>The next level can be bought right now.</summary>
    public bool CanBuy => Check == BuyResult.Ok;

    public BuyResult Check =>
        !Unlocked || NotForSale ? BuyResult.Locked
        : Maxed ? BuyResult.Maxed
        : Gold < Price ? BuyResult.TooExpensive
        : BuyResult.Ok;

    public static ButtonView For(EnchantmentDef def, Progress progress, bool unlocked, int gold, int price) =>
        new(progress.Level(def.Id), def.MaxLevel, def.MasteryRevealLevel, unlocked, gold, price, def.ComingSoon, def.MasteryLocked);
}
