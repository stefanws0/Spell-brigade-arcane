namespace SpellBrigadeArcane.Tests;

using SpellBrigadeArcane.Core;
using Xunit;

public class TierSevenTests
{
    [Theory]
    [InlineData(0, 1f)]
    [InlineData(1, 1.1f)]
    [InlineData(5, 1.5f)]
    [InlineData(9, 1.5f)]
    [InlineData(-3, 1f)]
    public void StackMultiplier_IsTenPercentPerStackUpToFive(int stacks, float expected) =>
        Assert.Equal(expected, TierSeven.StackMultiplier(stacks), 4);

    [Fact]
    public void ScaleHit_MinionBonusOnlyForMinionHits()
    {
        Assert.Equal(130f, TierSeven.ScaleHit(100f, true, 30f, false, 25f, 0), 3);
        Assert.Equal(100f, TierSeven.ScaleHit(100f, false, 30f, false, 25f, 0), 3);
    }

    [Fact]
    public void ScaleHit_EliteBonusOnlyOnElites()
    {
        Assert.Equal(125f, TierSeven.ScaleHit(100f, false, 30f, true, 25f, 0), 3);
    }

    [Fact]
    public void ScaleHit_StacksMultiply()
    {
        // 100 × 1.3 (minion) × 1.25 (elite) × 1.5 (5 stacks)
        Assert.Equal(243.75f, TierSeven.ScaleHit(100f, true, 30f, true, 25f, 5), 2);
    }

    [Fact]
    public void ScaleHit_StacksIgnoredForNonMinionHits() =>
        Assert.Equal(100f, TierSeven.ScaleHit(100f, false, 0f, false, 0f, 5), 3);

    [Theory]
    [InlineData(0f)]
    [InlineData(-5f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void ScaleHit_LeavesBadAmountsAlone(float amount) =>
        Assert.Equal(amount, TierSeven.ScaleHit(amount, true, 30f, true, 25f, 5));

    [Fact]
    public void ScaleHit_NeverLowersAHit() =>
        Assert.Equal(100f, TierSeven.ScaleHit(100f, true, -50f, true, float.NaN, 0), 3);

    [Theory]
    [InlineData(0, 0f)]
    [InlineData(1, 3f)]
    [InlineData(20, 60f)]
    [InlineData(35, 60f)]
    [InlineData(-2, 0f)]
    public void TrophyPercent_IsThreePerTrophyUpToTwenty(int trophies, float expected) =>
        Assert.Equal(expected, TierSeven.TrophyPercent(trophies), 3);

    [Fact]
    public void ScaleHit_TrophiesBoostEveryHit()
    {
        Assert.Equal(115f, TierSeven.ScaleHit(100f, false, 0f, false, 0f, 0, trophies: 5), 3);
        // 100 × 1.15 (trophies) × 1.25 (elite)
        Assert.Equal(143.75f, TierSeven.ScaleHit(100f, false, 0f, true, 25f, 0, trophies: 5), 2);
    }

    [Theory]
    [InlineData("EliteTeethyWorm", true)]
    [InlineData("EliteBuffer", true)]
    [InlineData("Crablodon", false)]
    [InlineData(null, false)]
    public void IsEliteType(string? type, bool expected) => Assert.Equal(expected, TierSeven.IsEliteType(type));

    [Fact]
    public void Nearest_PicksClosestWithinReach()
    {
        var candidates = new[] { (1, 3f, 0f), (2, 1f, 1f), (3, 10f, 0f) };
        Assert.Equal(2, TierSeven.Nearest(0f, 0f, candidates, 4f));
    }

    [Fact]
    public void Nearest_SkipsExcludedAndFarOnes()
    {
        var candidates = new[] { (1, 0.5f, 0f), (2, 5f, 0f) };
        Assert.Null(TierSeven.Nearest(0f, 0f, candidates, 4f, exclude: 1));
    }

    [Fact]
    public void Stacks_CapAndForgetGoneMinions()
    {
        var stacks = new BloodthirstStacks();
        for (var i = 0; i < 8; i++) stacks.AddKill(7);
        stacks.AddKill(9);
        Assert.Equal(TierSeven.MaxStacks, stacks.Get(7));
        stacks.KeepOnly(new HashSet<int> { 9 });
        Assert.Equal(0, stacks.Get(7));
        Assert.Equal(1, stacks.Get(9));
    }
}
