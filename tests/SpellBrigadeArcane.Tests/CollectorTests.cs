namespace SpellBrigadeArcane.Tests;

using System.Numerics;
using SpellBrigadeArcane.Core;
using Xunit;

public class CollectorRulesTests
{
    [Theory]
    [InlineData(10f, 25f, 12.5f)]
    [InlineData(10f, 0f, 10f)]
    [InlineData(10f, -5f, 10f)]
    [InlineData(4f, 100f, 8f)]
    public void OrbValue_AddsThePercent(float value, float percent, float expected) =>
        Assert.Equal(expected, CollectorRules.OrbValue(value, percent), 4);

    [Fact]
    public void OrbValue_IgnoresBadInput()
    {
        Assert.Equal(10f, CollectorRules.OrbValue(10f, float.NaN));
        Assert.Equal(10f, CollectorRules.OrbValue(10f, float.PositiveInfinity));
        Assert.True(float.IsNaN(CollectorRules.OrbValue(float.NaN, 25f)));
    }
}

public class CollectorCapacityTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    [InlineData(6, 3)]
    public void Capacity_GrowsAtLevels3And5(int level, int expected) => Assert.Equal(expected, CollectorRules.Capacity(level));

    [Fact]
    public void Bird_CarriesOnlyItsCapacity()
    {
        var bird = new BirdBrain(new Vector3(0f, BirdBrain.Height, 0f), capacity: 1);
        var list = Enumerable.Range(1, 4).Select(i => new OrbSpot(i, new Vector3(8f + i * 0.5f, 0f, 0f))).ToList();
        var max = 0;
        for (var i = 0; i < 400; i++)
        {
            var step = bird.Tick(0.05f, Vector3.Zero, list);
            if (step.Picked is int p) list.RemoveAll(o => o.Key == p);
            max = Math.Max(max, bird.Carried.Count);
            if (step.Delivered) break;
        }

        Assert.Equal(1, max);
    }
}

public class BirdBrainTests
{
    private static readonly Vector3 Owner = Vector3.Zero;
    private const float Dt = 0.05f;

    private static BirdBrain Bird() => new(new Vector3(0f, BirdBrain.Height, 0f));

    /// <summary>Ticks until <paramref name="done"/> or 20 s; returns every step.</summary>
    private static List<BirdStep> Run(BirdBrain bird, IReadOnlyList<OrbSpot> orbs, Func<BirdBrain, bool> done, Func<int, IReadOnlyList<OrbSpot>>? orbsAt = null)
    {
        var steps = new List<BirdStep>();
        var list = orbs.ToList();
        for (var i = 0; i < 400 && !done(bird); i++)
        {
            var step = bird.Tick(Dt, Owner, orbsAt?.Invoke(i) ?? list);
            if (step.Picked is int picked) list.RemoveAll(o => o.Key == picked); // the game stops listing carried orbs as free
            steps.Add(step);
        }

        return steps;
    }

    [Fact]
    public void NoOrbs_CirclesTheOwner()
    {
        var bird = Bird();
        Run(bird, Array.Empty<OrbSpot>(), _ => false);
        Assert.Equal(BirdState.Idle, bird.State);
        Assert.InRange(Vector3.Distance(bird.Position, Owner + new Vector3(0f, BirdBrain.Height, 0f)), 0f, BirdBrain.OrbitRadius + 0.5f);
    }

    [Fact]
    public void FetchesAFarOrb_AndDeliversIt()
    {
        var bird = Bird();
        var steps = Run(bird, new[] { new OrbSpot(1, new Vector3(10f, 0f, 0f)) }, _ => false);
        Assert.Contains(steps, s => s.Picked == 1);
        Assert.Contains(steps, s => s.Delivered);
        Assert.True(steps.FindIndex(s => s.Picked == 1) < steps.FindIndex(s => s.Delivered));
    }

    [Fact]
    public void LeavesOrbsInsideTheOwnersReach_AndBeyondTheSearchRadius()
    {
        var bird = Bird();
        var orbs = new[]
        {
            new OrbSpot(1, new Vector3(BirdBrain.MinOrbDistance - 1f, 0f, 0f)),
            new OrbSpot(2, new Vector3(BirdBrain.SearchRadius + 5f, 0f, 0f)),
        };
        var steps = Run(bird, orbs, _ => false);
        Assert.DoesNotContain(steps, s => s.Picked != null);
        Assert.Equal(BirdState.Idle, bird.State);
    }

    [Fact]
    public void CarriesAtMostCapacityPerTrip()
    {
        var bird = Bird();
        var orbs = Enumerable.Range(1, 6).Select(i => new OrbSpot(i, new Vector3(8f + i * 0.5f, 0f, 0f))).ToArray();
        var maxCarried = 0;
        var list = orbs.ToList();
        for (var i = 0; i < 400; i++)
        {
            var step = bird.Tick(Dt, Owner, list);
            if (step.Picked is int p) list.RemoveAll(o => o.Key == p);
            maxCarried = Math.Max(maxCarried, bird.Carried.Count);
            if (step.Delivered) break;
        }

        Assert.Equal(BirdBrain.MaxCapacity, maxCarried);
    }

    [Fact]
    public void TargetGone_ReturnsWithWhatItHas()
    {
        var bird = Bird();
        var far = new OrbSpot(1, new Vector3(15f, 0f, 0f));
        // The orb disappears (a teammate took it) before the bird gets there.
        var steps = Run(bird, new[] { far }, _ => false, i => i < 5 ? new[] { far } : Array.Empty<OrbSpot>());
        Assert.DoesNotContain(steps, s => s.Picked != null);
        Assert.Equal(BirdState.Idle, bird.State);
    }

    [Fact]
    public void FarFromTheOwner_JumpsBack()
    {
        var bird = new BirdBrain(new Vector3(500f, 0f, 0f));
        bird.Tick(Dt, Owner, Array.Empty<OrbSpot>());
        Assert.InRange(Vector3.Distance(bird.Position, Owner), 0f, BirdBrain.Height + BirdBrain.OrbitRadius + 1f);
    }

    [Fact]
    public void ZeroOrNegativeTime_DoesNothing()
    {
        var bird = Bird();
        var before = bird.Position;
        Assert.Equal(default, bird.Tick(0f, Owner, new[] { new OrbSpot(1, new Vector3(10f, 0f, 0f)) }));
        Assert.Equal(before, bird.Position);
        Assert.Equal(BirdState.Idle, bird.State);
    }
}

public class SeventhTierTests
{
    private static readonly IReadOnlyList<EnchantmentDef> Defs = Catalog.Build();

    [Fact]
    public void Thresholds_Are12And16() 
    {
        Assert.Equal(12, Progress.UnlockThreshold(Catalog.SixthTier));
        Assert.Equal(16, Progress.UnlockThreshold(Catalog.SeventhTier));
    }

    [Fact]
    public void Masteries_CountsOneTierOnly()
    {
        var p = new Progress(Defs);
        for (var i = 0; i < 6; i++) p.TryBuy(ArcaneId.Volley, 1);
        for (var i = 0; i < 6; i++) p.TryBuy(ArcaneId.Collector, 1);
        p.TryBuy(ArcaneId.Reach, 1);
        Assert.Equal(1, p.Masteries(Catalog.SixthTier));
        Assert.Equal(1, p.Masteries(Catalog.SeventhTier));
        Assert.Equal(7, p.LevelsInTier(Catalog.SixthTier));
        Assert.Equal(6, p.LevelsInTier(Catalog.SeventhTier));
    }

    [Fact]
    public void CollectorMastery_IsNotForSaleButTheStatLevelsAre()
    {
        var def = Catalog.Get(Defs, ArcaneId.Collector);
        Assert.True(def.MasteryLocked);
        for (var level = 0; level < def.MaxLevel - 1; level++)
            Assert.Equal(BuyResult.Ok, new ButtonView(level, def.MaxLevel, def.MasteryRevealLevel, true, 99999, 10, false, true).Check);
        var last = new ButtonView(def.MaxLevel - 1, def.MaxLevel, def.MasteryRevealLevel, true, 99999, 10, false, true);
        Assert.Equal(BuyResult.Locked, last.Check);
        Assert.True(last.NotForSale);
        var maxed = new ButtonView(def.MaxLevel, def.MaxLevel, def.MasteryRevealLevel, true, 99999, 10, false, true);
        Assert.Equal(BuyResult.Maxed, maxed.Check); // an old save that already has it stays maxed
        Assert.False(Catalog.Get(Defs, ArcaneId.Gamble).MasteryLocked);
    }

    [Fact]
    public void ComingSoon_IsLockedEvenWhenUnlocked()
    {
        var p = new Progress(Defs);
        var view = ButtonView.For(Catalog.Get(Defs, ArcaneId.Minionmancer), p, unlocked: true, gold: 99999, price: 10);
        Assert.Equal(BuyResult.Locked, view.Check);
        Assert.False(view.CanBuy);
        var collector = ButtonView.For(Catalog.Get(Defs, ArcaneId.Collector), p, unlocked: true, gold: 99999, price: 10);
        Assert.Equal(BuyResult.Ok, collector.Check);
    }

    [Fact]
    public void RunBonuses_SkipTheModsOwnStats_ButModStatReadsThem()
    {
        Func<ArcaneId, int> levels = id => id == ArcaneId.Collector ? 6 : 0;
        Assert.Empty(RunBonuses.ForLevels(Defs, levels));
        Assert.Equal(25f, RunBonuses.ModStat(Defs, levels, CollectorRules.OrbValueStat), 4);
        Assert.Equal(0f, RunBonuses.ModStat(Defs, _ => 0, CollectorRules.OrbValueStat), 4);
    }

    [Fact]
    public void Save_RoundTripsTheSeventhTier()
    {
        var p = new Progress(Defs);
        p.TryBuy(ArcaneId.Collector, 432);
        var back = Progress.FromSave(Defs, p.ToSave(), out var excess, out var notes);
        Assert.Equal(1, back.Level(ArcaneId.Collector));
        Assert.Equal(0, excess);
        Assert.Empty(notes);
    }

    [Fact]
    public void TestLevels_AcceptTheCollector()
    {
        var levels = TestLevels.Parse("Collector=6", Catalog.DefaultMaxLevel, out var problems);
        Assert.Empty(problems);
        Assert.Equal(6, levels[ArcaneId.Collector]);
    }
}
