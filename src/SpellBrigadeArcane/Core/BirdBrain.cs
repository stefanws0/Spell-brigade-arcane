namespace SpellBrigadeArcane.Core;

using System.Collections.Generic;
using System.Numerics;

/// <summary>An XP orb the bird may fetch: a key that stays the same while the orb exists, and where it is.</summary>
public readonly record struct OrbSpot(int Key, Vector3 Position);

public enum BirdState
{
    /// <summary>Circling the owner, looking for orbs.</summary>
    Idle,

    /// <summary>Flying to an orb.</summary>
    Fetching,

    /// <summary>Flying back to the owner with what it carries.</summary>
    Returning,
}

/// <summary>What happened in one tick: the orb picked up (if any) and whether the carried orbs were handed over.</summary>
public readonly record struct BirdStep(int? Picked, bool Delivered);

/// <summary>
/// The Collector bird's behaviour, free of Unity so it can be tested: it circles the owner, flies to the nearest orb
/// that is out of the owner's reach, picks up to <see cref="Capacity"/> orbs and brings them back. The game layer moves
/// carried orbs along with the bird and hands them to the owner on delivery.
/// </summary>
public sealed class BirdBrain
{
    public const float Speed = 14f;

    /// <summary>How fast the bird changes velocity (units/s²): it turns in curves instead of snapping.</summary>
    public const float Acceleration = 38f;

    /// <summary>Within this distance of where it is going the bird slows down to land on it.</summary>
    public const float SlowRadius = 3f;

    /// <summary>The bird cruises at <see cref="Height"/> and only dives in this last stretch (ground distance) to an orb.</summary>
    public const float SwoopDistance = 6f;

    /// <summary>How far above an orb the bird's body is when it grabs it.</summary>
    public const float GrabHeight = 0.4f;
    public const float PickupRange = 1.2f;
    public const float DeliverRange = 2.5f;
    public const float SearchRadius = 22f;

    /// <summary>Orbs this close to the owner are left alone: the owner's own pickup radius gets them anyway.</summary>
    public const float MinOrbDistance = 4f;

    public const float Height = 2.5f;
    public const float OrbitRadius = 2.5f;
    public const float OrbitSpeed = 1.6f; // radians per second
    public const int MaxCapacity = 3;

    /// <summary>Farther than this from the owner (new stage, teleport), the bird jumps back to them.</summary>
    public const float LeashDistance = 45f;

    private readonly List<int> _carried = new();
    private float _orbitAngle;

    public BirdBrain(Vector3 start, int capacity = MaxCapacity)
    {
        Position = start;
        Capacity = System.Math.Clamp(capacity, 1, MaxCapacity);
    }

    /// <summary>Orbs per trip (grows with the Collector's level).</summary>
    public int Capacity { get; }

    public BirdState State { get; private set; } = BirdState.Idle;

    public Vector3 Position { get; private set; }

    /// <summary>Current velocity, for the game layer to bank and flap with.</summary>
    public Vector3 Velocity { get; private set; }

    public int? Target { get; private set; }

    public IReadOnlyList<int> Carried => _carried;

    /// <summary>Forgets the carried orbs (they were destroyed or collected by someone else) and goes back to circling.</summary>
    public void Drop()
    {
        _carried.Clear();
        Target = null;
        State = BirdState.Idle;
    }

    /// <summary>Removes one carried orb that no longer exists.</summary>
    public void Lost(int key) => _carried.Remove(key);

    public BirdStep Tick(float dt, Vector3 owner, IReadOnlyList<OrbSpot> orbs)
    {
        if (!(dt > 0f)) return default;
        if (Vector3.Distance(Position, owner) > LeashDistance)
        {
            Position = owner + new Vector3(0f, Height, 0f);
            Velocity = Vector3.Zero;
            Target = null;
            if (State == BirdState.Fetching) State = _carried.Count > 0 ? BirdState.Returning : BirdState.Idle;
        }

        int? picked = null;
        var delivered = false;
        switch (State)
        {
            case BirdState.Idle:
                _orbitAngle += OrbitSpeed * dt;
                var orbit = owner + new Vector3(System.MathF.Cos(_orbitAngle) * OrbitRadius, Height, System.MathF.Sin(_orbitAngle) * OrbitRadius);
                MoveTowards(orbit, dt);
                Target = Nearest(Position, owner, orbs);
                if (Target != null) State = BirdState.Fetching;
                break;

            case BirdState.Fetching:
                var spot = Find(orbs, Target);
                if (spot == null)
                {
                    Target = Nearest(Position, owner, orbs);
                    if (Target == null) State = _carried.Count > 0 ? BirdState.Returning : BirdState.Idle;
                    break;
                }

                MoveTowards(SwoopPoint(spot.Value.Position, owner), dt);
                if (Vector3.Distance(Position, spot.Value.Position + new Vector3(0f, GrabHeight, 0f)) <= PickupRange)
                {
                    picked = spot.Value.Key;
                    _carried.Add(spot.Value.Key);
                    Target = _carried.Count < Capacity ? Nearest(Position, owner, orbs) : null;
                    if (Target == null) State = BirdState.Returning;
                }

                break;

            case BirdState.Returning:
                var home = owner + new Vector3(0f, Height * 0.5f, 0f);
                MoveTowards(home, dt);
                if (Vector3.Distance(Position, home) <= DeliverRange)
                {
                    delivered = _carried.Count > 0;
                    _carried.Clear();
                    State = BirdState.Idle;
                }

                break;
        }

        return new BirdStep(picked, delivered);
    }

    /// <summary>Where to aim for an orb: straight above it at cruise height while far, diving down to it in the last stretch.</summary>
    private Vector3 SwoopPoint(Vector3 orb, Vector3 owner)
    {
        var flat = Flat(orb - Position).Length();
        var low = orb.Y + GrabHeight;
        var high = System.MathF.Max(low, owner.Y + Height);
        var t = System.Math.Clamp(flat / SwoopDistance, 0f, 1f);
        return new Vector3(orb.X, low + (high - low) * t, orb.Z);
    }

    /// <summary>Steers like a flier: the velocity turns towards the goal at <see cref="Acceleration"/>, easing off close to it.</summary>
    private void MoveTowards(Vector3 target, float dt)
    {
        var delta = target - Position;
        var distance = delta.Length();
        if (distance <= 0.0001f)
        {
            Velocity = Vector3.Zero;
            return;
        }

        var desired = delta / distance * (Speed * System.MathF.Min(1f, distance / SlowRadius));
        var change = desired - Velocity;
        var maxChange = Acceleration * dt;
        var changeLength = change.Length();
        Velocity = changeLength <= maxChange ? desired : Velocity + change / changeLength * maxChange;
        var move = Velocity * dt;
        Position = move.Length() >= distance ? target : Position + move;
    }

    private static OrbSpot? Find(IReadOnlyList<OrbSpot> orbs, int? key)
    {
        if (key == null) return null;
        foreach (var orb in orbs)
            if (orb.Key == key.Value) return orb;
        return null;
    }

    /// <summary>The orb nearest the bird that isn't carried and lies between MinOrbDistance and SearchRadius of the owner (ground distance).</summary>
    private int? Nearest(Vector3 from, Vector3 owner, IReadOnlyList<OrbSpot> orbs)
    {
        int? best = null;
        var bestDistance = float.MaxValue;
        foreach (var orb in orbs)
        {
            if (_carried.Contains(orb.Key)) continue;
            var fromOwner = Flat(orb.Position - owner).Length();
            if (fromOwner < MinOrbDistance || fromOwner > SearchRadius) continue;
            var d = Vector3.Distance(from, orb.Position);
            if (d < bestDistance)
            {
                bestDistance = d;
                best = orb.Key;
            }
        }

        return best;
    }

    private static Vector3 Flat(Vector3 v) => new(v.X, 0f, v.Z);
}
