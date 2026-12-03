namespace SpellBrigadeArcane.Core;

using System;

/// <summary>
/// Fitting the Enchantments grid (five game columns plus our two) left of the details text on narrower screens:
/// how much to shrink it, keeping its left edge where the game put it.
/// </summary>
public static class ShopFit
{
    /// <summary>Gap kept between the last column and the details text, as a share of the grid's width.</summary>
    public const float Margin = 0.02f;

    /// <summary>Never shrink below this, so the buttons stay readable on very small windows.</summary>
    public const float MinScale = 0.45f; // r26: 5:4 screens need about 0.5

    /// <summary>The scale (1 = as the game lays it out) that puts the grid's right edge at <paramref name="limit"/> minus a margin.</summary>
    public static float Scale(float left, float right, float limit)
    {
        var width = right - left;
        if (width <= 0f) return 1f;
        var room = limit - left - width * Margin;
        if (room >= width) return 1f;
        return Math.Max(MinScale, room / width);
    }

    /// <summary>Gap kept between the screen's left edge and the grid, as a share of the screen width.</summary>
    public const float ScreenMargin = 0.02f;

    /// <summary>
    /// Scale and new left edge so the grid sits between <paramref name="edge"/> (the screen's left edge plus a
    /// margin) and <paramref name="limit"/> (the details text, minus a margin). A grid that already fits stays put.
    /// </summary>
    public static (float Scale, float Left) Fit(float left, float right, float limit, float edge)
    {
        var width = right - left;
        if (width <= 0f) return (1f, left);
        var start = Math.Max(left, edge);
        var room = limit - start - width * Margin;
        if (room >= width) return (1f, start);
        // shrinking a lot: give up the game's left padding and start at the screen margin, for bigger buttons
        if (room / width < 0.8f && start > edge)
        {
            start = edge;
            room = limit - start - width * Margin;
        }

        return (Math.Max(MinScale, room / width), start);
    }

    /// <summary>How far to move something scaled by <paramref name="scale"/> around <paramref name="pivot"/> so that <paramref name="keep"/> stays put.</summary>
    public static float Shift(float keep, float pivot, float scale) => (keep - pivot) * (1f - scale);
}
