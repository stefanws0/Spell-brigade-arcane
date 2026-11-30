namespace SpellBrigadeArcane.Tests;

using SpellBrigadeArcane.Core;
using Xunit;

public class GambleTests
{
    [Theory]
    [InlineData(Gamble.Common, false, 0.70f)]
    [InlineData(Gamble.Rare, false, 0.50f)]
    [InlineData(Gamble.Epic, false, 0.35f)]
    [InlineData(Gamble.Legendary, false, 0.25f)]
    [InlineData(Gamble.Common, true, 0.85f)]
    [InlineData(Gamble.Rare, true, 0.65f)]
    [InlineData(Gamble.Epic, true, 0.50f)]
    [InlineData(Gamble.Legendary, true, 0.40f)]
    public void WinChance_MatchesTheSpec(int rarity, bool loadedDice, float expected) =>
        Assert.Equal(expected, Gamble.WinChance(rarity, loadedDice), 4);

    [Theory]
    [InlineData(Gamble.Common, Gamble.Rare)]
    [InlineData(Gamble.Rare, Gamble.Epic)]
    [InlineData(Gamble.Epic, Gamble.Legendary)]
    public void Win_MovesUpOneRarity(int from, int to)
    {
        var o = Gamble.Resolve(from, false, 0.0, false);
        Assert.True(o.Won);
        Assert.Equal(to, o.Rarity);
        Assert.Equal(1f, o.ValueMultiplier);
        Assert.False(o.Dud);
    }

    [Fact]
    public void Win_OnLegendary_MultipliesTheBonus()
    {
        var o = Gamble.Resolve(Gamble.Legendary, false, 0.1, false);
        Assert.True(o.Won);
        Assert.Equal(Gamble.Legendary, o.Rarity);
        Assert.Equal(1.5f, o.ValueMultiplier);
    }

    [Theory]
    [InlineData(Gamble.Legendary, Gamble.Epic)]
    [InlineData(Gamble.Epic, Gamble.Rare)]
    [InlineData(Gamble.Rare, Gamble.Common)]
    public void Loss_MovesDownOneRarity(int from, int to)
    {
        var o = Gamble.Resolve(from, false, 0.99, false);
        Assert.False(o.Won);
        Assert.Equal(to, o.Rarity);
        Assert.False(o.Dud);
    }

    [Fact]
    public void Loss_OnCommon_MakesADud()
    {
        var o = Gamble.Resolve(Gamble.Common, false, 0.99, false);
        Assert.True(o.Dud);
        Assert.Equal(0f, o.ValueMultiplier);
        Assert.Equal(Gamble.Common, o.Rarity);
    }

    [Fact]
    public void Dud_CanWinBackToRare()
    {
        var o = Gamble.Resolve(Gamble.Common, true, 0.0, false);
        Assert.True(o.Won);
        Assert.Equal(Gamble.Rare, o.Rarity);
        Assert.False(o.Dud);
    }

    [Fact]
    public void LoadedDice_TurnsABorderlineLossIntoAWin()
    {
        Assert.False(Gamble.Resolve(Gamble.Rare, false, 0.6, false).Won);
        Assert.True(Gamble.Resolve(Gamble.Rare, false, 0.6, true).Won);
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(1f, 1)]
    [InlineData(2.9999f, 3)]
    [InlineData(5f, 5)]
    [InlineData(9f, 5)]
    [InlineData(-1f, 0)]
    [InlineData(float.NaN, 0)]
    public void Charges_AreClampedToZeroToFive(float stat, int expected) => Assert.Equal(expected, Gamble.Charges(stat));

    [Fact]
    public void ChargeCounter_UsesAndRefunds()
    {
        var c = new GambleCharges();
        c.Reset(2);
        Assert.True(c.TryUse());
        Assert.True(c.TryUse());
        Assert.False(c.TryUse());
        c.Refund();
        Assert.Equal(1, c.Left);
    }

    [Fact]
    public void Reels_StopLeftToRight()
    {
        Assert.True(Gamble.StopTime(0) > 0.5f);
        Assert.True(Gamble.StopTime(1) > Gamble.StopTime(0));
        Assert.True(Gamble.StopTime(2) > Gamble.StopTime(1));
    }

    [Fact]
    public void ReelPosition_StartsAtZeroAndLandsOnTheLastCell()
    {
        Assert.Equal(0f, Gamble.ReelPosition(0f, 2f, 14), 4);
        Assert.Equal(13f, Gamble.ReelPosition(2f, 2f, 14), 4);
        Assert.Equal(13f, Gamble.ReelPosition(5f, 2f, 14), 4);
        var prev = -1f;
        for (var t = 0f; t <= 2f; t += 0.05f)
        {
            var p = Gamble.ReelPosition(t, 2f, 14);
            Assert.True(p >= prev);
            prev = p;
        }
    }

    [Fact]
    public void ReelPosition_StillMovesRightBeforeItStops()
    {
        // 0.3 s before a 3.4 s stop the reel is still most of a face away from the result
        Assert.True(Gamble.ReelPosition(3.1f, 3.4f, Gamble.ReelCells) < Gamble.ReelCells - 1.7f);
    }

    [Fact]
    public void ReelPosition_SlowsDownBeforeLanding()
    {
        var early = Gamble.ReelPosition(0.2f, 2f, 14) - Gamble.ReelPosition(0f, 2f, 14);
        var late = Gamble.ReelPosition(2f, 2f, 14) - Gamble.ReelPosition(1.8f, 2f, 14);
        Assert.True(early > late * 2.5f);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 3)]
    public void ReelStrip_StartsAtTheCardAndEndsOnTheResult(int start, int result)
    {
        var rng = new Random(7);
        for (var n = 0; n < 50; n++)
        {
            var strip = Gamble.ReelStrip(start, result, 14, rng);
            Assert.Equal(14, strip.Length);
            Assert.Equal(start, strip[0]);
            Assert.Equal(result, strip[^1]);
            Assert.NotEqual(result, strip[^2]);
            for (var i = 1; i < strip.Length - 1; i++) Assert.NotEqual(strip[i - 1], strip[i]);
            Assert.All(strip, r => Assert.InRange(r, Gamble.Common, Gamble.Legendary));
        }
    }

    [Fact]
    public void Summary_CountsUpsAndDowns()
    {
        var up = Gamble.Resolve(Gamble.Common, false, 0.0, false);
        var down = Gamble.Resolve(Gamble.Rare, false, 0.99, false);
        var jackpot = Gamble.Resolve(Gamble.Legendary, false, 0.0, false);
        Assert.Equal("2 up, 1 down", Gamble.Summary(new[] { up, down, up }));
        Assert.Equal("1 down", Gamble.Summary(new[] { down }));
        Assert.Equal("JACKPOT! 2 up", Gamble.Summary(new[] { jackpot, up }));
        Assert.Equal("x1.5! 1 up, 1 down", Gamble.Summary(new[] { jackpot, down }));
        Assert.Equal("JACKPOT! 3 up", Gamble.Summary(new[] { up, up, up }));
        Assert.Equal("2 up", Gamble.Summary(new[] { up, up }));
    }

    [Fact]
    public void Tease_HoldsTheLastReelOnlyAfterAllWins()
    {
        var up = Gamble.Resolve(Gamble.Common, false, 0.0, false);
        var down = Gamble.Resolve(Gamble.Rare, false, 0.99, false);
        Assert.True(Gamble.Tease(new[] { up, up, down }));
        Assert.False(Gamble.Tease(new[] { up, down, up }));
        Assert.False(Gamble.Tease(new[] { up, up }));
        Assert.True(Gamble.StopTime(2) - Gamble.StopTime(1) > Gamble.StopTime(1) - Gamble.StopTime(0)); // the last reel is stretched
    }

    [Fact]
    public void LeverCaption_ShowsPullsLeftAndKey()
    {
        Assert.Equal("3 PULLS LEFT  [G]", Gamble.LeverCaption(3, "G"));
        Assert.Equal("1 PULL LEFT", Gamble.LeverCaption(1, ""));
        Assert.Equal("NO PULLS LEFT", Gamble.LeverCaption(0, "G"));
    }

    [Fact]
    public void LeverText_ShowsPullsLeftAndKey()
    {
        Assert.Equal("PULL (3) [G]", Gamble.LeverText(3, "G"));
        Assert.Equal("PULL (1)", Gamble.LeverText(1, ""));
        Assert.Equal("No pulls left", Gamble.LeverText(0, "G"));
    }

    [Fact]
    public void LandingText_NamesTheResult()
    {
        Assert.Equal("UP", Gamble.LandingText(Gamble.Resolve(Gamble.Rare, false, 0.0, false)));
        Assert.Equal("DOWN", Gamble.LandingText(Gamble.Resolve(Gamble.Rare, false, 0.99, false)));
        Assert.Equal("x1.5", Gamble.LandingText(Gamble.Resolve(Gamble.Legendary, false, 0.0, false)));
        Assert.Equal("DUD", Gamble.LandingText(Gamble.Resolve(Gamble.Common, false, 0.99, false)));
    }

    [Fact]
    public void AtEdge_TopRarityWinsTimesOneAndAHalf_BottomLosesToADud()
    {
        var win = Gamble.AtEdge(Gamble.Epic, Gamble.Resolve(Gamble.Epic, false, 0.0, false));
        Assert.True(win.Won);
        Assert.Equal(Gamble.Epic, win.Rarity);
        Assert.Equal(Gamble.LegendaryWinMultiplier, win.ValueMultiplier);
        Assert.False(win.Dud);
        var loss = Gamble.AtEdge(Gamble.Rare, Gamble.Resolve(Gamble.Rare, false, 0.999, false));
        Assert.False(loss.Won);
        Assert.Equal(Gamble.Rare, loss.Rarity);
        Assert.True(loss.Dud);
    }
}
