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
    public void CollectorMastery_Magpie_IsForSale()
    {
        var def = Catalog.Get(Defs, ArcaneId.Collector);
        Assert.False(def.MasteryLocked);
        Assert.Equal("Magpie", def.MasteryName);
        var last = new ButtonView(def.MaxLevel - 1, def.MaxLevel, def.MasteryRevealLevel, true, 99999, 10, false, false);
        Assert.Equal(BuyResult.Ok, last.Check);
    }

    [Theory]
    [InlineData(1.5f, 1.5f)]   // a factor
    [InlineData(0.75f, 1.75f)] // a bonus
    [InlineData(100f, 2f)]     // a percent
    [InlineData(0f, 1.5f)]
    [InlineData(float.NaN, 1.5f)]
    [InlineData(40f, 1.5f)]    // +40% is floored at 1.5x
    [InlineData(300f, 4f)]
    public void CritMultiplier_ReadsEveryWayTheGameWritesIt(float critDamage, float expected)
    {
        Assert.Equal(expected, CollectorRules.CritMultiplier(critDamage), 3);
    }

    [Fact]
    public void Bird_DivesOntoTheTarget_AndStrikes()
    {
        var owner = new System.Numerics.Vector3(0f, 0f, 0f);
        var brain = new BirdBrain(owner + new System.Numerics.Vector3(0f, BirdBrain.Height, 0f));
        var target = new System.Numerics.Vector3(12f, 0f, 0f);
        Assert.True(brain.Dive(target));
        Assert.Equal(BirdState.Diving, brain.State);
        var struck = false;
        for (var i = 0; i < 300 && !struck; i++) struck = brain.Tick(1f / 60f, owner, System.Array.Empty<OrbSpot>()).Struck;
        Assert.True(struck);
        Assert.Equal(BirdState.Idle, brain.State);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(37)]
    [InlineData(71)]
    [InlineData(113)]
    [InlineData(160)]
    [InlineData(211)]
    public void Bird_DivesFromHighAndFast_DoesNotCircleTheTarget(int loiterTicks)
    {
        // r32: the bird ended a dive 8 m from an elite, circling it at speed
        var owner = new System.Numerics.Vector3(30f, 0f, -3f);
        var brain = new BirdBrain(owner + new System.Numerics.Vector3(0f, 5f, 0f)) { Ground = (_, _) => 0f };
        for (var i = 0; i < loiterTicks; i++) brain.Tick(1f / 60f, owner, System.Array.Empty<OrbSpot>());
        var target = new System.Numerics.Vector3(22f, 0.05f, -3f);
        Assert.True(brain.Dive(target));
        var struck = false;
        var trace = new System.Text.StringBuilder();
        var ticks = 0;
        for (; ticks < 600 && !struck && brain.State == BirdState.Diving; ticks++)
        {
            struck = brain.Tick(1f / 60f, owner, System.Array.Empty<OrbSpot>()).Struck;
            if (ticks % 15 == 0) trace.Append($" {brain.Position.X:0.0},{brain.Position.Y:0.0},{brain.Position.Z:0.0}@{brain.Airspeed:0}");
        }

        Assert.True(struck, $"bird ended at {brain.Position}, {brain.State} after {ticks} ticks:{trace}");
    }

    [Fact]
    public void Bird_DoesNotDiveWhileCarrying()
    {
        var owner = new System.Numerics.Vector3(0f, 0f, 0f);
        var brain = new BirdBrain(owner + new System.Numerics.Vector3(0f, BirdBrain.Height, 0f));
        var orb = new OrbSpot(1, new System.Numerics.Vector3(8f, 0f, 0f));
        for (var i = 0; i < 400 && brain.Carried.Count == 0; i++) brain.Tick(1f / 60f, owner, new[] { orb });
        Assert.NotEmpty(brain.Carried);
        Assert.False(brain.Dive(new System.Numerics.Vector3(-10f, 0f, 0f)));
    }

    [Fact]
    public void CanDive_NeedsMasteryCooldownAndAnIdleBird()
    {
        Assert.True(CollectorRules.CanDive(true, 20f, 12f, true));
        Assert.False(CollectorRules.CanDive(false, 20f, 12f, true));
        Assert.False(CollectorRules.CanDive(true, 10f, 12f, true));
        Assert.False(CollectorRules.CanDive(true, 20f, 12f, false));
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

public class BirdReturnNowTests
{
    [Fact]
    public void ReturnNow_OnlyWhenFetchingWithSomething()
    {
        var brain = new SpellBrigadeArcane.Core.BirdBrain(System.Numerics.Vector3.Zero);
        brain.ReturnNow();
        Xunit.Assert.Equal(SpellBrigadeArcane.Core.BirdState.Idle, brain.State);
    }
}

public class BirdPotionFirstTests
{
    [Fact]
    public void PotionTurningUp_TakesOverFromAnOrb()
    {
        var brain = new SpellBrigadeArcane.Core.BirdBrain(new System.Numerics.Vector3(0f, 3f, 0f));
        var owner = System.Numerics.Vector3.Zero;
        var orb = new SpellBrigadeArcane.Core.OrbSpot(1, new System.Numerics.Vector3(6f, 0f, 0f));
        brain.Tick(0.02f, owner, new[] { orb });
        Xunit.Assert.Equal(SpellBrigadeArcane.Core.BirdState.Fetching, brain.State);
        Xunit.Assert.Equal(1, brain.Target);
        var potion = new SpellBrigadeArcane.Core.OrbSpot(2, new System.Numerics.Vector3(-15f, 0f, 0f), Potion: true);
        brain.Tick(0.02f, owner, new[] { orb, potion });
        Xunit.Assert.Equal(2, brain.Target);
    }

    [Fact]
    public void Idle_PicksAFarPotionOverANearOrb()
    {
        var brain = new SpellBrigadeArcane.Core.BirdBrain(new System.Numerics.Vector3(0f, 3f, 0f));
        var orb = new SpellBrigadeArcane.Core.OrbSpot(1, new System.Numerics.Vector3(5f, 0f, 0f));
        var potion = new SpellBrigadeArcane.Core.OrbSpot(2, new System.Numerics.Vector3(0f, 0f, 18f), Potion: true);
        brain.Tick(0.02f, System.Numerics.Vector3.Zero, new[] { orb, potion });
        Xunit.Assert.Equal(2, brain.Target);
    }
}

public class BirdDiveWhileFetchingTests
{
    [Fact]
    public void EmptyHandedFetchingBird_CanDive()
    {
        var brain = new SpellBrigadeArcane.Core.BirdBrain(new System.Numerics.Vector3(0f, 3f, 0f));
        var orb = new SpellBrigadeArcane.Core.OrbSpot(1, new System.Numerics.Vector3(8f, 0f, 0f));
        brain.Tick(0.02f, System.Numerics.Vector3.Zero, new[] { orb });
        Xunit.Assert.Equal(SpellBrigadeArcane.Core.BirdState.Fetching, brain.State);
        Xunit.Assert.True(brain.Dive(new System.Numerics.Vector3(-10f, 0f, 0f)));
        Xunit.Assert.Equal(SpellBrigadeArcane.Core.BirdState.Diving, brain.State);
    }
}

public class BirdFarDiveTests
{
    [Theory]
    [InlineData(18f, 0f)]
    [InlineData(0f, 20f)]
    [InlineData(-15f, 12f)]
    public void DiveFromAFarOrb_Strikes(float orbX, float orbZ)
    {
        var owner = System.Numerics.Vector3.Zero;
        var brain = new SpellBrigadeArcane.Core.BirdBrain(new System.Numerics.Vector3(0f, 3f, 0f));
        var orb = new SpellBrigadeArcane.Core.OrbSpot(1, new System.Numerics.Vector3(orbX, 0f, orbZ));
        // fly out towards the orb at full speed, then dive at an elite on the other side
        for (var i = 0; i < 400 && brain.State == SpellBrigadeArcane.Core.BirdState.Fetching || i < 1; i++)
        {
            brain.Tick(0.02f, owner, new[] { orb });
            if (System.Numerics.Vector3.Distance(brain.Position, orb.Position) < 5f) break;
        }

        var elite = new System.Numerics.Vector3(-orbX * 0.6f - 10f, 0f, -orbZ * 0.6f);
        Xunit.Assert.True(brain.Dive(elite));
        var struck = false;
        for (var i = 0; i < 600 && !struck && brain.State == SpellBrigadeArcane.Core.BirdState.Diving; i++)
            struck = brain.Tick(0.02f, owner, System.Array.Empty<SpellBrigadeArcane.Core.OrbSpot>()).Struck;
        Xunit.Assert.True(struck, $"state {brain.State}");
    }
}
