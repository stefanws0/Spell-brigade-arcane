namespace SpellBrigadeArcane.Core;

using System;
using System.Collections.Generic;
using System.Numerics;

/// <summary>An XP orb the bird may fetch: a key that stays the same while the orb exists, and where it is.</summary>
/// <summary>Something the bird can fetch. A potion (Magpie) goes before any orb.</summary>
public readonly record struct OrbSpot(int Key, Vector3 Position, bool Potion = false);

public enum BirdState
{
    /// <summary>Circling the owner, looking for orbs.</summary>
    Idle,

    /// <summary>Flying to an orb.</summary>
    Fetching,

    /// <summary>Flying back to the owner with what it carries.</summary>
    Returning,

    /// <summary>Collector Mastery: plunging onto a tough enemy to mark it.</summary>
    Diving,
}

/// <summary>What happened in one tick: the orb picked up (if any) and whether the carried orbs were handed over.</summary>
public readonly record struct BirdStep(int? Picked, bool Delivered, bool Struck = false);

/// <summary>
/// The Collector bird's behaviour, free of Unity so it can be tested: it circles the owner, flies to the nearest orb
/// that is out of the owner's reach, picks up to <see cref="Capacity"/> orbs and brings them back. The game layer moves
/// carried orbs along with the bird and hands them to the owner on delivery.
/// </summary>
public sealed class BirdBrain
{
    public const float Speed = 9f;

    /// <summary>How fast the bird speeds up or slows down along its flight line (units/s²).</summary>
    public const float Acceleration = 12f;

    /// <summary>A bird can't hover: it always keeps at least this airspeed and turns instead of stopping.</summary>
    public const float MinSpeed = 3f;

    /// <summary>Speed while circling the wizard with nothing to fetch.</summary>
    public const float LoiterSpeed = 5.5f;

    /// <summary>
    /// The sideways (centripetal) acceleration a turn may take, units/s². At airspeed v the bird turns at most
    /// MaxLateralAccel / v radians per second, so it turns tight when slow and in wide arcs when fast, like a real bird.
    /// </summary>
    public const float MaxLateralAccel = 22f;

    /// <summary>The turn-rate cap at low speed (radians per second).</summary>
    public const float MaxTurnRate = 5f;

    /// <summary>Within this distance of an orb or the wizard the bird slows down to make the catch.</summary>
    public const float ApproachDistance = 5f;

    /// <summary>Steepest climb or dive (radians from level).</summary>
    public const float MaxPitch = 1.05f; // 60°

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
    public const float OrbitRadius = 3.5f;
    public const int MaxCapacity = 3;

    /// <summary>Farther than this from the owner (new stage, teleport), the bird jumps back to them.</summary>
    public const float LeashDistance = 45f;

    private readonly List<int> _carried = new();

    public BirdBrain(Vector3 start, int capacity = MaxCapacity)
    {
        Position = start;
        Capacity = System.Math.Clamp(capacity, 1, MaxCapacity);
    }

    /// <summary>Orbs per trip (grows with the Collector's level).</summary>
    public int Capacity { get; }

    public BirdState State { get; private set; } = BirdState.Idle;

    public Vector3 Position { get; private set; }

    /// <summary>Current velocity: always along <see cref="Heading"/>, the bird faces where it flies.</summary>
    public Vector3 Velocity => Heading * Airspeed;

    /// <summary>The direction the bird flies and faces (unit length).</summary>
    public Vector3 Heading { get; private set; } = Vector3.UnitZ;

    public float Airspeed { get; private set; } = LoiterSpeed;

    /// <summary>
    /// The ground height at a spot (x, z), or null where it isn't known. The game layer gives the floor under the map;
    /// without it the bird only keeps above the orbs it swoops on.
    /// </summary>
    public Func<float, float, float?>? Ground { get; set; }

    /// <summary>How far above the ground the bird's centre always stays (the game layer sets it from the bird's size).</summary>
    public float MinClearance { get; set; } = 0.8f;

    /// <summary>How far ahead (in seconds of flight) the bird looks for rising ground to pull up early.</summary>
    public const float LookAhead = 0.5f;

    private float _lastGround = float.NaN;
    private float _clock;
    private float _chaseTime;
    private readonly Dictionary<int, float> _skipped = new();

    /// <summary>After this long chasing one orb without grabbing it, the bird gives up on it.</summary>
    public const float GiveUpSeconds = 5f;

    /// <summary>A given-up orb is left alone this long.</summary>
    public const float SkipSeconds = 12f;

    /// <summary>
    /// The bird has the orb when it is within <see cref="PickupRange"/> sideways and above it by no more than its ground
    /// clearance plus a margin: it snatches from above even where the ground keeps it from diving all the way down.
    /// </summary>
    private bool CanGrab(Vector3 orb)
    {
        if (Vector3.Distance(Position, orb + new Vector3(0f, GrabHeight, 0f)) <= PickupRange) return true;
        var above = Position.Y - orb.Y;
        return Flat(Position - orb).Length() <= PickupRange && above >= -0.5f && above <= MinClearance + PickupRange;
    }

    /// <summary>How fast it is turning left/right this tick, radians per second (positive = clockwise seen from above).</summary>
    public float YawRate { get; private set; }

    /// <summary>
    /// How hard it works its wings, 0..1: full when climbing, speeding up or flying slowly, none when gliding down or
    /// slowing (the game layer beats the wings with it, and holds them still for a glide at 0).
    /// </summary>
    public float Effort { get; private set; }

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

    /// <summary>Stop fetching and fly home with what it carries now (a potion goes straight to the wizard).</summary>
    public void ReturnNow()
    {
        if (State != BirdState.Fetching || _carried.Count == 0) return;
        Target = null;
        State = BirdState.Returning;
    }

    /// <summary>Collector Mastery: dive onto a tough enemy at this spot (only from circling, with nothing carried).</summary>
    public bool Dive(Vector3 target)
    {
        // r30: empty-handed while fetching counts too; with orbs everywhere late in a run the bird is never Idle
        if ((State != BirdState.Idle && State != BirdState.Fetching) || _carried.Count > 0) return false;
        Target = null;
        DiveTarget = target;
        _chaseTime = 0f;
        // r31: from a far orb the plunge can take longer than the orb give-up time; allow for the distance
        _overheadTime = 0f;
        _diveLimit = System.Math.Max(GiveUpSeconds, Vector3.Distance(Position, target) / DiveSpeed * 2.5f + 1.5f);
        State = BirdState.Diving;
        return true;
    }

    /// <summary>Where the dive aims (the game layer follows the moving enemy every frame).</summary>
    public Vector3 DiveTarget { get; set; }

    private float _diveLimit = GiveUpSeconds;

    /// <summary>How long the bird may hang right above its dive target, unable to come down, before the dive counts.</summary>
    public const float OverheadStrikeSeconds = 0.5f;
    private float _overheadTime;

    /// <summary>The dive hits when this close, at this speed (a fast, steep plunge).</summary>
    public const float StrikeRange = 1.6f;
    public const float DiveSpeed = Speed * 1.8f;

    /// <summary>Calls off a dive (the enemy died or left); the bird goes back to circling.</summary>
    public void CancelDive()
    {
        if (State == BirdState.Diving) State = BirdState.Idle;
    }

    public BirdStep Tick(float dt, Vector3 owner, IReadOnlyList<OrbSpot> orbs)
    {
        if (!(dt > 0f)) return default;
        if (Vector3.Distance(Position, owner) > LeashDistance)
        {
            Position = owner + new Vector3(0f, Height, 0f);
            Airspeed = LoiterSpeed;
            Target = null;
            if (State == BirdState.Fetching) State = _carried.Count > 0 ? BirdState.Returning : BirdState.Idle;
        }

        _clock += dt;
        int? picked = null;
        var delivered = false;
        var struck = false;
        switch (State)
        {
            case BirdState.Diving:
                _chaseTime += dt;
                var aim = DiveTarget + new Vector3(0f, GrabHeight + 0.6f, 0f);
                // r32: no speed floor near the target; with one the bird circled an elite 8 m out at speed until it gave up
                FlyTo(aim, DiveSpeed, dt, Flat(Position - aim).Length() > ApproachDistance * 2f ? Speed : MinSpeed);
                // Right above the target but held up (a rock or ledge under the bird keeps its ground clearance): after
                // half a second overhead the dive counts. Without this the bird hovered 5 m over an elite beside a
                // rock until the dive timed out, and no mark was made.
                var overhead = Flat(Position - aim).Length() <= StrikeRange;
                _overheadTime = overhead ? _overheadTime + dt : 0f;
                if (Vector3.Distance(Position, aim) <= StrikeRange || (overhead && Position.Y - aim.Y <= MinClearance + StrikeRange) || _overheadTime >= OverheadStrikeSeconds)
                {
                    struck = true;
                    _overheadTime = 0f;
                    State = BirdState.Idle;
                }
                else if (_chaseTime > _diveLimit) State = BirdState.Idle;

                break;

            case BirdState.Idle:
                Loiter(owner, dt);
                Target = Nearest(Position, owner, orbs);
                _chaseTime = 0f;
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

                if (!spot.Value.Potion && Nearest(Position, owner, orbs) is { } better && better != spot.Value.Key && IsPotion(orbs, better))
                {
                    // r28: a potion turned up while it chased orbs; the potion goes first
                    Target = better;
                    _chaseTime = 0f;
                    break;
                }

                _chaseTime += dt;
                if (_chaseTime > GiveUpSeconds || Flat(spot.Value.Position - owner).Length() > SearchRadius * 1.3f)
                {
                    // Can't reach it (behind a rock, in a dip the ground clearance keeps it out of): skip it for a while.
                    _skipped[spot.Value.Key] = _clock + SkipSeconds;
                    Target = Nearest(Position, owner, orbs);
                    _chaseTime = 0f;
                    if (Target == null) State = _carried.Count > 0 ? BirdState.Returning : BirdState.Idle;
                    break;
                }

                FlyTo(SwoopPoint(spot.Value.Position, owner), Speed, dt);
                if (CanGrab(spot.Value.Position))
                {
                    picked = spot.Value.Key;
                    _carried.Add(spot.Value.Key);
                    _chaseTime = 0f;
                    Target = _carried.Count < Capacity ? Nearest(Position, owner, orbs) : null;
                    if (Target == null) State = BirdState.Returning;
                }

                break;

            case BirdState.Returning:
                var home = owner + new Vector3(0f, Height * 0.5f, 0f);
                FlyTo(home, Speed, dt, Speed * 0.75f); // the wizard keeps moving: hand over on the fly
                if (Vector3.Distance(Position, home) <= DeliverRange || (Flat(Position - home).Length() <= DeliverRange && System.MathF.Abs(Position.Y - home.Y) <= 4f))
                {
                    delivered = _carried.Count > 0;
                    _carried.Clear();
                    State = BirdState.Idle;
                }

                break;
        }

        return new BirdStep(picked, delivered, struck);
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

    /// <summary>
    /// Circles the wizard: flies along the circle's tangent and leans in or out to hold <see cref="OrbitRadius"/> and
    /// <see cref="Height"/>, so it loops smoothly instead of chasing a moving point.
    /// </summary>
    private void Loiter(Vector3 owner, float dt)
    {
        var offset = Flat(Position - owner);
        var r = offset.Length();
        var radial = r > 0.01f ? offset / r : new Vector3(1f, 0f, 0f);
        var tangent = new Vector3(radial.Z, 0f, -radial.X); // clockwise seen from above
        var pull = System.Math.Clamp((r - OrbitRadius) / OrbitRadius * 1.5f, -1.5f, 2f);
        var climb = System.Math.Clamp((owner.Y + Height - Position.Y) * 0.5f, -0.6f, 0.6f);
        var direction = tangent - radial * pull + new Vector3(0f, climb, 0f);
        Steer(direction, r > OrbitRadius * 2.5f ? Speed : LoiterSpeed, dt);
    }

    /// <summary>Flies to a point: slows into the approach (more when it has to turn hard) so it can make the catch.</summary>
    private void FlyTo(Vector3 target, float cruise, float dt, float slowest = MinSpeed)
    {
        var delta = target - Position;
        var distance = delta.Length();
        if (distance < 0.001f)
        {
            Steer(Heading, MinSpeed, dt);
            return;
        }

        var direction = delta / distance;
        var aligned = System.Math.Clamp(Vector3.Dot(Heading, direction), -1f, 1f);
        var near = System.Math.Clamp(distance / ApproachDistance, 0f, 1f);
        // it overshot: brake and turn tight instead of circling (r32: a hard brake; easing down from cruise still let a
        // diving bird hold a stable 6 m orbit around its target at ~12 m/s)
        var speed = aligned < 0.7f ? MinSpeed : slowest + (cruise - slowest) * near * (0.35f + 0.65f * (aligned + 1f) / 2f);
        Steer(direction, speed, dt);
    }

    /// <summary>
    /// One tick of flight: turns the heading towards <paramref name="direction"/> no faster than the turn rate the
    /// airspeed allows, keeps the climb within <see cref="MaxPitch"/>, eases the airspeed towards
    /// <paramref name="wantedSpeed"/> (never below <see cref="MinSpeed"/>) and moves forward along the heading.
    /// </summary>
    private void Steer(Vector3 direction, float wantedSpeed, float dt)
    {
        var wanted = direction.LengthSquared() > 1e-8f ? Vector3.Normalize(direction) : Heading;
        wanted = LimitPitch(wanted);
        var before = Heading;
        var maxTurn = System.MathF.Min(MaxTurnRate, MaxLateralAccel / System.MathF.Max(Airspeed, 0.1f)) * dt;
        var angle = System.MathF.Acos(System.Math.Clamp(Vector3.Dot(before, wanted), -1f, 1f));
        Vector3 heading;
        if (angle <= maxTurn || angle < 1e-5f)
        {
            heading = wanted;
        }
        else
        {
            var axis = Vector3.Cross(before, wanted);
            if (axis.LengthSquared() < 1e-10f) axis = Vector3.UnitY; // straight behind: turn level
            heading = Vector3.Transform(before, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), maxTurn));
        }

        Heading = Vector3.Normalize(LimitPitch(heading));
        YawRate = Yaw(before, Heading) / dt;

        var target = System.MathF.Max(MinSpeed, wantedSpeed);
        var oldSpeed = Airspeed;
        var change = System.Math.Clamp(target - Airspeed, -Acceleration * dt, Acceleration * dt);
        Airspeed = System.MathF.Max(MinSpeed, Airspeed + change);
        Position += Heading * Airspeed * dt;
        KeepOffTheGround(dt);

        var climbing = Heading.Y;
        var speedingUp = (Airspeed - oldSpeed) / (Acceleration * dt);
        var slow = 1f - System.Math.Clamp((Airspeed - MinSpeed) / (LoiterSpeed - MinSpeed), 0f, 1f);
        var effort = 0.35f + climbing * 2.5f + speedingUp * 0.5f + slow * 0.5f;
        if (climbing < -0.2f) effort = 0f; // a dive is a glide
        Effort = System.Math.Clamp(effort, 0f, 1f);
    }

    /// <summary>How fast (m/s) the bird is lifted back up when it dips below its clearance: a smooth rise, never a jump.</summary>
    public const float LiftRate = 7f;

    /// <summary>The bird never goes closer to the ground than this, however sudden the rise (a rock edge).</summary>
    public const float HardClearance = 0.25f;

    /// <summary>
    /// Keeps the bird off the ground without jumps: it looks ahead along its path (several points, so a rock is seen early)
    /// and pulls its nose up in time; if it still dips below its clearance it rises back smoothly at <see cref="LiftRate"/>,
    /// and only the last <see cref="HardClearance"/> is a hard floor.
    /// </summary>
    private void KeepOffTheGround(float dt)
    {
        if (Ground == null) return;
        var here = GroundAt(Position.X, Position.Z);
        if (here == null) return;
        var flatDir = Flat(Heading);
        var reach = Airspeed * LookAhead;
        var aheadGround = here.Value;
        foreach (var share in new[] { 0.35f, 0.7f, 1f, 1.5f })
        {
            var at = Position + flatDir * (reach * share);
            var g = GroundAt(at.X, at.Z);
            if (g is float v && v > aheadGround) aheadGround = v;
        }

        GroundAt(Position.X, Position.Z); // keep "last ground seen" for where the bird is, not the look-ahead points
        var floorAhead = aheadGround + MinClearance;
        var climbNeeded = floorAhead - (Position.Y + Heading.Y * reach);
        if (climbNeeded > 0f)
        {
            // Steer the nose up enough to clear the rise in time (within the pitch limit).
            var flatLength = System.MathF.Max(flatDir.Length(), 0.05f);
            var wantedY = Heading.Y + climbNeeded / System.MathF.Max(reach, 0.1f);
            Heading = Vector3.Normalize(LimitPitch(new Vector3(flatDir.X, wantedY * flatLength / System.MathF.Max(flatLength, 0.05f), flatDir.Z)));
        }

        var floor = here.Value + MinClearance;
        if (Position.Y < floor)
        {
            var hardFloor = here.Value + System.MathF.Min(HardClearance, MinClearance);
            var y = System.MathF.Max(System.MathF.Min(floor, Position.Y + LiftRate * dt), hardFloor);
            Position = new Vector3(Position.X, y, Position.Z);
            if (Heading.Y < 0f) Heading = Vector3.Normalize(Flat(Heading) + new Vector3(0f, 0.001f, 0f));
        }
    }

    private float? GroundAt(float x, float z)
    {
        var g = Ground?.Invoke(x, z);
        if (g is float value && float.IsFinite(value))
        {
            _lastGround = value;
            return value;
        }

        return float.IsNaN(_lastGround) ? null : _lastGround; // over a gap or wall: assume the last ground seen
    }

    private static Vector3 LimitPitch(Vector3 v)
    {
        var flat = Flat(v);
        var flatLength = flat.Length();
        var maxY = System.MathF.Tan(MaxPitch) * System.MathF.Max(flatLength, 0.05f);
        if (flatLength < 0.05f) flat = new Vector3(0f, 0f, 0.05f);
        return new Vector3(flat.X, System.Math.Clamp(v.Y, -maxY, maxY), flat.Z);
    }

    /// <summary>Signed change of heading seen from above, radians (positive = clockwise, as Unity's yaw).</summary>
    private static float Yaw(Vector3 from, Vector3 to)
    {
        var a = System.MathF.Atan2(from.X, from.Z);
        var b = System.MathF.Atan2(to.X, to.Z);
        var d = b - a;
        while (d > System.MathF.PI) d -= 2f * System.MathF.PI;
        while (d < -System.MathF.PI) d += 2f * System.MathF.PI;
        return d;
    }

    private static OrbSpot? Find(IReadOnlyList<OrbSpot> orbs, int? key)
    {
        if (key == null) return null;
        foreach (var orb in orbs)
            if (orb.Key == key.Value) return orb;
        return null;
    }

    private static bool IsPotion(IReadOnlyList<OrbSpot> orbs, int key)
    {
        foreach (var orb in orbs)
            if (orb.Key == key) return orb.Potion;
        return false;
    }

    /// <summary>
    /// The orb nearest the bird that isn't carried and lies between MinOrbDistance and SearchRadius of the owner (ground
    /// distance). Any potion in reach goes before every orb.
    /// </summary>
    private int? Nearest(Vector3 from, Vector3 owner, IReadOnlyList<OrbSpot> orbs)
    {
        int? best = null;
        var bestDistance = float.MaxValue;
        var bestPotion = false;
        foreach (var orb in orbs)
        {
            if (bestPotion && !orb.Potion) continue;
            if (_carried.Contains(orb.Key)) continue;
            if (_skipped.TryGetValue(orb.Key, out var until) && until > _clock) continue;
            var fromOwner = Flat(orb.Position - owner).Length();
            if (fromOwner < MinOrbDistance || fromOwner > SearchRadius) continue;
            var d = Vector3.Distance(from, orb.Position);
            if (d < bestDistance || (orb.Potion && !bestPotion))
            {
                bestDistance = d;
                best = orb.Key;
                bestPotion = orb.Potion;
            }
        }

        return best;
    }

    private static Vector3 Flat(Vector3 v) => new(v.X, 0f, v.Z);
}
