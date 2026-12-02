using System;
using SpellBrigadeArcane.Core;
using Xunit;

public class CoopBonusesTests
{
    [Fact]
    public void RoundTrips()
    {
        var b = new CoopBonuses(true, 12.5f, true, 25f, new[] { new CoopSpellBonus("Speed", 30f, true), new CoopSpellBonus("Range", 1.5f, false) });
        var back = CoopBonuses.Decode(b.Encode());
        Assert.NotNull(back);
        Assert.True(back!.LongShot);
        Assert.Equal(12.5f, back.MinionPercent);
        Assert.True(back.TaskmasterMastery);
        Assert.Equal(25f, back.TaskmasterPercent);
        Assert.Equal(2, back.SpellBonuses.Count);
        Assert.Equal(new CoopSpellBonus("Speed", 30f, true), back.SpellBonuses[0]);
        Assert.Equal(new CoopSpellBonus("Range", 1.5f, false), back.SpellBonuses[1]);
        Assert.Equal(b.Encode(), back.Encode());
    }

    [Fact]
    public void NoneRoundTripsAndHasNothing()
    {
        var back = CoopBonuses.Decode(CoopBonuses.None.Encode());
        Assert.NotNull(back);
        Assert.False(back!.Any);
        Assert.False(back.HasTaskmaster);
    }

    [Fact]
    public void TaskmasterLevelsAloneCount()
    {
        Assert.True(new CoopBonuses(false, 0f, false, 10f, Array.Empty<CoopSpellBonus>()).HasTaskmaster);
        Assert.True(new CoopBonuses(false, 0f, true, 0f, Array.Empty<CoopSpellBonus>()).HasTaskmaster);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("A0;L=1")]
    [InlineData("A1")]
    [InlineData("A1;M=abc")]
    [InlineData("A1;S=Speed:x:1")]
    [InlineData("A1;junk")]
    public void BadMessagesAreRefused(string? text) => Assert.Null(CoopBonuses.Decode(text));

    [Fact]
    public void NumbersAreClamped()
    {
        var back = CoopBonuses.Decode("A1;L=0;M=999999;T=0;P=-5;S=Speed:100000:1");
        Assert.NotNull(back);
        Assert.Equal(500f, back!.MinionPercent);
        Assert.Equal(0f, back.TaskmasterPercent);
        Assert.Equal(500f, back.SpellBonuses[0].Amount);
    }

    [Fact]
    public void UnknownKeysAreIgnored()
    {
        var back = CoopBonuses.Decode("A1;L=1;Z=whatever");
        Assert.NotNull(back);
        Assert.True(back!.LongShot);
    }
}
