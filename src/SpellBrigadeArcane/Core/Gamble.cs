namespace SpellBrigadeArcane.Core;

using System;
using System.Collections.Generic;

/// <summary>
/// Gamble (tier 7, spec 30 Nov): a slot machine on the level-up shop. One pull of the lever spends one gamble and spins
/// every offered stat card like a reel; each card rolls on its own: a win moves it one rarity up (a Legendary's bonus
/// goes ×1.5 instead), a loss one rarity down (a Common turns into a dud worth nothing). Levels 1-5 give 1-5 pulls per
/// mission; the Mastery (Loaded Dice) adds 15% to every win chance. Pure logic; the shop side is Game/GambleShop.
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

    /// <summary>
    /// The outcome when the card has no version at the rarity <paramref name="outcome"/> steps to (the game has no
    /// Legendary Movement Speed, for one): that card's top rarity is treated like Legendary (a win is x1.5 on the
    /// same card) and its bottom like Common (a loss is a dud), so every stat card can play.
    /// </summary>
    public static GambleOutcome AtEdge(int rarity, GambleOutcome outcome) =>
        outcome.Won
            ? new GambleOutcome(true, rarity, LegendaryWinMultiplier, false)
            : new GambleOutcome(false, rarity, 0f, true);

    /// <summary>Reel cells a card scrolls through before it lands (the last cell is the result).</summary>
    public const int ReelCells = 18;

    /// <summary>When reel <paramref name="index"/> (0 = leftmost card) stops, in seconds after the pull.</summary>
    /// <remarks>
    /// Like a real slot machine the first reels stop quickly and the last one is stretched (1.5 / 2.2 / 3.4 s), so the
    /// tension builds on the last card; <see cref="TeaseSeconds"/> more when the reels before it all went up.
    /// </remarks>
    public static float StopTime(int index) => index <= 0 ? 1.5f : index == 1 ? 2.2f : 3.4f + 0.9f * (index - 2);

    /// <summary>Extra time the last reel keeps spinning when every reel before it won (a near jackpot).</summary>
    public const float TeaseSeconds = 0.5f;

    /// <summary>True when the last of <paramref name="outcomes"/> should be held: at least two before it, all won.</summary>
    public static bool Tease(IReadOnlyList<GambleOutcome> outcomes)
    {
        if (outcomes.Count < 3) return false;
        for (var i = 0; i < outcomes.Count - 1; i++)
            if (!outcomes[i].Won) return false;
        return true;
    }

    /// <summary>
    /// How far a reel has scrolled, in cells (0 at the pull, <paramref name="cells"/> - 1 when it lands at
    /// <paramref name="stopAt"/>): fast at first, easing out into the result like a slot machine reel.
    /// </summary>
    public static float ReelPosition(float elapsed, float stopAt, int cells)
    {
        if (!(stopAt > 0f) || cells < 2) return Math.Max(0, cells - 1);
        var u = Math.Clamp(elapsed / stopAt, 0f, 1f);
        // speed falls in a straight line from v0 to a quarter of it, so the reel still clicks over its last faces
        // and the result arrives with some speed (a cubic ease-out crawled for its last ~30 %: the reels looked
        // landed long before they stopped, which killed the tension on the last one)
        const float r = 0.35f;
        var v0 = 2f / (1f + r);
        var eased = v0 * u - v0 * (1f - r) * u * u / 2f;
        return eased * (cells - 1);
    }

    /// <summary>
    /// The rarities a reel shows on its way to <paramref name="result"/> (last cell): a shuffled run of all four,
    /// never the result right before the last cell, so the landing is a real change of colour.
    /// </summary>
    public static int[] ReelStrip(int start, int result, int cells, Random rng)
    {
        cells = Math.Max(2, cells);
        var strip = new int[cells];
        strip[0] = Math.Clamp(start, Common, Legendary);
        for (var i = 1; i < cells - 1; i++)
        {
            int r;
            do r = rng.Next(Common, Legendary + 1);
            while (r == strip[i - 1] || (i == cells - 2 && r == result));
            strip[i] = r;
        }

        strip[cells - 1] = Math.Clamp(result, Common, Legendary);
        return strip;
    }

    /// <summary>The headline after a pull, e.g. "2 up, 1 down", "x1.5! 1 up, 1 down" or "JACKPOT! 3 up".</summary>
    public static string Summary(IReadOnlyList<GambleOutcome> outcomes)
    {
        var up = 0;
        var down = 0;
        var jackpot = false;
        foreach (var o in outcomes)
        {
            if (o.Won) up++;
            else down++;
            if (o.Won && o.ValueMultiplier > 1f) jackpot = true;
        }

        var parts = new List<string>();
        if (up > 0) parts.Add($"{up} up");
        if (down > 0) parts.Add($"{down} down");
        var text = parts.Count == 0 ? "Nothing to gamble" : string.Join(", ", parts);
        // "JACKPOT" only for a clean sweep (every card up, at least three, or a x1.5 with no losses); a x1.5 in a
        // mixed pull is named as what it is
        if (down == 0 && (jackpot || up >= 3)) return "JACKPOT! " + text;
        return jackpot ? "x1.5! " + text : text;
    }

    /// <summary>The lever's label: "PULL (3)" plus the key, or "No pulls left".</summary>
    public static string LeverText(int left, string key) =>
        left > 0 ? $"PULL ({left}){(key.Length > 0 ? $" [{key}]" : "")}" : "No pulls left";

    /// <summary>The caption under the lever: "5 PULLS LEFT  [G]", "1 PULL LEFT", "NO PULLS LEFT".</summary>
    public static string LeverCaption(int left, string key) =>
        left <= 0 ? "NO PULLS LEFT" : $"{left} PULL{(left == 1 ? "" : "S")} LEFT{(key.Length > 0 ? $"  [{key}]" : "")}";

    /// <summary>A reel cell's caption for the landing: "UP", "DOWN", "x1.5" or "DUD".</summary>
    public static string LandingText(GambleOutcome o) =>
        o.Dud ? "DUD" : o.Won ? (o.ValueMultiplier > 1f ? "x1.5" : "UP") : "DOWN";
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
