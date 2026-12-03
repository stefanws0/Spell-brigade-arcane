namespace SpellBrigadeArcane.Tests;

using SpellBrigadeArcane.Core;
using Xunit;

public class ShopFitTests
{
    [Fact]
    public void Fits_LeavesTheGridAlone() => Assert.Equal(1f, ShopFit.Scale(65f, 1200f, 1260f));

    [Fact]
    public void Overlap_ShrinksSoTheRightEdgeMeetsTheText()
    {
        // Stefan's screenshot: columns 65..1440, details text from 1255.
        var scale = ShopFit.Scale(65f, 1440f, 1255f);
        Assert.InRange(scale, 0.8f, 0.87f);
        var right = 65f + (1440f - 65f) * scale;
        Assert.True(right < 1255f);
        Assert.True(1255f - right <= (1440f - 65f) * ShopFit.Margin + 0.5f);
    }

    [Fact]
    public void TinyWindows_StopAtTheMinimum() => Assert.Equal(ShopFit.MinScale, ShopFit.Scale(0f, 1000f, 100f));

    [Fact]
    public void Shift_KeepsTheLeftEdge()
    {
        const float pivot = 900f, left = 65f, scale = 0.8f;
        var after = pivot + (left - pivot) * scale + ShopFit.Shift(left, pivot, scale);
        Assert.Equal(left, after, 3);
    }
}

public class GuardPoseTests
{
    [Theory]
    [InlineData(-1f, GuardPhase.Idle)]
    [InlineData(0.1f, GuardPhase.Out)]
    [InlineData(0.35f, GuardPhase.Kick)]
    [InlineData(0.8f, GuardPhase.Back)]
    [InlineData(1.2f, GuardPhase.Idle)]
    public void Phases(float t, GuardPhase phase) => Assert.Equal(phase, TaskmasterRules.GuardPose(t).Phase);

    [Fact]
    public void Out_StartsAtThePostAndArrives()
    {
        Assert.Equal(0f, TaskmasterRules.GuardPose(0f).Travel, 3);
        Assert.True(TaskmasterRules.GuardPose(0.299f).Travel > 0.99f);
    }

    [Fact]
    public void Kick_LungesAndSquashes()
    {
        var mid = TaskmasterRules.GuardPose(0.375f);
        Assert.True(mid.Lunge > 0.5f);
        Assert.True(mid.Squash.Y < 0.9f && mid.Squash.X > 1f);
    }
}

public class ShopFitBothEdgesTests
{
    [Fact]
    public void OffTheLeft_IsMovedOnScreenAndShrunk()
    {
        // r25 at 1440x900: grid -260..850, text at 919
        var (scale, left) = ShopFit.Fit(-260f, 850f, 919f, 28.8f);
        Assert.Equal(28.8f, left, 2);
        var right = left + (850f + 260f) * scale;
        Assert.True(right < 919f);
        Assert.True(scale > 0.7f && scale < 0.85f);
    }

    [Fact]
    public void AlreadyFits_StaysPut()
    {
        var (scale, left) = ShopFit.Fit(65f, 1200f, 1260f, 37f);
        Assert.Equal(1f, scale);
        Assert.Equal(65f, left);
    }
}
