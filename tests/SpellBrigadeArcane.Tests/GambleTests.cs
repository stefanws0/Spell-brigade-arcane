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
    public void ButtonText_ShowsChanceAndGamblesLeft() =>
        Assert.Equal("Gamble 70% (3)", Gamble.ButtonText(Gamble.Common, false, 3));
}
