namespace SpellBrigadeArcane.Tests;

using System;
using System.Linq;
using SpellBrigadeArcane.Core;
using Xunit;

public class TaskmasterTests
{
    [Fact]
    public void Hotkeys_AreAlt1ToAlt0_OnePerUpgrade()
    {
        var digits = TaskmasterRules.HotkeyOrder.Select(TaskmasterRules.HotkeyDigit).ToArray();
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 0 }, digits);
        Assert.Equal(Enum.GetValues<TaskUpgrade>().OrderBy(u => u), TaskmasterRules.HotkeyOrder.OrderBy(u => u));
    }

    [Theory]
    [InlineData("Capture", TaskUpgrade.Capture)]
    [InlineData("PetrifiedEnemies", TaskUpgrade.Petrified)]
    [InlineData("Herding", TaskUpgrade.Herding)]
    [InlineData("Order", TaskUpgrade.Order)]
    public void ForObjective_MapsTheGameNames(string name, TaskUpgrade expected)
    {
        Assert.Equal(expected, TaskmasterRules.ForObjective(name));
        Assert.Equal(name, TaskmasterRules.ObjectiveName(expected));
    }

    [Fact]
    public void ForObjective_EndBossAndUnknown_HaveNoUpgrade()
    {
        Assert.Null(TaskmasterRules.ForObjective("EndBoss"));
        Assert.Null(TaskmasterRules.ForObjective("Banana"));
    }

    [Theory]
    [InlineData(25f, 1.25f)]
    [InlineData(0f, 1f)]
    [InlineData(-10f, 1f)]
    [InlineData(float.NaN, 1f)]
    [InlineData(float.PositiveInfinity, 1f)]
    public void Factor_FromPercent(float percent, float expected) => Assert.Equal(expected, TaskmasterRules.Factor(percent), 4);

    [Fact]
    public void FollowSpeed_StacksLevelsAndMastery()
    {
        Assert.Equal(5f, TaskmasterRules.FollowSpeed(4f, 25f, false), 4);
        Assert.Equal(7.5f, TaskmasterRules.FollowSpeed(4f, 25f, true), 4);
        Assert.Equal(4f, TaskmasterRules.FollowSpeed(4f, 0f, false), 4);
    }

    [Fact]
    public void BiteDamage_GrowsWithBitersUpToTheCap()
    {
        Assert.Equal(1000f * 0.006f, TaskmasterRules.BiteDamage(1000f, 1, 1f), 3);
        Assert.Equal(1000f * 0.025f, TaskmasterRules.BiteDamage(1000f, 8, 1f), 3);
        Assert.Equal(0f, TaskmasterRules.BiteDamage(1000f, 0, 1f));
        Assert.Equal(0f, TaskmasterRules.BiteDamage(float.NaN, 3, 1f));
    }

    [Fact]
    public void Petrifies_RespectsChanceAndCap()
    {
        Assert.True(TaskmasterRules.Petrifies(0.1, 0));
        Assert.False(TaskmasterRules.Petrifies(0.5, 0));
        Assert.False(TaskmasterRules.Petrifies(0.0, TaskmasterRules.MaxStatuesPerObjective));
    }

    [Fact]
    public void PenSpot_IsInsideThePenOnTheEntrySide()
    {
        for (var i = 0; i <= 10; i++)
        {
            var (x, z) = TaskmasterRules.PenSpot(20f, 0f, 0f, 0f, 10f, i / 10f, 1f - i / 10f);
            var d = TaskmasterRules.Distance(0f, 0f, x, z);
            Assert.InRange(d, 1.49f, 4.51f);
            Assert.True(x > 0f, "stays on the side the llama came in from");
        }
    }

    [Fact]
    public void ShareDamage_ToughTakesLess()
    {
        Assert.Equal(15f, TaskmasterRules.ShareDamage(100f, 0.15f, false), 4);
        Assert.Equal(15f * TaskmasterRules.ToughShareFactor, TaskmasterRules.ShareDamage(100f, 0.15f, true), 4);
        Assert.Equal(0f, TaskmasterRules.ShareDamage(-1f, 0.15f, false));
    }

    [Fact]
    public void SegmentDistance_And_Direction()
    {
        Assert.Equal(1f, TaskmasterRules.SegmentDistance(5f, 1f, 0f, 0f, 10f, 0f), 4);
        Assert.Equal(5f, TaskmasterRules.SegmentDistance(15f, 0f, 0f, 0f, 10f, 0f), 4);
        Assert.Equal(2f, TaskmasterRules.SegmentDistance(0f, 2f, 0f, 0f, 0f, 0f), 4);
        Assert.Equal((0f, 0f), TaskmasterRules.Direction(1f, 1f, 1f, 1f));
        var (dx, dz) = TaskmasterRules.Direction(0f, 0f, 3f, 4f);
        Assert.Equal(0.6f, dx, 4);
        Assert.Equal(0.8f, dz, 4);
    }

    [Fact]
    public void CrabSpot_IsBehindTheCore()
    {
        // zone at the origin, core at (10, 0): crabs wait beyond x = 10
        for (var i = 0; i < 2; i++)
        {
            var (x, _) = TaskmasterRules.CrabSpot(10f, 0f, 0f, 0f, i, 2, 2f);
            Assert.True(x > 10f);
        }
    }

    [Fact]
    public void Cooldowns_WaitTheirInterval()
    {
        var c = new Cooldowns();
        Assert.True(c.TryUse(1, 0f, 2f));
        Assert.False(c.TryUse(1, 1f, 2f));
        Assert.True(c.TryUse(2, 1f, 2f));
        Assert.True(c.TryUse(1, 2f, 2f));
        c.Clear();
        Assert.Equal(0, c.Count);
    }

    [Fact]
    public void FenceChain_LinksCorrectPillarsAndResetsOnWrong()
    {
        var f = new FenceChain();
        Assert.False(f.Correct(0));
        Assert.False(f.Correct(0));
        Assert.True(f.Correct(2));
        Assert.True(f.Correct(1));
        Assert.Equal(new[] { (0, 2), (2, 1) }, f.Links().ToArray());
        f.Wrong();
        Assert.Equal(0, f.LinkCount);
    }

    [Fact]
    public void Switches_MasteryTurnsAllOn()
    {
        var s = new TaskSwitches();
        Assert.False(s.IsOn(TaskUpgrade.Hunt, false));
        Assert.True(s.IsOn(TaskUpgrade.Hunt, true));
        Assert.True(s.Toggle(TaskUpgrade.Hunt));
        Assert.True(s.IsOn(TaskUpgrade.Hunt, false));
        Assert.True(s.Any);
        Assert.False(s.Toggle(TaskUpgrade.Hunt));
        Assert.False(s.Any);
    }
}
