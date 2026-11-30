namespace SpellBrigadeArcane.Core;

using System;

/// <summary>
/// Gamble (tier 7, spec 30 Nov): spend a gamble on an offered level-up stat card. A win moves the card one rarity up
/// (a Legendary's bonus goes ×1.5 instead), a loss one rarity down (a Common turns into a dud worth nothing). Levels 1-5
/// give 1-5 gambles per mission; the Mastery (Loaded Dice) adds 15% to every win chance. Pure logic; the shop side is
/// Game/GambleShop.
/// </summary>
public static class Gamble
{
    /// <summary>Gamble's stat levels: the mod's own stat, a count of gambles per mission.</summary>
    public const string ChargesStat = "GambleCharges";

    /// <summary>Gambles per mission at the last stat level.</summary>
    public const int MaxCharges = 5;

    /// <summary>Loaded Dice: added to every win chance, as a fraction.</summary>
    public const float MasteryBonus = 0.15f;

    /// <summary>A won gamble on a Legendary card multiplies its bonus by this.</summary>
    public const float LegendaryWinMultiplier = 1.5f;

    /// <summary>The game's rarities in order (same order as its RarityType).</summary>
    public const int Common = 0, Rare = 1, Epic = 2, Legendary = 3;

    private static readonly float[] BaseChance = { 0.70f, 0.50f, 0.35f, 0.25f };

    /// <summary>Gambles for the mission from the level stat (0-5, rounded).</summary>
    public static int Charges(float statValue) =>
        float.IsFinite(statValue) ? Math.Clamp((int)Math.Round(statValue), 0, MaxCharges) : 0;

    /// <summary>The chance (0-1) that a gamble on a card of this rarity wins.</summary>
    public static float WinChance(int rarity, bool loadedDice)
    {
        var chance = BaseChance[Math.Clamp(rarity, Common, Legendary)];
        if (loadedDice) chance += MasteryBonus;
        return Math.Clamp(chance, 0f, 1f);
    }

    /// <summary>
    /// The outcome of one gamble on a card of <paramref name="rarity"/>. <paramref name="roll"/> is a uniform number in
    /// [0, 1): below the win chance wins. A dud (a Common that already lost) can still win back to Rare.
    /// </summary>
    public static GambleOutcome Resolve(int rarity, bool isDud, double roll, bool loadedDice)
    {
        rarity = Math.Clamp(rarity, Common, Legendary);
        var won = roll < WinChance(rarity, loadedDice);
        if (won)
        {
            if (isDud) return new GambleOutcome(true, Rare, 1f, false);
            return rarity == Legendary
                ? new GambleOutcome(true, Legendary, LegendaryWinMultiplier, false)
                : new GambleOutcome(true, rarity + 1, 1f, false);
        }

        return rarity == Common
            ? new GambleOutcome(false, Common, 0f, true)
            : new GambleOutcome(false, rarity - 1, 1f, false);
    }

    /// <summary>Short text for the Gamble button: chance and gambles left, e.g. "Gamble 70% (3)".</summary>
    public static string ButtonText(int rarity, bool loadedDice, int left) =>
        FormattableString.Invariant($"Gamble {WinChance(rarity, loadedDice) * 100f:0}% ({left})");
}

/// <summary>
/// What one gamble did. <see cref="ValueMultiplier"/> is applied to the bonus of the card found at
/// <see cref="Rarity"/>: 1 for a plain rarity step, 1.5 for a Legendary win (on the card's own bonus), 0 for a dud.
/// </summary>
public readonly struct GambleOutcome
{
    public GambleOutcome(bool won, int rarity, float valueMultiplier, bool dud)
    {
        Won = won;
        Rarity = rarity;
        ValueMultiplier = valueMultiplier;
        Dud = dud;
    }

    public bool Won { get; }

    public int Rarity { get; }

    public float ValueMultiplier { get; }

    public bool Dud { get; }
}

/// <summary>The gambles left this mission.</summary>
public sealed class GambleCharges
{
    public int Left { get; private set; }

    public void Reset(int charges) => Left = Math.Max(0, charges);

    /// <summary>Uses one gamble; false when none are left.</summary>
    public bool TryUse()
    {
        if (Left <= 0) return false;
        Left--;
        return true;
    }

    /// <summary>Gives a gamble back (the card could not be changed after all).</summary>
    public void Refund() => Left++;
}
