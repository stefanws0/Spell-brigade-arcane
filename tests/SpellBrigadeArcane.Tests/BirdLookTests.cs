namespace SpellBrigadeArcane.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using SpellBrigadeArcane.Core;
using Xunit;

public class ObjModelTests
{
    private const string Quad = """
        # a 2x1 quad in the XY plane
        v 0 0 0
        v 2 0 0
        v 2 1 0
        v 0 1 0
        vt 0 0
        vt 1 0
        vt 1 1
        vt 0 1
        vn 0 0 1
        f 1/1/1 2/2/1 3/3/1 4/4/1
        """;

    [Fact]
    public void QuadBecomesTwoTrianglesWithFourVertices()
    {
        var model = ObjModel.Parse(Quad);
        Assert.Equal(4, model.Vertices.Length);
        Assert.Equal(6, model.Triangles.Length);
        Assert.Equal(4, model.Uvs.Length);
        Assert.Equal(4, model.Normals.Length);
    }

    [Fact]
    public void CentredAndLargestSideIsOne()
    {
        var model = ObjModel.Parse(Quad);
        Assert.Equal(1f, model.Size.X, 3);
        Assert.Equal(0.5f, model.Size.Y, 3);
        var min = model.Vertices.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
        var max = model.Vertices.Aggregate(new Vector3(float.MinValue), Vector3.Max);
        Assert.Equal(Vector3.Zero, (min + max) / 2f);
    }

    [Fact]
    public void MirrorsXAndReversesWindingForUnity()
    {
        var model = ObjModel.Parse("v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
        Assert.True(model.Vertices[1].X < model.Vertices[0].X); // x = 1 became the smallest x
        Assert.Equal(new[] { 0, 2, 1 }, model.Triangles);
        Assert.Empty(model.Normals);
    }

    [Fact]
    public void NegativeIndicesCountFromTheEnd()
    {
        var model = ObjModel.Parse("v 0 0 0\nv 1 0 0\nv 0 1 0\nf -3 -2 -1\n");
        Assert.Equal(3, model.Triangles.Length);
    }

    [Fact]
    public void SharedCornersAreReused()
    {
        var model = ObjModel.Parse("v 0 0 0\nv 1 0 0\nv 0 1 0\nv 1 1 0\nf 1 2 3\nf 2 4 3\n");
        Assert.Equal(4, model.Vertices.Length);
        Assert.Equal(6, model.Triangles.Length);
    }

    [Fact]
    public void NoFacesThrows() => Assert.Throws<FormatException>(() => ObjModel.Parse("v 0 0 0\n"));
}

public class BirdStageTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 2)]
    [InlineData(5, 3)]
    [InlineData(6, 3)]
    public void StageFollowsLevel(int level, int stage) => Assert.Equal(stage, CollectorRules.Stage(level));

    [Fact]
    public void BirdGrowsWithStage()
    {
        Assert.True(CollectorRules.StageScale(2) > CollectorRules.StageScale(1));
        Assert.True(CollectorRules.StageScale(3) > CollectorRules.StageScale(2));
    }
}

public class BirdFlightTests
{
    private const float Dt = 1f / 60f;

    [Fact]
    public void CruisesHighWhileFarAndDivesNearTheOrb()
    {
        var bird = new BirdBrain(new Vector3(0f, BirdBrain.Height, 0f));
        var orbs = new[] { new OrbSpot(1, new Vector3(18f, 0f, 0f)) };
        var maxHeightFar = 0f;
        var minHeight = float.MaxValue;
        for (var i = 0; i < 600 && bird.Carried.Count == 0; i++)
        {
            bird.Tick(Dt, Vector3.Zero, orbs);
            var flat = MathF.Abs(18f - bird.Position.X);
            if (flat > BirdBrain.SwoopDistance + 2f && i > 30) maxHeightFar = MathF.Max(maxHeightFar, bird.Position.Y);
            minHeight = MathF.Min(minHeight, bird.Position.Y);
        }

        Assert.Single(bird.Carried);
        Assert.True(maxHeightFar >= BirdBrain.Height - 0.5f, $"far away it should cruise near {BirdBrain.Height}, was {maxHeightFar}");
        Assert.True(minHeight <= BirdBrain.GrabHeight + BirdBrain.PickupRange, $"it should dive to the orb, lowest was {minHeight}");
    }

    [Fact]
    public void FacesWhereItFliesAndTurnsGradually()
    {
        var bird = new BirdBrain(new Vector3(0f, BirdBrain.Height, 0f));
        var orbs = new[] { new OrbSpot(1, new Vector3(-15f, 0f, -6f)) };
        var previous = bird.Heading;
        for (var i = 0; i < 240; i++)
        {
            bird.Tick(Dt, Vector3.Zero, orbs);
            Assert.Equal(1f, bird.Heading.Length(), 3);
            Assert.True(Vector3.Dot(Vector3.Normalize(bird.Velocity), bird.Heading) > 0.999f, "velocity along the heading");
            var turned = MathF.Acos(Math.Clamp(Vector3.Dot(previous, bird.Heading), -1f, 1f));
            Assert.True(turned <= BirdBrain.MaxTurnRate * Dt + 0.01f, $"turned {turned} in one tick");
            previous = bird.Heading;
        }
    }

    [Fact]
    public void NeverHovers()
    {
        var bird = new BirdBrain(new Vector3(0f, BirdBrain.Height, 0f));
        var orbs = new[] { new OrbSpot(1, new Vector3(6f, 0f, 0f)) };
        for (var i = 0; i < 600; i++)
        {
            bird.Tick(Dt, Vector3.Zero, orbs);
            Assert.True(bird.Airspeed >= BirdBrain.MinSpeed - 0.001f);
        }
    }

    [Fact]
    public void LoopsAroundTheWizardAtOrbitDistance()
    {
        var bird = new BirdBrain(new Vector3(0f, BirdBrain.Height, 0f));
        for (var i = 0; i < 600; i++) bird.Tick(Dt, Vector3.Zero, Array.Empty<OrbSpot>());
        var r = new Vector2(bird.Position.X, bird.Position.Z).Length();
        Assert.InRange(r, BirdBrain.OrbitRadius * 0.6f, BirdBrain.OrbitRadius * 1.6f);
        Assert.InRange(bird.Position.Y, BirdBrain.Height - 1f, BirdBrain.Height + 1f);
        Assert.True(MathF.Abs(bird.YawRate) > 0.3f, "it keeps turning around the wizard");
    }
}

public class WingFlapTests
{
    private static readonly Vector3[] Bird =
    {
        new(0f, 0f, 0f), // body centre
        new(0.1f, 0.2f, 0f), // body, inside the shoulder
        new(1f, 0f, 0f), // right wing tip
        new(-1f, 0f, 0f), // left wing tip
    };

    [Fact]
    public void BodyStaysAndBothWingTipsRise()
    {
        var flap = new WingFlap(Bird, Array.Empty<Vector3>());
        var outV = new Vector3[Bird.Length];
        flap.Apply(30f, outV, Array.Empty<Vector3>());
        Assert.Equal(Bird[0], outV[0]);
        Assert.Equal(Bird[1], outV[1]);
        Assert.True(outV[2].Y > 0.2f);
        Assert.True(outV[3].Y > 0.2f);
        Assert.Equal(outV[2].Y, outV[3].Y, 4); // symmetric
        Assert.Equal(-outV[2].X, outV[3].X, 4);
    }

    [Fact]
    public void NegativeAngleLowersWings()
    {
        var flap = new WingFlap(Bird, Array.Empty<Vector3>());
        var outV = new Vector3[Bird.Length];
        flap.Apply(-30f, outV, Array.Empty<Vector3>());
        Assert.True(outV[2].Y < -0.2f);
    }

    [Fact]
    public void ZeroAngleIsTheModel()
    {
        var flap = new WingFlap(Bird, Array.Empty<Vector3>());
        var outV = new Vector3[Bird.Length];
        flap.Apply(0f, outV, Array.Empty<Vector3>());
        Assert.Equal(Bird, outV);
    }

    [Fact]
    public void WeightIsSmoothFromShoulderOut()
    {
        var flap = new WingFlap(Bird, Array.Empty<Vector3>());
        Assert.Equal(0f, flap.Weight(flap.Shoulder));
        Assert.Equal(1f, flap.Weight(flap.Shoulder + flap.Blend));
        Assert.InRange(flap.Weight(flap.Shoulder + flap.Blend / 2f), 0.4f, 0.6f);
    }
}

public class BirdGroundTests
{
    private const float Dt = 1f / 60f;

    // Rolling hills up to 3 m with a 4 m ridge at x = 10.
    private static float Hills(float x, float z) =>
        1.5f + 1.5f * MathF.Sin(x * 0.3f) * MathF.Cos(z * 0.25f) + (MathF.Abs(x - 10f) < 2f ? 4f : 0f);

    [Fact]
    public void NeverGoesBelowTheGroundAndStillFetches()
    {
        var rng = new Random(7);
        var picked = 0;
        var lowest = float.MaxValue;
        for (var run = 0; run < 60; run++)
        {
            var owner = new Vector3(0f, Hills(0f, 0f), 0f);
            var bird = new BirdBrain(owner + new Vector3(0f, BirdBrain.Height, 0f), 3) { Ground = (x, z) => Hills(x, z), MinClearance = 0.9f };
            var orbs = Enumerable.Range(1, 6).Select(i =>
            {
                var x = (float)rng.NextDouble() * 36f - 18f;
                var z = (float)rng.NextDouble() * 36f - 18f;
                return new OrbSpot(i, new Vector3(x, Hills(x, z) + 0.3f, z));
            }).ToList();
            var walk = new Vector3((float)rng.NextDouble() * 4f - 2f, 0f, (float)rng.NextDouble() * 4f - 2f);
            for (var i = 0; i < 60 * 30; i++)
            {
                owner += walk * Dt;
                owner.Y = Hills(owner.X, owner.Z);
                var step = bird.Tick(Dt, owner, orbs);
                if (step.Picked is int p)
                {
                    orbs.RemoveAll(o => o.Key == p);
                    picked++;
                }

                lowest = MathF.Min(lowest, bird.Position.Y - Hills(bird.Position.X, bird.Position.Z));
            }
        }

        Assert.True(lowest >= BirdBrain.HardClearance - 0.001f, $"the bird got to {lowest:0.00} above the ground");
        Assert.True(picked > 200, $"only {picked} orbs fetched over hills");
    }

    [Fact]
    public void RisesOverARockWithoutJumping()
    {
        // Flat ground with a 1.2 m rock (a sharp step) on the way to an orb.
        static float? Rock(float x, float z) => x > 6f && x < 8f && MathF.Abs(z) < 1.5f ? 1.2f : 0f;
        var bird = new BirdBrain(new Vector3(0f, 0.9f, 0f)) { Ground = Rock, MinClearance = 0.9f };
        var orbs = new[] { new OrbSpot(1, new Vector3(14f, 0.3f, 0f)) };
        var biggestJump = 0f;
        for (var i = 0; i < 60 * 4; i++)
        {
            var before = bird.Position.Y;
            bird.Tick(Dt, new Vector3(-3f, 0f, 0f), orbs);
            biggestJump = MathF.Max(biggestJump, bird.Position.Y - before);
            Assert.True(bird.Position.Y - (Rock(bird.Position.X, bird.Position.Z) ?? 0f) >= BirdBrain.HardClearance - 0.001f);
        }

        // Flying up is fine, a pop isn't: never more than its own climb plus the smooth lift in one frame.
        Assert.True(biggestJump <= (BirdBrain.Speed + BirdBrain.LiftRate) * Dt + 0.001f, $"jumped {biggestJump:0.000} m in one frame");
    }

    [Fact]
    public void UnknownGroundUsesTheLastKnown()
    {
        var known = true;
        var bird = new BirdBrain(new Vector3(0f, 2.5f, 0f)) { Ground = (x, z) => known ? 1f : null, MinClearance = 1f };
        var orbs = new[] { new OrbSpot(1, new Vector3(12f, -5f, 0f)) }; // an orb down a pit
        for (var i = 0; i < 60; i++) bird.Tick(Dt, Vector3.Zero, orbs);
        known = false;
        for (var i = 0; i < 300; i++)
        {
            bird.Tick(Dt, Vector3.Zero, orbs);
            Assert.True(bird.Position.Y >= 2f - 0.001f);
        }
    }
}

public class CarryRankTests
{
    [Theory]
    [InlineData(0f, -1)] // nothing
    [InlineData(1f, 1)] // one blue
    [InlineData(4f, 1)] // a few blues, not yet a purple's worth
    [InlineData(5f, 2)] // a purple's worth
    [InlineData(19f, 2)]
    [InlineData(20f, 3)] // a pink's worth
    public void ShowsTheOrbItsXpIsWorth(float xp, int rank) => Assert.Equal(rank, CollectorRules.CarryRank(xp, 5f, 20f));

    [Fact]
    public void NeverUpgradesToAnOrbNotSeenYet() => Assert.Equal(1, CollectorRules.CarryRank(100f, 0f, 0f));
}

public class BirdUnstuckTests
{
    private const float Dt = 1f / 60f;

    [Fact]
    public void GivesUpOnAnOrbItCannotReachAndComesBack()
    {
        // A "rock": the ground is 5 m high in a 3 m box around the orb, which lies at 0 in a crack of it.
        float Ground(float x, float z) => MathF.Abs(x - 10f) < 3f && MathF.Abs(z) < 3f ? 5f : 0f;
        var bird = new BirdBrain(new Vector3(0f, BirdBrain.Height, 0f)) { Ground = (x, z) => Ground(x, z), MinClearance = 0.9f };
        var orbs = new List<OrbSpot> { new(1, new Vector3(10f, 0f, 0f)), new(2, new Vector3(-8f, 0f, 0f)) };
        var got2 = false;
        for (var i = 0; i < 60 * 20 && !got2; i++)
        {
            var step = bird.Tick(Dt, Vector3.Zero, orbs);
            if (step.Picked == 2) got2 = true;
        }

        Assert.True(got2, "it should give up on the stuck orb and fetch the other one");
    }

    [Fact]
    public void GrabsFromAboveWhenTheGroundKeepsItHigh()
    {
        // Ground sampled 1 m above the orb (a ledge): the bird can't dive to it but still snatches it from above.
        var bird = new BirdBrain(new Vector3(0f, BirdBrain.Height, 0f)) { Ground = (x, z) => 1f, MinClearance = 0.9f };
        var orbs = new List<OrbSpot> { new(1, new Vector3(8f, 0f, 0f)) };
        var picked = false;
        for (var i = 0; i < 60 * 6 && !picked; i++) picked = bird.Tick(Dt, Vector3.Zero, orbs).Picked == 1;
        Assert.True(picked);
    }

    [Fact]
    public void DropsATargetWhenTheWizardRunsFarAway()
    {
        var bird = new BirdBrain(new Vector3(0f, BirdBrain.Height, 0f));
        var orbs = new List<OrbSpot> { new(1, new Vector3(20f, 0f, 0f)) };
        bird.Tick(Dt, Vector3.Zero, orbs);
        Assert.Equal(BirdState.Fetching, bird.State);
        var owner = new Vector3(-30f, 0f, 0f); // ran off: the orb is now 50 m from the wizard
        bird.Tick(Dt, owner, orbs);
        bird.Tick(Dt, owner, orbs);
        Assert.NotEqual(BirdState.Fetching, bird.State);
    }
}
