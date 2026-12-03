namespace SpellBrigadeArcane.Core;

using System;
using System.Collections.Generic;

/// <summary>
/// One objective upgrade of Taskmaster's Mastery (spec 29 Nov, "Taskmaster: objective upgrades"). The names match the
/// game's <c>Objective</c> enum where there is one (PetrifiedEnemies is shortened to Petrified).
/// </summary>
public enum TaskUpgrade
{
    Herding,
    Push,
    Capture,
    Sacrifice,
    Collect,
    Nest,
    Hunt,
    Petrified,
    Clean,
    Order,
}

/// <summary>Numbers and pure rules of Taskmaster. The game side is Game/Taskmaster*.cs.</summary>
public static class TaskmasterRules
{
    /// <summary>Taskmaster's stat levels: the mod's own stat, objective progress in percent (25 at level 5).</summary>
    public const string ProgressStat = "TaskmasterProgress";

    /// <summary>Upgrades in hotkey order: Alt+1 = Herding ... Alt+0 = Order.</summary>
    public static readonly TaskUpgrade[] HotkeyOrder =
    {
        TaskUpgrade.Herding, TaskUpgrade.Push, TaskUpgrade.Capture, TaskUpgrade.Sacrifice, TaskUpgrade.Collect,
        TaskUpgrade.Nest, TaskUpgrade.Hunt, TaskUpgrade.Petrified, TaskUpgrade.Clean, TaskUpgrade.Order,
    };

    /// <summary>The key digit for an upgrade's test hotkey (Alt+digit): 1..9, then 0 for the tenth.</summary>
    public static int HotkeyDigit(TaskUpgrade upgrade) => (Array.IndexOf(HotkeyOrder, upgrade) + 1) % 10;

    /// <summary>What the player sees for each upgrade (log, labels, test plan).</summary>
    public static string Title(TaskUpgrade upgrade) => upgrade switch
    {
        TaskUpgrade.Herding => "Pen + faster following",
        TaskUpgrade.Push => "Crab goalkeepers",
        TaskUpgrade.Capture => "Circle pulse",
        TaskUpgrade.Sacrifice => "Altar lure",
        TaskUpgrade.Collect => "Friendly mushrooms",
        TaskUpgrade.Nest => "Traitor nest",
        TaskUpgrade.Hunt => "Golden frenzy",
        TaskUpgrade.Petrified => "Stone wave",
        TaskUpgrade.Clean => "Paint with spells",
        TaskUpgrade.Order => "Lightning fence + spare mistake",
        _ => upgrade.ToString(),
    };

    /// <summary>The upgrade for one of the game's objectives (its <c>Objective</c> enum name); null for the end boss.</summary>
    public static TaskUpgrade? ForObjective(string objective) => objective switch
    {
        "Herding" => TaskUpgrade.Herding,
        "Push" => TaskUpgrade.Push,
        "Capture" => TaskUpgrade.Capture,
        "Sacrifice" => TaskUpgrade.Sacrifice,
        "Collect" => TaskUpgrade.Collect,
        "Nest" => TaskUpgrade.Nest,
        "Hunt" => TaskUpgrade.Hunt,
        "PetrifiedEnemies" => TaskUpgrade.Petrified,
        "Clean" => TaskUpgrade.Clean,
        "Order" => TaskUpgrade.Order,
        _ => null,
    };

    /// <summary>The game's <c>Objective</c> enum name for an upgrade.</summary>
    public static string ObjectiveName(TaskUpgrade upgrade) => upgrade == TaskUpgrade.Petrified ? "PetrifiedEnemies" : upgrade.ToString();

    /// <summary>The level bonus as a multiplier: 25 (percent) -> 1.25. Bad or negative input -> 1.</summary>
    public static float Factor(float percent) => percent > 0f && float.IsFinite(percent) ? 1f + percent / 100f : 1f;

    // --- Herding ---------------------------------------------------------------------------------------------------

    /// <summary>The Mastery's extra on a charmed llama's follow speed, on top of the levels.</summary>
    public const float MasteryFollowMultiplier = 1.5f;

    /// <summary>A charmed llama's follow speed: the game's speed x levels (x 1.5 with the Mastery).</summary>
    public static float FollowSpeed(float baseSpeed, float percent, bool mastery) =>
        baseSpeed * Factor(percent) * (mastery ? MasteryFollowMultiplier : 1f);

    // --- Push: crab kickers -----------------------------------------------------------------------------------------

    /// <summary>Crab goalkeepers standing around the push zone ...</summary>
    public const int GuardCount = 6;

    /// <summary>... this far outside its edge (negative: just inside it).</summary>
    public const float GuardRingOffset = -0.5f;

    /// <summary>Goalkeeper model size (FleshCrab copy).</summary>
    public const float GuardScale = 1.4f;

    /// <summary>A core within this many units of the zone's edge gets kicked in by the nearest goalkeeper.</summary>
    public const float GuardReach = 4.5f; // Stefan 12-03: 7 kicked cores in from too far away

    /// <summary>A goalkeeper's dash out, kick and walk back, in seconds.</summary>
    public const float GuardTripSeconds = 2.4f; // Stefan 12-03: 1.6 was too fast to follow

    /// <summary>Seconds between two kicks of the same core.</summary>
    public const float KickCooldown = 3f;

    /// <summary>A kick's force as a multiple of the core's own push force (the game's player push).</summary>
    public const float KickForceFactor = 3.2f; // r32: 2.6 moved a core only 0.4 m a kick; back to the tested force

    /// <summary>
    /// No kicks this many seconds after the objective starts (Stefan 12-03: three of five cores were in before he had
    /// found the objective).
    /// </summary>
    public const float PushGraceSeconds = 15f;

    /// <summary>A goalkeeper only kicks a core while a player is this close to it: they help, they don't play alone.</summary>
    public const float KickPlayerNear = 12f;

    /// <summary>How far behind the core (seen from the zone) the crab stands to kick it.</summary>
    public const float KickStandOff = 1.4f;

    /// <summary>
    /// A goalkeeper's pose at <paramref name="t"/> (0..1 of its trip; outside it: idle). Out: a quick scuttle in two
    /// low hops. Kick: crouch, then lunge with a pitch forward (the kick lands as this phase starts). Back: a slower
    /// scuttle home.
    /// </summary>
    public static GuardPose GuardPose(float t)
    {
        const float outEnd = 0.3f, kickEnd = 0.45f;
        if (t < 0f || t >= 1f) return new GuardPose(GuardPhase.Idle, 0f, 0.03f, 0f, 0f, (1f, 1f));
        if (t < outEnd)
        {
            var k = t / outEnd;
            var eased = k * k * (3f - 2f * k);
            var hop = MathF.Abs(MathF.Sin(k * MathF.PI * 2f)) * 0.35f;
            return new GuardPose(GuardPhase.Out, eased, hop, 0f, -8f, (1f, 1f));
        }

        if (t < kickEnd)
        {
            var k = (t - outEnd) / (kickEnd - outEnd);
            var lunge = MathF.Sin(k * MathF.PI) * 0.6f;
            var squash = 1f - MathF.Sin(k * MathF.PI) * 0.18f;
            return new GuardPose(GuardPhase.Kick, 0f, 0.05f, lunge, 18f * MathF.Sin(k * MathF.PI), (1f / MathF.Sqrt(squash), squash));
        }

        var b = (t - kickEnd) / (1f - kickEnd);
        var back = b * b * (3f - 2f * b);
        var step = MathF.Abs(MathF.Sin(b * MathF.PI * 3f)) * 0.12f;
        return new GuardPose(GuardPhase.Back, back, step, 0f, 0f, (1f, 1f));
    }


    // --- Capture: circle pulse --------------------------------------------------------------------------------------

    /// <summary>Seconds between two pulses of one circle.</summary>
    public const float PulseInterval = 3f;

    /// <summary>A circle pulses once it is this full (a one-circle objective ends when its circle is full).</summary>
    public const float PulseFromFill = 0.5f;

    /// <summary>The pulse reaches this far beyond the circle's edge (multiple of its radius).</summary>
    public const float PulseRadiusFactor = 1.35f;

    /// <summary>Pulse damage: this share of a normal enemy's max Health.</summary>
    public const float PulseHealthShare = 0.15f;

    /// <summary>Knockback speed (units/s) and time of a pulse.</summary>
    public const float PulseKnockSpeed = 22f;
    public const float PulseKnockSeconds = 0.45f;

    // --- Sacrifice: altar lure --------------------------------------------------------------------------------------

    public const float LureInterval = 4f;
    public const float LureRadius = 18f;
    public const float LureSpeed = 11f;
    public const float LureSeconds = 2f;
    public const float LureMaxSpeed = 45f;
    public const float LureRepull = 0.3f;

    // --- Collect: treasure sniffer ----------------------------------------------------------------------------------

    /// <summary>Shy (running-away) collectables spawn this many times as often.</summary>
    public const float ShyChanceMultiplier = 3f;

    public const float SnifferSpeed = 9f;

    /// <summary>The sniffer stops this far from the item (so the item stays visible) and waits.</summary>
    public const float SnifferWaitDistance = 2.6f;

    // --- Hunt: golden frenzy (Stefan 12-02, replaces "everyone's enemy") ------------------------------------------

    /// <summary>Killing the golden hunt target gives the wizard this long of ...</summary>
    public const float FrenzySeconds = 15f;

    /// <summary>... this much more fire rate (%) ...</summary>
    public const float FrenzyFireRatePercent = 40f;

    /// <summary>... and this much more move speed (%), shown as a gold circle this wide under the wizard.</summary>
    public const float FrenzyMovePercent = 25f;
    public const float FrenzyAuraRadius = 2.4f;

    /// <summary>The frenzy circle turns this many degrees a second ...</summary>
    public const float FrenzySpinDegrees = 50f;

    /// <summary>... breathes by this much of its size, this often ...</summary>
    public const float FrenzyBreath = 0.07f;
    public const float FrenzyBreathHz = 1.2f;

    /// <summary>... and sends a gold ripple out from under the wizard this often.</summary>
    public const float FrenzyRippleSeconds = 0.9f; // r22: 1.6 vanished under the wizard's own spell effects

    // old "everyone's enemy" bite rules, kept for reference and tests

    public const float HuntRadius = 14f;
    public const int HuntMaxBiters = 8;
    public const float HuntPullSpeed = 4.5f;
    public const float BiteRange = 2.5f;

    /// <summary>Each biting enemy takes this share of the target's max Health per second ...</summary>
    public const float BiteSharePerSecond = 0.006f;

    /// <summary>... and all biters together at most this share per second.</summary>
    public const float BiteCapPerSecond = 0.012f;

    /// <summary>Bites never take the target below this share of its max Health: the kill is always the players'.</summary>
    public const float BiteFloor = 0.35f;

    /// <summary>The target's Health lost to biting this tick.</summary>
    public static float BiteDamage(float targetMaxHealth, int biters, float seconds)
    {
        if (!(targetMaxHealth > 0f) || biters <= 0 || !(seconds > 0f) || !float.IsFinite(targetMaxHealth)) return 0f;
        var share = Math.Min(BiteSharePerSecond * biters, BiteCapPerSecond);
        return targetMaxHealth * share * seconds;
    }

    // --- Petrified: stone wave (Stefan 12-02) --------------------------------------------------------------------

    /// <summary>A broken statue sends out a ring this wide (m) ...</summary>
    public const float StoneWaveRadius = 7f;

    /// <summary>... that takes this long to run out ...</summary>
    public const float StoneWaveSeconds = 0.5f;

    /// <summary>... and every normal enemy inside turns to stone (frozen) this long.</summary>
    public const float StoneSeconds = 3f;

    public static bool InStoneWave(float distance) => distance <= StoneWaveRadius;

    /// <summary>Order spare mistake: the wrong press plays out, then the order comes back after this long (s).</summary>
    public const float SpareRestoreDelay = 1.2f;

    /// <summary>Altar lure pulls enemies this far into the altar's area (share of its radius).</summary>
    public const float LureInnerShare = 0.35f;

    /// <summary>Friendly mushrooms walk to the player at this speed (m/s) and stop this close.</summary>
    public const float ShySpeed = 6f;
    public const float ShyStopDistance = 1.5f;

    /// <summary>Hunt bites land this often (s); each is a visible chomp with the game's hit flash.</summary>
    public const float BiteInterval = 0.8f;

    // --- Herding pen (ported from the Llama Pen mod) ------------------------------------------------------------------

    /// <summary>A llama still walking this long after its decharm is stopped (its pen spot was probably unreachable).</summary>
    public const float MaxPenWalkSeconds = 10f;

    /// <summary>
    /// Where a just-decharmed llama walks to: 15-45% of the pen's radius from its center, on the side it came in from
    /// (turned at most 60 degrees), so llamas spread out. Randoms are 0..1.
    /// </summary>
    public static (float X, float Z) PenSpot(float lamaX, float lamaZ, float centerX, float centerZ, float penRadius, float distanceRandom, float turnRandom)
    {
        var (ux, uz) = Direction(centerX, centerZ, lamaX, lamaZ);
        if (ux == 0f && uz == 0f) ux = 1f;
        var angle = (Math.Clamp(turnRandom, 0f, 1f) * 2f - 1f) * 60f * MathF.PI / 180f;
        var cos = MathF.Cos(angle);
        var sin = MathF.Sin(angle);
        var distance = penRadius * (0.15f + 0.30f * Math.Clamp(distanceRandom, 0f, 1f));
        return (centerX + (ux * cos - uz * sin) * distance, centerZ + (ux * sin + uz * cos) * distance);
    }

    // --- Clean: paint with spells -----------------------------------------------------------------------------------

    public const float SplashRadius = 2.2f;

    /// <summary>At most one splash per this many seconds (a beam spell hits many times a second).</summary>
    public const float SplashInterval = 0.12f;

    // --- Order: lightning fence -------------------------------------------------------------------------------------

    /// <summary>An enemy this close to a fence beam gets zapped.</summary>
    public const float FenceReach = 1.1f;

    public const float ZapInterval = 0.5f;

    /// <summary>A zap: this share of a normal enemy's max Health.</summary>
    public const float ZapHealthShare = 0.1f;

    // --- shared -----------------------------------------------------------------------------------------------------

    /// <summary>Bosses and elites take this fraction of the normal share (pulse and zap would melt them otherwise).</summary>
    public const float ToughShareFactor = 0.15f;

    /// <summary>Damage for a share-of-max-Health effect; tough enemies (bosses, elites) take less.</summary>
    public static float ShareDamage(float maxHealth, float share, bool tough)
    {
        if (!(maxHealth > 0f) || !float.IsFinite(maxHealth) || !(share > 0f)) return 0f;
        return maxHealth * share * (tough ? ToughShareFactor : 1f);
    }

    /// <summary>Distance on the ground plane from (px, pz) to the segment (ax, az)-(bx, bz).</summary>
    public static float SegmentDistance(float px, float pz, float ax, float az, float bx, float bz)
    {
        var dx = bx - ax;
        var dz = bz - az;
        var lengthSq = dx * dx + dz * dz;
        var t = lengthSq > 1e-6f ? Math.Clamp(((px - ax) * dx + (pz - az) * dz) / lengthSq, 0f, 1f) : 0f;
        var cx = ax + t * dx - px;
        var cz = az + t * dz - pz;
        return MathF.Sqrt(cx * cx + cz * cz);
    }

    /// <summary>Unit direction on the ground plane from (fx, fz) to (tx, tz); (0, 0) when they are on top of each other.</summary>
    public static (float X, float Z) Direction(float fx, float fz, float tx, float tz)
    {
        var dx = tx - fx;
        var dz = tz - fz;
        var length = MathF.Sqrt(dx * dx + dz * dz);
        return length < 1e-4f ? (0f, 0f) : (dx / length, dz / length);
    }

    /// <summary>Ground distance.</summary>
    public static float Distance(float ax, float az, float bx, float bz)
    {
        var dx = bx - ax;
        var dz = bz - az;
        return MathF.Sqrt(dx * dx + dz * dz);
    }

    /// <summary>
    /// Where a core's crabs wait: on the far side of the core from the zone (so a kick sends it zone-wards), spread
    /// <paramref name="spreadDegrees"/> apart, <paramref name="gap"/> units behind the core.
    /// </summary>
    public static (float X, float Z) CrabSpot(float coreX, float coreZ, float zoneX, float zoneZ, int index, int count, float gap, float spreadDegrees = 50f)
    {
        var (ux, uz) = Direction(zoneX, zoneZ, coreX, coreZ); // from the zone through the core: "behind" it
        if (ux == 0f && uz == 0f) ux = 1f;
        var offset = count <= 1 ? 0f : (index - (count - 1) / 2f) * spreadDegrees;
        var a = offset * MathF.PI / 180f;
        var cos = MathF.Cos(a);
        var sin = MathF.Sin(a);
        var dx = ux * cos - uz * sin;
        var dz = ux * sin + uz * cos;
        return (coreX + dx * gap, coreZ + dz * gap);
    }
}

/// <summary>Per-key cooldowns (pulses per circle, kicks per core, zaps per enemy), in seconds of game time.</summary>
public sealed class Cooldowns
{
    private readonly Dictionary<long, float> _next = new();

    /// <summary>True (and restarts the cooldown) when <paramref name="key"/> is ready at <paramref name="now"/>.</summary>
    public bool TryUse(long key, float now, float interval)
    {
        if (_next.TryGetValue(key, out var next) && now < next) return false;
        _next[key] = now + interval;
        return true;
    }

    public bool Ready(long key, float now) => !_next.TryGetValue(key, out var next) || now >= next;

    public void Clear() => _next.Clear();

    public int Count => _next.Count;
}

/// <summary>
/// Lightning fence (Order): the pillars pressed correctly so far, in order. Each new correct pillar links to the
/// previous one; a wrong press resets the sequence (the game resets it too), so the fence comes down.
/// </summary>
public sealed class FenceChain
{
    private readonly List<int> _pillars = new();

    public IReadOnlyList<int> Pillars => _pillars;

    /// <summary>The links, each as (from pillar, to pillar).</summary>
    public IEnumerable<(int From, int To)> Links()
    {
        for (var i = 1; i < _pillars.Count; i++) yield return (_pillars[i - 1], _pillars[i]);
    }

    public int LinkCount => Math.Max(0, _pillars.Count - 1);

    /// <summary>A correct press. Returns true when it added a link. Pressing the same pillar twice in a row adds nothing.</summary>
    public bool Correct(int pillar)
    {
        if (_pillars.Count > 0 && _pillars[^1] == pillar) return false;
        _pillars.Add(pillar);
        return _pillars.Count > 1;
    }

    public void Wrong() => _pillars.Clear();

    public void Clear() => _pillars.Clear();
}

/// <summary>
/// Which upgrades run: all of them with the Mastery; without it, the ones switched on by a test hotkey (Alt+digit) or
/// by the self-test. Switches last until the game closes.
/// </summary>
public sealed class TaskSwitches
{
    private readonly HashSet<TaskUpgrade> _forced = new();

    /// <summary>Flips one upgrade's test switch; returns its new state.</summary>
    public bool Toggle(TaskUpgrade upgrade)
    {
        if (_forced.Remove(upgrade)) return false;
        _forced.Add(upgrade);
        return true;
    }

    public void Force(TaskUpgrade upgrade, bool on)
    {
        if (on) _forced.Add(upgrade);
        else _forced.Remove(upgrade);
    }

    public bool IsForced(TaskUpgrade upgrade) => _forced.Contains(upgrade);

    public bool IsOn(TaskUpgrade upgrade, bool mastery) => mastery || _forced.Contains(upgrade);

    public bool Any => _forced.Count > 0;

    public void Clear() => _forced.Clear();
}

/// <summary>What a crab goalkeeper is doing.</summary>
public enum GuardPhase
{
    Idle,
    Out,
    Kick,
    Back,
}

/// <summary>A goalkeeper's pose: phase, travel along it (0..1), lift off the ground, lunge forward, pitch (degrees) and squash (X/Z, Y).</summary>
public readonly record struct GuardPose(GuardPhase Phase, float Travel, float Lift, float Lunge, float Pitch, (float X, float Y) Squash);
