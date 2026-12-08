namespace SpellBrigadeArcane.Game;

using System;
using System.Linq;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SpellBrigadeArcane.Core;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The objective upgrades themselves (and the level bonus per objective). <see cref="Taskmaster"/> calls
/// <see cref="Tick"/> every frame with the running objective. Patch-free except for the owner's hits (TaskmasterHook).
/// </summary>
internal static class TaskUpgrades
{
    private static readonly System.Random Rng = new();
    private static readonly Cooldowns Cool = new();
    private static readonly HashSet<int> Done = new();
    private static readonly Dictionary<int, float> LastTimer = new();
    private static readonly Dictionary<int, float> BaseFollow = new();
    private static readonly Dictionary<int, float> PenWalks = new();
    private static readonly List<GameObject> Helpers = new();
    private static readonly HashSet<int> Biters = new();
    private static readonly Dictionary<int, int> OrderStates = new();
    private static readonly FenceChain Fence = new();
    private static readonly List<GameObject> Splashes = new();

    private static float _lastProgress = -1f;
    private static GameObject? _sniffer;
    private static WorldLabel? _label;
    private static float _lastSplash = -100f;
    private static float _lastTick;

    // counters for the log and the self-test (reset per objective)
    public static int Charmed, Pulses, PulseHits, Lures, Lured, Kicks, Decharmed, Bites, Paints, Zaps, ScaledHits;
    public static float BonusProgress, BiteDamage;
    public static int SplashLayer = -2;


    /// <summary>The last time limit the levels lengthened (seconds before, after), for the self-test.</summary>
    public static (float Before, float After) LastTimer2;

    public static void Begin(float now)
    {
        End();
        _lastTick = now;
        _begunAt = now;
    }

    private static float _begunAt;

    /// <summary>Self-test: kick without the start grace and without a player next to the core.</summary>
    public static bool KickAnywhere;

    /// <summary>A living wizard within <paramref name="reach"/> of a spot (any player, for co-op).</summary>
    private static bool PlayerNear(Vector3 at, float reach)
    {
        var players = PlayerAccess.Identities();
        if (players == null) return false;
        for (var i = 0; i < players.Count; i++)
        {
            var body = players[i] == null ? null : players[i].currentGameplayPlayer;
            if (body == null) continue;
            var p = body.transform.position;
            if (TaskmasterRules.Distance(p.x, p.z, at.x, at.z) <= reach) return true;
        }

        return false;
    }

    public static string Summary() => FormattableString.Invariant(
        $"Charmed {Charmed}, pulses {Pulses} ({PulseHits} hits), lures {Lures} ({Lured} pulled), kicks {Kicks}, decharmed {Decharmed}, bites {Bites} ({BiteDamage:0} dmg), stone waves {Waves} ({Stoned} stoned), paints {Paints}, zaps {Zaps}, owner hits scaled {ScaledHits}, bonus progress {BonusProgress:0.##}.");

    public static void End()
    {
        Cool.Clear();
        KickAnywhere = false;
        Done.Clear();
        LastTimer.Clear();
        BaseFollow.Clear();
        PenWalks.Clear();
        foreach (var helper in Helpers) if (helper != null) Object.Destroy(helper);
        Helpers.Clear();
        Guards.Clear();
        GuardSizes.Clear();
        Biters.Clear();
        Luring.Clear();
        OrderStates.Clear();
        OrderSpare.Clear();
        Fence.Clear();
        TaskFx.ClearBeams();
        foreach (var splash in Splashes) if (splash != null) Object.Destroy(splash);
        Splashes.Clear();
        _sniffer = null;
        Tamed.Clear();
        _altarColour = null;
        HuntHealth = null;
        UpdateStone(0f, true);
        _petrified = null;
        StatueSpots.Clear();
        _clean = null;
        _label?.Destroy();
        _label = null;
        _markRing = null;
        _markBeam = null;
        _markCircle = null;
        _lastProgress = -1f;
        Charmed = Pulses = PulseHits = Lures = Lured = Kicks = Decharmed = Bites = Waves = Stoned = Paints = Zaps = ScaledHits = 0;
        BonusProgress = BiteDamage = 0f;
        LastTimer2 = (0f, 0f);
    }

    /// <summary>Between objectives: nothing lingers yet (kept as the hook for later effects).</summary>
    public static void Linger(float now)
    {
        UpdateStone(now);
    }

    public static void Tick(TaskUpgrade kind, IAmObjective objective, float now)
    {
        var dt = Math.Clamp(now - _lastTick, 0f, 0.25f);
        _lastTick = now;
        UpdateStone(now);
        var host = Taskmaster.IsHost;
        switch (kind)
        {
            case TaskUpgrade.Herding when host:
                Herding(objective.TryCast<HerdingObjectiveManager>(), now);
                break;
            case TaskUpgrade.Push when host:
                Push(objective.TryCast<PushObjectiveManager>(), now);
                break;
            case TaskUpgrade.Capture when host:
                Capture(objective.TryCast<CaptureObjectiveManager>(), now);
                break;
            case TaskUpgrade.Sacrifice when host:
                Sacrifice(objective.TryCast<SacrificeObjectiveManager>(), now);
                break;
            case TaskUpgrade.Collect:
                Collect(objective.TryCast<CollectObjectiveManager>(), now, dt);
                break;
            case TaskUpgrade.Hunt: // every PC: each gives its own wizard the frenzy
                Hunt(objective.TryCast<HuntTargetObjective>(), now, dt);
                break;
            case TaskUpgrade.Petrified when host:
                Petrified(objective.TryCast<PetrifiedEnemiesObjectiveManager>(), now);
                break;
            case TaskUpgrade.Clean when host:
                Clean(objective.TryCast<CleanObjectiveManager>());
                break;
            case TaskUpgrade.Order when host:
                Order(objective.TryCast<OrderObjective>(), now);
                break;
        }
    }

    // ================================================================================================================
    // Herding: pen (the Llama Pen mod's behaviour, unless that mod is installed) + faster following
    // ================================================================================================================

    private static void Herding(HerdingObjectiveManager? herd, float now)
    {
        if (herd == null || herd.isDespawning) return;
        var list = herd.currentHerdingTargets;
        if (list == null) return;
        var upgrade = Taskmaster.On(TaskUpgrade.Herding);
        for (var i = 0; i < list.Count; i++)
        {
            var lama = list[i];
            if (lama == null || !lama.IsOwner || lama.isDespawning) continue;
            var id = lama.GetInstanceID();
            if (!BaseFollow.TryGetValue(id, out var baseSpeed))
            {
                baseSpeed = lama.followSpeed;
                BaseFollow[id] = baseSpeed;
            }

            var speed = TaskmasterRules.FollowSpeed(baseSpeed, Taskmaster.ProgressPercent, upgrade);
            if (Math.Abs(lama.followSpeed - speed) > 0.001f)
            {
                lama.followSpeed = speed;
                ModLog.InfoOnce("tm-follow", FormattableString.Invariant($"Taskmaster: charmed llamas follow at {speed:0.##} (game {baseSpeed:0.##})."));
            }

            if (!upgrade || Taskmaster.LlamaPenInstalled) continue;
            WatchPenWalk(lama, id, now);
            if (!lama.IsInZone || !lama.WillFollowHerders || !Done.Add(id)) continue;
            Decharm(lama, id, now);
        }
    }

    private static void Decharm(HerdingTarget lama, int id, float now)
    {
        lama.SetWillFollowHerders(false);
        try
        {
            var center = lama.GetZonePosition();
            var p = lama.transform.position;
            var (x, z) = TaskmasterRules.PenSpot(p.x, p.z, center.x, center.z, HerdingObjectiveManager.ZoneRadius, (float)Rng.NextDouble(), (float)Rng.NextDouble());
            var spot = new Vector3(x, p.y, z);
            lama.TransitionToWalkingState();
            var walking = lama.currentState == null ? null : lama.currentState.TryCast<HerdingTargetWalkingState>();
            if (walking != null) walking.targetPosition = spot;
            lama.WalkTowards(spot);
            PenWalks[id] = now;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("tm-pen-walk", $"Taskmaster: walking a llama into the pen failed ({ex.GetType().Name}: {ex.Message}); it just stops following.");
        }

        var animation = lama.GetAnimationPlayer();
        if (animation != null) animation.SetIsLoving(false);
        Decharmed++;
        ModLog.Info($"Taskmaster: llama {id} reached the pen and stays there (decharmed).");
    }

    /// <summary>The game's walking state has no timeout: stop a walk that hasn't arrived after 10 s (Llama Pen's watchdog).</summary>
    private static void WatchPenWalk(HerdingTarget lama, int id, float now)
    {
        if (!PenWalks.TryGetValue(id, out var since)) return;
        var state = lama.currentState == null ? "" : lama.currentState.GetIl2CppType().Name;
        if (!state.Contains("Walking"))
        {
            PenWalks.Remove(id);
            return;
        }

        if (now - since < TaskmasterRules.MaxPenWalkSeconds) return;
        PenWalks.Remove(id);
        lama.TransitionToIdleState();
    }

    // ================================================================================================================
    // Push: crab goalkeepers around the zone (+ levels: stronger pushes)
    // ================================================================================================================

    private sealed class Guard
    {
        public GameObject? Model;
        public Vector3 Post;
        public Vector3 From;
        public Vector3 To;
        public float Start = -100f;

        // 0.7.1: the kick lands when the crab reaches the core, not when it sets off (the core used to fly off first)
        public PushObjectivePushable? Core;
        public bool Kicked = true;
    }

    private static readonly List<Guard> Guards = new();

    public static int GuardsPosted => Guards.Count;

    private static void Push(PushObjectiveManager? push, float now)
    {
        if (push == null || push.isDespawning) return;
        var cores = push.spawnedPushables;
        if (cores == null) return;
        var zone = push.transform.position;
        var zoneRadius = push.zoneRadius;
        var upgrade = Taskmaster.On(TaskUpgrade.Push);
        if (upgrade && Guards.Count == 0) PostGuards(zone, zoneRadius);
        for (var i = 0; i < cores.Count; i++)
        {
            var core = cores[i];
            if (core == null || core.isDespawning) continue;
            var id = core.GetInstanceID();
            if (Done.Add(id) && Taskmaster.Factor > 1f)
            {
                core.pushForce *= Taskmaster.Factor;
                ModLog.InfoOnce("tm-pushforce", FormattableString.Invariant($"Taskmaster: cores push {Taskmaster.Factor:0.##}x as hard."));
            }

            if (!upgrade || core.isInZone || !core.IsOwner) continue;
            var c = core.transform.position;
            var fromCenter = TaskmasterRules.Distance(c.x, c.z, zone.x, zone.z);
            if (fromCenter > zoneRadius + TaskmasterRules.GuardReach) continue; // not near the goal yet
            // 12-03: give the player time to find the objective, and only help with cores a player is working on
            if (!KickAnywhere && (now - _begunAt < TaskmasterRules.PushGraceSeconds || !PlayerNear(c, TaskmasterRules.KickPlayerNear))) continue;
            var guard = NearestGuard(c, now);
            if (guard == null || !Cool.TryUse(id, now, TaskmasterRules.KickCooldown)) continue;
            var (dx, dz) = TaskmasterRules.Direction(c.x, c.z, zone.x, zone.z);
            if (dx == 0f && dz == 0f) continue;

            // the guard dashes to the far side of the core; the kick itself lands on arrival (MoveGuards)
            guard.From = guard.Model == null ? guard.Post : guard.Model.transform.position;
            guard.To = new Vector3(c.x - dx * TaskmasterRules.KickStandOff, zone.y, c.z - dz * TaskmasterRules.KickStandOff);
            guard.Start = now;
            guard.Core = core;
            guard.Kicked = false;
            if (guard.Model == null) Kick(guard, zone, now); // invisible helper: no run-up to wait for
        }

        MoveGuards(zone, now);
    }

    /// <summary>The kick itself: the core flies zone-wards from where it is now, with the game's push feedback and a gold burst.</summary>
    private static void Kick(Guard guard, Vector3 zone, float now)
    {
        guard.Kicked = true;
        var core = guard.Core;
        guard.Core = null;
        if (core == null || core.isDespawning || core.isInZone) return;
        var c = core.transform.position;
        var (dx, dz) = TaskmasterRules.Direction(c.x, c.z, zone.x, zone.z);
        if (dx == 0f && dz == 0f) return;
        core.AddForce(new Vector3(dx, 0f, dz) * (core.pushForce * TaskmasterRules.KickForceFactor));
        try
        {
            var body = Taskmaster.Identity?.currentGameplayPlayer;
            var pusher = body == null ? null : body.GetComponent<GameplayPlayer>();
            if (pusher != null) core.SetLastPusherId(pusher); // needed: without it the kick barely moves the core
            core.PlayPushFeedbackRpc();
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("tm-kick-feedback", $"Taskmaster: the kick's feedback failed ({ex.GetType().Name}: {ex.Message}).");
        }

        // the burst sits where crab and core meet, small enough not to hide either
        var hit = Vector3.Lerp(guard.To, c, 0.5f);
        // r22: the shockwave ring swallowed the crab and flashed it white; a small burst at the contact point is enough
        hit = Vector3.Lerp(guard.To, c, 0.7f);
        GameVfx.Play(GameVfx.Burst, hit + Vector3.up * 0.3f, 1.1f, 0.8f, TaskFx.Gold, false);
        CueSound.Play(CueSound.CrabKick, hit);
        Kicks++;
        if (Kicks <= 3)
        {
            var fromCenter = TaskmasterRules.Distance(c.x, c.z, zone.x, zone.z);
            ModLog.Info(FormattableString.Invariant($"Taskmaster: a crab goalkeeper kicked core {core.GetInstanceID()} into the zone ({fromCenter:0.#} from its centre)."));
        }
    }

    /// <summary>Crab goalkeepers evenly around the zone's edge, facing out.</summary>
    private static void PostGuards(Vector3 zone, float zoneRadius)
    {
        var ring = zoneRadius + TaskmasterRules.GuardRingOffset;
        for (var i = 0; i < TaskmasterRules.GuardCount; i++)
        {
            var a = i * MathF.PI * 2f / TaskmasterRules.GuardCount;
            var post = new Vector3(zone.x + MathF.Cos(a) * ring, zone.y, zone.z + MathF.Sin(a) * ring);
            var model = TaskFx.Creature(EnemyType.FleshCrab, "TaskmasterGoalkeeper", TaskmasterRules.GuardScale);
            if (model != null) Helpers.Add(model);
            Guards.Add(new Guard { Model = model, Post = post, From = post, To = post });
        }

        ModLog.Info(FormattableString.Invariant($"Taskmaster: {Guards.Count} crab goalkeepers around the push zone (radius {zoneRadius:0.#})."));
    }

    /// <summary>A free guard (not mid-kick) nearest to the core, within its reach of the core.</summary>
    private static Guard? NearestGuard(Vector3 core, float now)
    {
        Guard? best = null;
        var bestDistance = float.MaxValue;
        foreach (var g in Guards)
        {
            if (now - g.Start < TaskmasterRules.GuardTripSeconds) continue;
            var d = TaskmasterRules.Distance(g.Post.x, g.Post.z, core.x, core.z);
            if (d > TaskmasterRules.GuardReach + 2f || d >= bestDistance) continue;
            best = g;
            bestDistance = d;
        }

        return best;
    }

    /// <summary>
    /// Guards scuttle out to their core in a low hop, wind up, kick on arrival, then scuttle back to their post; idle
    /// ones face out with a small sideways shuffle. (0.7.1: they used to slide flat and kick before they got there.)
    /// </summary>
    private static void MoveGuards(Vector3 zone, float now)
    {
        for (var i = 0; i < Guards.Count; i++)
        {
            var g = Guards[i];
            if (g.Model == null) continue;
            var t = (now - g.Start) / TaskmasterRules.GuardTripSeconds;
            var pose = TaskmasterRules.GuardPose(t);

            // keep running at the core while it rolls, so the crab meets it
            if (!g.Kicked && g.Core != null && !g.Core.isDespawning)
            {
                var c = g.Core.transform.position;
                var (dx, dz) = TaskmasterRules.Direction(c.x, c.z, zone.x, zone.z);
                if (dx != 0f || dz != 0f) g.To = new Vector3(c.x - dx * TaskmasterRules.KickStandOff, zone.y, c.z - dz * TaskmasterRules.KickStandOff);
            }

            if (!g.Kicked && pose.Phase != GuardPhase.Out) Kick(g, zone, now);

            Vector3 at;
            Vector3 look;
            switch (pose.Phase)
            {
                case GuardPhase.Out:
                    at = Vector3.Lerp(g.From, g.To, pose.Travel);
                    look = g.To - g.From;
                    break;
                case GuardPhase.Kick:
                    at = g.To;
                    look = zone - g.To;
                    break;
                case GuardPhase.Back:
                    at = Vector3.Lerp(g.To, g.Post, pose.Travel);
                    look = g.Post - g.To;
                    break;
                default:
                    var side = new Vector3(-(g.Post.z - zone.z), 0f, g.Post.x - zone.x).normalized;
                    at = g.Post + side * (0.15f * MathF.Sin(now * 1.7f + i * 1.3f));
                    look = g.Post - zone;
                    break;
            }

            // lunge forward into the kick
            var forward = look;
            forward.y = 0f;
            if (forward.sqrMagnitude > 0.001f) at += forward.normalized * pose.Lunge;
            at.y = zone.y + pose.Lift;
            g.Model.transform.position = at;
            if (forward.sqrMagnitude > 0.001f)
            {
                var turn = Quaternion.LookRotation(forward);
                g.Model.transform.rotation = Quaternion.Slerp(g.Model.transform.rotation, turn * Quaternion.Euler(pose.Pitch, 0f, 0f), 0.35f);
            }

            g.Model.transform.localScale = Vector3.Scale(GuardSize(g), new Vector3(pose.Squash.X, pose.Squash.Y, pose.Squash.X));
        }
    }

    private static readonly Dictionary<IntPtr, Vector3> GuardSizes = new();

    private static Vector3 GuardSize(Guard g)
    {
        var model = g.Model!;
        if (!GuardSizes.TryGetValue(model.Pointer, out var size))
        {
            size = model.transform.localScale;
            GuardSizes[model.Pointer] = size;
        }

        return size;
    }

    // ================================================================================================================
    // Capture: circle pulse (+ levels: circles fill faster while you stand in them)
    // ================================================================================================================

    private static void Capture(CaptureObjectiveManager? capture, float now)
    {
        if (capture == null || capture.isDespawning) return;
        var points = capture.spawnedCapturePoints;
        if (points == null) return;
        var player = Taskmaster.OwnerPosition();
        for (var i = 0; i < points.Count; i++)
        {
            var point = points[i];
            if (point == null || point.isHidden || !point.IsOwner) continue;
            var id = point.GetInstanceID();
            var center = point.transform.position;
            var radius = point.currentRadius;
            var inside = Taskmaster.OwnerEverywhere || (player != null && TaskmasterRules.Distance(player.Value.x, player.Value.z, center.x, center.z) <= radius);

            // levels: the game raised captureTimer this frame; add the same again x (factor - 1) while the owner is in it
            var timer = point.captureTimer;
            if (LastTimer.TryGetValue(id, out var last) && timer > last && inside && Taskmaster.Factor > 1f && point.captureTimeInSeconds > 0f)
            {
                var extra = Math.Min((timer - last) * (Taskmaster.Factor - 1f), point.captureTimeInSeconds - timer);
                if (extra > 0f)
                {
                    point.captureTimer = timer + extra;
                    BonusProgress += extra / point.captureTimeInSeconds;
                    timer += extra;
                }
            }

            LastTimer[id] = timer;
            if (!Taskmaster.On(TaskUpgrade.Capture)) continue;
            var fill = point.captureTimeInSeconds > 0f ? timer / point.captureTimeInSeconds : 0f;
            if (fill < TaskmasterRules.PulseFromFill || !Cool.TryUse(id, now, TaskmasterRules.PulseInterval)) continue;
            Pulse(center, radius * TaskmasterRules.PulseRadiusFactor);
        }
    }

    private static void Pulse(Vector3 center, float reach)
    {
        Pulses++;
        CueSound.Play(CueSound.CirclePulse, center, 0.8f);
        GameVfx.Play(GameVfx.MagicCircle, center + Vector3.up * 0.05f, reach * 0.6f, 1.2f, TaskFx.Gold, bright: true); // a painted flash of the whole circle
        if (GameVfx.Play(GameVfx.Shockwave, center, reach, 2.5f, TaskFx.Gold, GameVfx.ShockwaveDrops) == null)
        {
            TaskFx.Ring(center, reach * 0.3f, reach, 0.6f, TaskFx.Gold, 0.45f);
            TaskFx.Ring(center, reach * 0.15f, reach * 0.8f, 0.45f, new Color(1f, 0.95f, 0.7f, 0.8f), 0.2f);
        }
        foreach (var (enemy, health, distance) in EnemiesNear(center, reach))
        {
            var p = enemy.transform.position;
            var (dx, dz) = TaskmasterRules.Direction(center.x, center.z, p.x, p.z);
            Hurt(health, TaskmasterRules.ShareDamage(health.MaxHealth, TaskmasterRules.PulseHealthShare, Tough(enemy, health)));
            Knock(enemy, new Vector3(dx, 0f, dz), TaskmasterRules.PulseKnockSpeed, TaskmasterRules.PulseKnockSeconds);
            PulseHits++;
        }

        if (Pulses <= 3) ModLog.Info($"Taskmaster: circle pulse #{Pulses} ({PulseHits} hit(s) so far).");
    }

    // ================================================================================================================
    // Sacrifice: altar lure (+ levels: each sacrifice counts for more)
    // ================================================================================================================

    private static void Sacrifice(SacrificeObjectiveManager? sacrifice, float now)
    {
        if (sacrifice == null || sacrifice.hasEnded) return;
        var altar = sacrifice.activeSacrificePoint;
        if (altar == null || altar.isDespawning) return;

        var progress = sacrifice.progress == null ? 0f : sacrifice.progress.Value;
        if (_lastProgress >= 0f && progress > _lastProgress && Taskmaster.Factor > 1f)
        {
            var extra = (progress - _lastProgress) * (Taskmaster.Factor - 1f);
            altar.Progress(extra);
            BonusProgress += extra;
            progress = sacrifice.progress == null ? progress : sacrifice.progress.Value;
        }

        _lastProgress = progress;
        if (!Taskmaster.On(TaskUpgrade.Sacrifice)) return;
        var center = altar.transform.position;
        var inner = Math.Max(1.2f, altar.radius * TaskmasterRules.LureInnerShare);
        var stopAt = Math.Max(inner, altar.radius * 0.85f); // inside the area the altar takes over (enemies die there)
        if (Luring.Count > 0 && Cool.TryUse(11, now, TaskmasterRules.LureRepull)) Repull(center, stopAt, now);
        if (!Cool.TryUse(1, now, TaskmasterRules.LureInterval)) return;
        Lures++;
        CueSound.Play(CueSound.AltarLure, center, 0.8f);
        var tint = AltarColour(altar);
        var ringAt = center + Vector3.up * 0.4f;
        var windUp = GameVfx.Play(GameVfx.WindUp, center, TaskmasterRules.LureRadius, 2f, tint);
        GameVfx.Play(GameVfx.MagicCircle, center + Vector3.up * 0.05f, Math.Max(2f, altar.radius), TaskmasterRules.LureSeconds + 0.3f, tint, bright: true);
        if (windUp == null)
        {
            TaskFx.Ring(ringAt, TaskmasterRules.LureRadius, inner, 0.9f, tint, 0.45f);
            TaskFx.Ring(ringAt, TaskmasterRules.LureRadius * 0.7f, inner, 0.7f, Color.Lerp(tint, Color.white, 0.4f), 0.2f);
        }
        foreach (var (enemy, _, distance) in EnemiesNear(center, TaskmasterRules.LureRadius))
        {
            if (distance <= inner) continue;
            Luring[enemy.Pointer] = (enemy, now + TaskmasterRules.LureSeconds);
            if (!PullIn(enemy, center, inner)) continue;
            Lured++;
            TaskFx.Tether(enemy.transform, center, TaskmasterRules.LureSeconds + 0.15f, tint);
        }

        if (Luring.Count > 0) Cool.TryUse(11, now, TaskmasterRules.LureRepull); // first re-pull one step later
        if (Lures <= 3) ModLog.Info($"Taskmaster: altar lure #{Lures} ({Lured} enemy pull(s) so far).");
    }

    private static readonly Dictionary<IntPtr, (Enemy Enemy, float Until)> Luring = new();

    /// <summary>One knock toward the altar, strong enough for the game's knockback to cover the gap in one lure step.</summary>
    private static bool PullIn(Enemy enemy, Vector3 center, float inner)
    {
        var p = enemy.transform.position;
        var distance = TaskmasterRules.Distance(p.x, p.z, center.x, center.z);
        if (distance <= inner) return false;
        var (dx, dz) = TaskmasterRules.Direction(p.x, p.z, center.x, center.z);
        var knock = enemy.GetComponentInChildren<KnockbackController>();
        var multiplier = knock == null ? 1f : Math.Max(0.2f, knock.forceMultiplier);
        var seconds = TaskmasterRules.LureRepull;
        var speed = Math.Min(TaskmasterRules.LureMaxSpeed, 2f * (distance - inner) / TaskmasterRules.LureSeconds / multiplier);
        return Knock(enemy, new Vector3(dx, 0f, dz), Math.Max(speed, 6f), seconds);
    }

    /// <summary>During a lure the pull is renewed every few tenths of a second, until each enemy is inside the area.</summary>
    private static void Repull(Vector3 center, float inner, float now)
    {
        List<IntPtr>? done = null;
        foreach (var (key, (enemy, until)) in Luring)
        {
            if (enemy == null || enemy.WasCollected || now > until || !PullIn(enemy, center, inner)) (done ??= new List<IntPtr>()).Add(key);
        }

        if (done != null) foreach (var key in done) Luring.Remove(key);
    }

    private static Color? _altarColour;

    /// <summary>True when the material's shader has this property as a colour (GetColor on anything else makes Unity warn).</summary>
    private static bool IsColourProperty(Material m, string prop)
    {
        var shader = m.shader;
        if (shader == null) return false;
        var index = shader.FindPropertyIndex(prop);
        return index >= 0 && shader.GetPropertyType(index) == UnityEngine.Rendering.ShaderPropertyType.Color;
    }

    /// <summary>The sacrifice area's own colour (its first clearly coloured material); red-orange if none is found.</summary>
    private static Color AltarColour(SacrificePoint altar)
    {
        if (_altarColour != null) return _altarColour.Value;
        var picked = new Color(1f, 0.35f, 0.2f, 1f);
        var from = "default red-orange";
        var visual = altar.progressVisual;
        if (visual != null)
        {
            var c = visual.color;
            Color.RGBToHSV(c, out _, out var sat, out var val);
            if (sat >= 0.3f && val >= 0.25f)
            {
                picked = new Color(c.r / Math.Max(c.maxColorComponent, 0.001f), c.g / Math.Max(c.maxColorComponent, 0.001f), c.b / Math.Max(c.maxColorComponent, 0.001f), 1f);
                from = "the progress ring";
                goto found;
            }
        }

        foreach (var r in altar.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r.TryCast<ParticleSystemRenderer>() != null) continue;
            foreach (var m in r.sharedMaterials)
            {
                if (m == null) continue;
                foreach (var prop in new[] { "_BaseColor", "_Color", "_TintColor", "_EmissionColor", "_MainColor" })
                {
                    if (!IsColourProperty(m, prop)) continue;
                    var c = m.GetColor(prop);
                    Color.RGBToHSV(c, out _, out var sat, out var val);
                    if (sat < 0.35f || val < 0.25f) continue;
                    picked = new Color(c.r / Math.Max(c.maxColorComponent, 0.001f), c.g / Math.Max(c.maxColorComponent, 0.001f), c.b / Math.Max(c.maxColorComponent, 0.001f), 1f);
                    from = $"{r.name}/{m.name}.{prop}";
                    goto found;
                }
            }
        }

        found:
        _altarColour = picked;
        ModLog.Info($"Taskmaster: altar lure colour {picked} from {from}.");
        return picked;
    }

    // ================================================================================================================
    // Collect: treasure sniffer (+ levels: more time)
    // ================================================================================================================

    private static readonly HashSet<int> Tamed = new();

    private static void Collect(CollectObjectiveManager? collect, float now, float dt)
    {
        if (collect == null || collect.isDespawning) return;
        if (!Taskmaster.IsHost) return;
        LongerTimer(collect.timeLimitTimer, "Collect");
        if (!Taskmaster.On(TaskUpgrade.Collect)) return;
        if (Done.Add(collect.GetInstanceID() ^ 0x6C6C)) MoreShy(collect);
        var player = Taskmaster.OwnerPosition();
        var items = collect.currentCollectables;
        for (var i = 0; player != null && items != null && i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || item.hasBeenPickedUp || !item.isActiveAndEnabled) continue;
            var runner = item.GetComponent<RunAwayFromNearbyPlayers>();
            if (runner == null) continue;
            var nav = runner.navigationController;
            var shy = ShyNavigator(item);
            var agent = shy == null ? null : shy.agent;
            if (Tamed.Add(item.GetInstanceID()))
            {
                runner.enabled = false; // no more running away
                if (shy != null) shy.enabled = false; // its targeter would steer away from players; we steer its agent instead
                if (GameVfx.Play(GameVfx.Burst, item.transform.position, 1.8f, 1.5f, TaskFx.Green) == null) TaskFx.Ring(item.transform.position, 0.3f, 1.8f, 0.6f, TaskFx.Green, 0.2f);
                Charmed++;
                CueSound.Play(CueSound.MushroomCharm, item.transform.position);
                if (Charmed <= 3) ModLog.Info($"Taskmaster: a shy mushroom stops fleeing and comes to you (navigator {(shy == null ? "not found" : "found")}, agent {(agent == null ? "none" : agent.isOnNavMesh ? "on navmesh" : "off navmesh")}).");
            }

            // walk it to the player ourselves (its navigator only knows how to run away)
            var from = item.GetPosition();
            var to = player.Value;
            var gap = new Vector3(to.x - from.x, 0f, to.z - from.z);
            if (gap.magnitude > TaskmasterRules.ShyStopDistance)
            {
                var next = from + gap.normalized * Math.Min(gap.magnitude, TaskmasterRules.ShySpeed * dt);
                if (UnityEngine.AI.NavMesh.SamplePosition(next, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) next = hit.position;
                item.SetPosition(next);
                if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh) agent.Warp(next);
            }

            if (Cool.TryUse(item.GetInstanceID() ^ 0x5252, now, 1.5f) && GameVfx.Play(GameVfx.WindUp, item.transform.position, 1.4f, 1.5f, TaskFx.Green) == null)
                TaskFx.Ring(item.transform.position, 0.2f, 1.2f, 0.5f, TaskFx.Green, 0.12f);
        }
    }

    /// <summary>A shy (running-away) collectable: it has the game's run-away behaviour.</summary>
    public static bool IsShy(Component? c) => c != null && (c.GetComponentInChildren<RunAwayFromNearbyPlayers>(true) != null || c.name.Contains("Scared"));

    /// <summary>The running-away navigator of a collectable, wherever it sits in its object (null if it has none).</summary>
    private static bool _shyPartsLogged;

    public static CollectableScaredNavigator? ShyNavigator(Component? c)
    {
        if (c == null) return null;
        var controller = c.GetComponentInChildren<EnemyNavigationController>(true);
        var spawned = controller == null ? null : controller.GetNavigator();
        var fromController = spawned == null ? null : spawned.TryCast<CollectableScaredNavigator>();
        if (fromController != null) return fromController;
        var nav = c.GetComponentInChildren<CollectableScaredNavigator>(true);
        if (nav == null) nav = c.GetComponentInParent<CollectableScaredNavigator>();
        if (nav == null && c.transform.root != null) nav = c.transform.root.GetComponentInChildren<CollectableScaredNavigator>(true);
        if (nav == null && c.name.Contains("Scared") && !_shyPartsLogged && controller == null)
        {
            var parts = new List<string>();
            foreach (var comp in c.transform.root.GetComponentsInChildren<Component>(true))
                if (comp != null) parts.Add($"{comp.gameObject.name}:{comp.GetIl2CppType().Name}");
            _shyPartsLogged = true;
            ModLog.Info("Taskmaster: a Scared collectable without a CollectableScaredNavigator; parts: " + string.Join(", ", parts));
        }

        return nav;
    }

    private static void MoreShy(CollectObjectiveManager collect)
    {
        var list = collect.collectables;
        if (list == null) return;
        var parts = new List<string>();
        for (var i = 0; i < list.Count; i++)
        {
            var entry = list[i];
            var prefab = entry.Prefab;
            var shy = IsShy(prefab);
            var before = entry.Chance;
            if (shy)
            {
                entry.Chance = before * TaskmasterRules.ShyChanceMultiplier;
                list[i] = entry;
            }

            parts.Add(FormattableString.Invariant($"{(prefab == null ? "?" : prefab.name)} {before:0.##}{(shy ? $" -> {entry.Chance:0.##} (shy)" : "")}"));
        }

        ModLog.Info("Taskmaster: collectable chances: " + string.Join(", ", parts) + ".");
    }

    /// <summary>Sniffer position (self-test).</summary>
    public static Vector3? SnifferAt => _sniffer == null ? null : _sniffer.transform.position;

    public static Transform? Sniffer => _sniffer == null ? null : _sniffer.transform;

    // ================================================================================================================
    // Hunt: everyone's enemy (+ levels: your hits on the target count for more)
    // ================================================================================================================

    private static LineRenderer? _markRing;
    private static LineRenderer? _markBeam;
    private static GameObject? _markCircle;

    /// <summary>Marks the hunt target as everyone's enemy: a red ring floating around it and a red beacon above it.</summary>
    private static void TraitorMarker(Vector3 center, float now)
    {
        if (_markCircle == null && _markRing == null)
        {
            var copy = GameVfx.Copy(GameVfx.MagicCircle, TaskFx.Blood, true);
            if (copy != null)
            {
                _markCircle = GameVfx.Show(copy, center + Vector3.up * 0.05f, _huntSize * 0.8f, 0f, true);
                Helpers.Add(_markCircle);
            }
            else _markRing = TaskFx.Persistent("TaskmasterTraitorRing", 48, 0.25f, TaskFx.Blood, true);
            if (_markRing != null) Helpers.Add(_markRing.gameObject);
            if (_markBeam != null) Helpers.Add(_markBeam.gameObject);

            ModLog.Info("Taskmaster: the hunt target is marked as everyone's enemy.");
        }

        // sized to the target (the big hunt target is ~3x a normal one): a pulsing red ring around it
        var size = _huntSize;
        if (_markRing != null) TaskFx.Circle(_markRing, center + Vector3.up * 0.3f, size * (1.15f + 0.1f * MathF.Sin(now * 6f)));
        if (_markCircle != null) _markCircle.transform.position = new Vector3(center.x, center.y + 0.05f, center.z);
    }

    public static bool TraitorMarked => _markRing != null || _markCircle != null;

    private static float _huntSize = 2f;

    /// <summary>The hunt target's ground radius from its renderers (once per target), at least 1.5.</summary>
    private static void MeasureHunt(HuntTarget target)
    {
        if (TraitorMarked) return;
        var radius = 1.5f;
        foreach (var r in target.GetComponentsInChildren<Renderer>())
        {
            if (r == null || !r.enabled) continue;
            var e = r.bounds.extents;
            radius = Math.Max(radius, Math.Max(e.x, e.z));
        }

        _huntSize = Math.Min(radius, 8f);
        ModLog.Info(FormattableString.Invariant($"Taskmaster: hunt target radius {_huntSize:0.#}."));
    }

    /// <summary>The hunt target's health during a Hunt objective (TaskmasterHook scales the owner's hits on it).</summary>
    public static EnemyHealthContainer? HuntHealth { get; private set; }

    private static IntPtr _frenzyFor;
    private static EnemyHealthContainer? _huntWatch;
    private static IntPtr _huntWatchPtr;
    private static float _huntLastShare = 1f;

    /// <summary>
    /// The objective ended: r20 found the kill often ends it in the same frame, before a Tick sees the dead target.
    /// A target at 0 health (or gone after we last saw it nearly dead) counts as killed.
    /// </summary>
    public static void HuntEnded(float now)
    {
        var watch = _huntWatch;
        var ptr = _huntWatchPtr;
        var share = _huntLastShare;
        _huntWatch = null;
        _huntWatchPtr = IntPtr.Zero;
        _huntLastShare = 1f;
        if (ptr == IntPtr.Zero || ptr == _frenzyFor || !Taskmaster.On(TaskUpgrade.Hunt)) return;
        bool dead;
        try
        {
            dead = watch == null || watch.WasCollected ? share <= 0.25f : watch.CurrentHealth <= 0f;
        }
        catch
        {
            dead = share <= 0.25f;
        }

        if (!dead) return;
        _frenzyFor = ptr;
        HuntKills++;
        ModLog.Info("Taskmaster: the hunt target died as the objective ended; golden frenzy.");
        Frenzy.Start(now);
    }

    /// <summary>Self-test: the hunt target died with the upgrade on, so the frenzy started.</summary>
    public static int HuntKills;

    private static void Hunt(HuntTargetObjective? hunt, float now, float dt)
    {
        var target = hunt == null ? null : hunt.currentHuntTarget;
        var health = target == null ? null : target.HealthContainer;
        HuntHealth = health;
        if (target == null || health == null || !Taskmaster.On(TaskUpgrade.Hunt)) return;
        _huntWatch = health;
        _huntWatchPtr = target.Pointer;
        if (health.MaxHealth > 0f) _huntLastShare = health.CurrentHealth / health.MaxHealth;

        // golden frenzy: the kill (the dead target lingers through its despawn, so a poll sees it on every PC)
        if (health.CurrentHealth <= 0f)
        {
            if (target.Pointer == _frenzyFor) return;
            _frenzyFor = target.Pointer;
            HuntKills++;
            Frenzy.Start(now);
            if (_markCircle != null) Object.Destroy(_markCircle);
            _markCircle = null;
            return;
        }

        if (hunt!.isDespawning) return;
        var center = target.transform.position;
        MeasureHunt(target);
        TraitorMarker(center, now);
    }

    // ================================================================================================================
    // Petrified: stone wave (+ levels: more time)
    // ================================================================================================================

    private static PetrifiedEnemiesObjectiveManager? _petrified;
    private static readonly Dictionary<IntPtr, Vector3> StatueSpots = new();
    private static readonly HashSet<IntPtr> SeenStatues = new();
    private static readonly Dictionary<IntPtr, StoneHold> Stone = new();
    private static readonly Il2CppSystem.Object StoneSource = new();
    public static readonly Color StoneGrey = new(0.78f, 0.76f, 0.7f, 1f);

    /// <summary>Self-test: stone waves sent, enemies turned to stone, how many are stone right now.</summary>
    public static int Waves, Stoned;
    public static int StoneNow => Stone.Count;

    /// <summary>Self-test: is this enemy (by its health) still held in stone?</summary>
    public static bool IsStone(HealthContainer health)
    {
        foreach (var held in Stone.Values)
            if (held.Health != null && !held.Health.WasCollected && held.Health.Pointer == health.Pointer) return true;
        return false;
    }

    private sealed class StoneHold
    {
        public FreezeStateHandler? Freeze;
        public Transform? Body;
        public EnemyHealthContainer? Health;
        public float Until;
        public LineRenderer? Ring;
        public readonly List<(Renderer Renderer, MaterialPropertyBlock Original)> Tinted = new();
        public readonly List<(Renderer Renderer, Il2CppReferenceArray<Material> Original)> Swapped = new();
    }

    private static Material? _stoneMaterial;

    /// <summary>The game's own statue material (from the petrified crab prefab), to dress frozen enemies in.</summary>
    private static Material? StoneMaterial()
    {
        if (_stoneMaterial != null) return _stoneMaterial;
        var prefab = _petrified == null ? null : _petrified.petrifiedFleshCrabPrefab;
        if (prefab == null) return null;
        foreach (var r in prefab.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r.TryCast<ParticleSystemRenderer>() != null || r.sharedMaterial == null) continue;
            _stoneMaterial = r.sharedMaterial;
            ModLog.Info($"Taskmaster: stone material {_stoneMaterial.name} (shader {_stoneMaterial.shader?.name}) from {r.name}.");
            break;
        }

        return _stoneMaterial;
    }

    /// <summary>Puts the statue material on the enemy's meshes (the originals are kept to put back).</summary>
    private static void StoneSkin(Enemy enemy, StoneHold held)
    {
        var stone = StoneMaterial();
        if (stone == null) return;
        // body meshes only: the bodies are skinned, effects (explosions, warnings, glows) are plain meshes or particles
        var renderers = enemy.GetComponentsInChildren<Renderer>();
        var skinned = false;
        foreach (var r in renderers)
            if (r != null && r.TryCast<SkinnedMeshRenderer>() != null) skinned = true;
        foreach (var r in renderers)
        {
            if (r == null) continue;
            var isSkinned = r.TryCast<SkinnedMeshRenderer>() != null;
            if (!isSkinned && (skinned || r.TryCast<MeshRenderer>() == null)) continue;
            if (LooksLikeEffect(r)) continue;
            var original = r.sharedMaterials;
            if (original == null || original.Length == 0) continue;
            var swap = new Il2CppReferenceArray<Material>(original.Length);
            for (var i = 0; i < original.Length; i++) swap[i] = stone;
            r.sharedMaterials = swap;
            held.Swapped.Add((r, original));
            if (!isSkinned)
            {
                // r22: the ticks' own property block (the game's flash/glow values) turned the statue material chalk
                // white; the stone gets a clean block while it is on, the original goes back on release
                var block = new MaterialPropertyBlock();
                r.GetPropertyBlock(block);
                held.Tinted.Add((r, block));
                // r23: a clean block alone left them mauve; set the stone's colour slots to the statues' grey
                var grey = new MaterialPropertyBlock();
                var shader = stone.shader;
                for (var p = 0; shader != null && p < shader.GetPropertyCount(); p++)
                {
                    if (shader.GetPropertyType(p) != UnityEngine.Rendering.ShaderPropertyType.Color) continue;
                    var prop = shader.GetPropertyName(p);
                    if (prop.Contains("Emission")) grey.SetColor(prop, Color.black);
                    else if (prop.Contains("Color") || prop.Contains("Tint") || prop.Contains("Albedo") || prop.Contains("Base")) grey.SetColor(prop, StoneTintColour);
                }

                r.SetPropertyBlock(grey);
            }
        }
    }

    /// <summary>A renderer that is an effect, not the body: by its object's name or its shader.</summary>
    internal static bool LooksLikeEffect(Renderer r)
    {
        // r20: "ExplodingTick_Visual" is the tick's body (a baked-animation mesh), so names alone mustn't decide on "explo"
        var name = r.gameObject.name.ToLowerInvariant();
        if (EffectNames.Any(name.Contains)) return true;
        var m = r.sharedMaterial;
        var shader = m == null || m.shader == null ? "" : m.shader.name.ToLowerInvariant();
        return EffectShaders.Any(shader.Contains);
    }

    private static readonly string[] EffectNames = { "vfx", "fx_", "_fx", "ps_", "particle", "indicator", "warning", "danger", "glow", "flash", "aura", "shockwave", "trail", "stroke", "background", "_hit", "effect" };
    private static readonly string[] EffectShaders = { "particle", "additive", "unlit", "magicglow", "revivecone", "glow" };

    private static int _tintMisses;

    /// <summary>Greys the enemy's renderers through property blocks (the originals are kept to put back).</summary>
    private static void StoneTint(Enemy enemy, StoneHold held)
    {
        foreach (var r in enemy.GetComponentsInChildren<Renderer>())
        {
            if (r == null || r.TryCast<ParticleSystemRenderer>() != null || r.TryCast<LineRenderer>() != null) continue;
            var original = new MaterialPropertyBlock();
            r.GetPropertyBlock(original);
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            var any = false;
            var m = r.sharedMaterial;
            var shader = m == null ? null : m.shader;
            for (var p = 0; shader != null && p < shader.GetPropertyCount(); p++)
            {
                if (shader.GetPropertyType(p) != UnityEngine.Rendering.ShaderPropertyType.Color) continue;
                var name = shader.GetPropertyName(p);
                if (name.Contains("Emission")) block.SetColor(name, Color.black);
                else if (name.Contains("Color") || name.Contains("Tint") || name.Contains("Albedo") || name.Contains("Base"))
                {
                    block.SetColor(name, StoneTintColour);
                    any = true;
                }
            }

            if (!any && _tintMisses++ < 4)
            {
                var props = new List<string>();
                for (var p = 0; shader != null && p < shader.GetPropertyCount(); p++) props.Add($"{shader.GetPropertyName(p)}:{shader.GetPropertyType(p)}");
                ModLog.Info($"Taskmaster: no colour to grey on {r.name} ({r.GetIl2CppType().Name}, shader {(shader == null ? "?" : shader.name)}): {string.Join(", ", props)}");
            }

            if (!any) continue;
            r.SetPropertyBlock(block);
            held.Tinted.Add((r, original));
        }
    }

    private static readonly Color StoneTintColour = new(0.62f, 0.6f, 0.56f, 1f);

    private static void Petrified(PetrifiedEnemiesObjectiveManager? statues, float now)
    {
        _petrified = statues != null && !statues.isDespawning ? statues : null;
        if (_petrified == null) return;
        LongerTimer(_petrified.timeLimitTimer, "Petrified Enemies");
        if (!Taskmaster.On(TaskUpgrade.Petrified)) return;
        var list = _petrified.petrifiedEnemies;
        SeenStatues.Clear();
        for (var i = 0; list != null && i < list.Count; i++)
        {
            var statue = list[i];
            if (statue == null) continue;
            var health = statue.healthContainer;
            if (health != null && health.CurrentHealth <= 0f) continue;
            StatueSpots[statue.Pointer] = statue.transform.position;
            SeenStatues.Add(statue.Pointer);
        }

        List<IntPtr>? gone = null;
        foreach (var spot in StatueSpots)
            if (!SeenStatues.Contains(spot.Key)) (gone ??= new List<IntPtr>()).Add(spot.Key);
        if (gone == null) return;
        foreach (var key in gone)
        {
            StoneWave(StatueSpots[key], now);
            StatueSpots.Remove(key);
        }
    }

    /// <summary>A statue broke: a ring runs out from it and every normal enemy it reaches turns to stone for a while.</summary>
    public static void StoneWave(Vector3 center, float now)
    {
        Waves++;
        var radius = TaskmasterRules.StoneWaveRadius;
        if (GameVfx.Play(GameVfx.Shockwave, center, radius, 2.5f, StoneGrey, GameVfx.ShockwaveDrops) == null)
        {
            TaskFx.Ring(center, 0.5f, radius, TaskmasterRules.StoneWaveSeconds, StoneGrey, 0.5f);
            TaskFx.Ring(center, 0.3f, radius * 0.7f, TaskmasterRules.StoneWaveSeconds * 0.8f, new Color(0.55f, 0.53f, 0.48f, 1f), 0.3f);
        }
        var hit = 0;
        foreach (var (enemy, health, distance) in EnemiesNear(center, radius))
        {
            if (!TaskmasterRules.InStoneWave(distance) || health.IsBoss) continue;
            var key = enemy.Pointer;
            if (Stone.TryGetValue(key, out var held))
            {
                held.Until = now + TaskmasterRules.StoneSeconds;
                continue;
            }

            var freeze = enemy.GetComponentInChildren<FreezeStateHandler>();
            if (freeze == null) continue;
            freeze.AddFreezeStack(StoneSource);
            // the statue skin shows it; a puff of the statues' own stone dust marks the moment
            var dust = GameVfx.Play(GameVfx.StoneDust, enemy.transform.position + Vector3.up * 0.3f, 0.7f, 2.5f);
            var ring = dust == null ? TaskFx.Persistent("TaskmasterStone", 25, 0.18f, StoneGrey, true) : null;
            var hold = new StoneHold { Freeze = freeze, Body = enemy.transform, Health = health, Until = now + TaskmasterRules.StoneSeconds, Ring = ring };
            try
            {
                StoneSkin(enemy, hold);
                if (hold.Swapped.Count == 0) StoneTint(enemy, hold);
            }
            catch (Exception ex)
            {
                ModLog.ErrorThrottled("taskmaster-stone-tint", ex, now);
            }

            if (Stoned < 3) ModLog.Info($"Taskmaster: stone skin on {hold.Swapped.Count}, stone tint on {hold.Tinted.Count} of {enemy.GetComponentsInChildren<Renderer>().Count} renderer(s) of a {enemy.EnemyType}.");
            Stone[key] = hold;
            hit++;
            Stoned++;
        }

        if (Waves <= 5) ModLog.Info($"Taskmaster: a statue broke, the stone wave froze {hit} enemy(ies).");
    }

    /// <summary>Every frame: keep the stone rings on the frozen enemies, and let them go when their time is up.</summary>
    /// <summary>Thawed enemies whose animators had to be restarted by hand (self-test and log).</summary>
    public static int AnimatorsRestarted;

    /// <summary>Gets a thawed enemy's animation going again (the game's speed handlers, then any animator left at a standstill).</summary>
    internal static void Thaw(Transform body)
    {
        foreach (var handler in body.GetComponentsInChildren<AnimationSpeedHandler>(true))
            if (handler != null) handler.UpdateAnimationSpeed();
        foreach (var vertex in body.GetComponentsInChildren<VertexAnimationSpeedHandler>(true))
            if (vertex != null) vertex.UpdateAnimationSpeed();
        foreach (var animator in body.GetComponentsInChildren<Animator>(true))
        {
            if (animator == null || !animator.gameObject.activeInHierarchy) continue;
            if (animator.enabled && animator.speed > 0.001f) continue;
            animator.enabled = true;
            if (animator.speed <= 0.001f) animator.speed = 1f;
            if (++AnimatorsRestarted <= 5) ModLog.Info($"Taskmaster: restarted a thawed {body.name}'s animator {animator.name}.");
        }
    }

    /// <summary>Right after a hit kills a stoned enemy (from the damage hook): its skin comes off before its death effect plays.</summary>
    public static void ReleaseDeadStone() => UpdateStone(0f, deadOnly: true);

    private static void UpdateStone(float now, bool releaseAll = false, bool deadOnly = false)
    {
        if (Stone.Count == 0) return;
        List<IntPtr>? done = null;
        foreach (var (key, held) in Stone)
        {
            // Stefan 12-02: a stoned exploding enemy blew up in stone; the skin comes off the moment it dies, before its death effect
            var alive = held.Body != null && !held.Body.WasCollected && held.Body.gameObject.activeInHierarchy &&
                        (held.Health == null || held.Health.WasCollected || held.Health.CurrentHealth > 0f);
            if (releaseAll || !alive || (!deadOnly && now >= held.Until))
            {
                (done ??= new List<IntPtr>()).Add(key);
                continue;
            }

            if (!deadOnly && held.Ring != null) TaskFx.Circle(held.Ring, held.Body!.position + Vector3.up * 0.15f, 1.1f);
        }

        if (done == null) return;
        foreach (var key in done)
        {
            var held = Stone[key];

            foreach (var (r, original) in held.Swapped)
            {
                try
                {
                    if (r != null && !r.WasCollected) r.sharedMaterials = original;
                }
                catch
                {
                    // renderer gone
                }
            }

            foreach (var (r, original) in held.Tinted)
            {
                try
                {
                    if (r != null && !r.WasCollected) r.SetPropertyBlock(original);
                }
                catch
                {
                    // renderer gone
                }
            }

            // r32: the freeze comes off AFTER the original property blocks are back: the blocks were saved while frozen, so
            // putting them back last froze the vertex animation's frame rate at 0 again (thawed enemies glided)
            try
            {
                if (held.Freeze != null && !held.Freeze.WasCollected) held.Freeze.RemoveFreezeStack(StoneSource);
            }
            catch
            {
                // enemy already gone
            }

            try
            {
                // 12-03: thawed enemies slid around without animating; once nothing else freezes them, ask the game's own
                // animation speed handlers to recompute and make sure their animators run
                if (held.Body != null && !held.Body.WasCollected && held.Freeze != null && !held.Freeze.WasCollected && !held.Freeze.IsFrozen)
                    Thaw(held.Body);
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("tm-thaw", $"Taskmaster: restarting a thawed enemy's animation failed ({ex.GetType().Name}: {ex.Message}).");
            }
            if (held.Ring != null) Object.Destroy(held.Ring.gameObject);
            Stone.Remove(key);
        }
    }

    // ================================================================================================================
    // Clean: paint with spells (+ levels: less sludge to clean)
    // ================================================================================================================

    private static CleanObjectiveManager? _clean;

    private static void Clean(CleanObjectiveManager? clean)
    {
        _clean = clean != null && !clean.isDespawning ? clean : null;
        if (_clean == null) return;
        var id = _clean.GetInstanceID();
        if (Taskmaster.Factor > 1f && Done.Add(id))
        {
            var before = _clean.cleanCompletionTreshold;
            _clean.cleanCompletionTreshold = before / Taskmaster.Factor;
            ModLog.Info(FormattableString.Invariant($"Taskmaster: sludge zone done at {_clean.cleanCompletionTreshold:0.###} clean instead of {before:0.###}."));
        }
    }

    /// <summary>The owner hit something at <paramref name="at"/> (TaskmasterHook): inside the sludge zone, a clean splash there.</summary>
    public static bool OwnerHitAt(Vector3 at, bool force = false)
    {
        var clean = _clean;
        if (clean == null || !Taskmaster.On(TaskUpgrade.Clean)) return false;
        var zone = clean.cleanZone;
        if (zone == null) return false;
        var now = Time.time;
        if (!force && now - _lastSplash < TaskmasterRules.SplashInterval) return false;
        var bounds = zone.GetBounds();
        if (!bounds.Contains(new Vector2(at.x, at.z))) return false;
        _lastSplash = now;
        if (!Splash(zone, at)) return false;
        Paints++;
        if (Paints <= 3) ModLog.Info(FormattableString.Invariant($"Taskmaster: spell splash cleaned sludge at ({at.x:0.#}, {at.z:0.#})."));
        return true;
    }

    /// <summary>
    /// Cleans a disc of the zone's mask: a flat disc in a layer only the zone's mask camera draws (so it stays clean
    /// for the rest of the objective and nobody sees the disc itself), in the colour the zone counts as clean.
    /// </summary>
    private static bool Splash(CleanObjectiveZone zone, Vector3 at)
    {
        var maskCamera = zone.maskCamera;
        if (maskCamera == null) return false;
        if (SplashLayer == -2)
        {
            SplashLayer = -1;
            var main = Camera.main == null ? ~0 : Camera.main.cullingMask;
            for (var layer = 0; layer < 32; layer++)
            {
                var bit = 1 << layer;
                if ((maskCamera.cullingMask & bit) == 0 || (main & bit) != 0) continue;
                SplashLayer = layer;
                break;
            }

            ModLog.Info(SplashLayer < 0
                ? $"Taskmaster: the sludge mask camera shares all its layers with the main camera (mask {maskCamera.cullingMask:X}); spell splashes are off."
                : $"Taskmaster: spell splashes draw in layer {SplashLayer} ({LayerMask.LayerToName(SplashLayer)}), mask camera {maskCamera.cullingMask:X}.");
        }

        // the game's own surface cleaner (what push-core explosions clean sludge with): soft, splashy edges
        var cleaner = GameVfx.Play(GameVfx.Cleaner, new Vector3(at.x, zone.transform.position.y + 0.05f, at.z), TaskmasterRules.SplashRadius, 3f);
        if (cleaner != null)
        {
            if (CleanerSplashes++ < 3) ModLog.Info($"Taskmaster: spell splash with the game's surface cleaner (layer {LayerMask.LayerToName(cleaner.layer)}).");
            return true;
        }

        if (SplashLayer < 0) return false;
        var disc = TaskFx.Disc("TaskmasterSplash", TaskmasterRules.SplashRadius, CleanColour());
        if (disc == null) return false;
        disc.layer = SplashLayer;
        disc.transform.position = new Vector3(at.x, zone.transform.position.y + 0.05f, at.z);
        Splashes.Add(disc);
        Helpers.Add(disc);
        return true;
    }

    private static int CleanerSplashes;

    private static Color? _cleanColour;

    /// <summary>The first of white / black / the zone's success colour that the game doesn't count as sludge.</summary>
    private static Color CleanColour()
    {
        if (_cleanColour != null) return _cleanColour.Value;
        var picked = Color.white;
        foreach (var c in new[] { Color.white, Color.black, new Color(1f, 0f, 0f, 1f) })
        {
            if (CleanObjectiveZone.IsPixelColorSludge((Color32)c)) continue;
            picked = c;
            break;
        }

        ModLog.Info($"Taskmaster: the sludge mask counts {picked} as clean.");
        _cleanColour = picked;
        return picked;
    }

    public static float CleaningProgress => _clean == null || _clean.cleanZone == null ? -1f : _clean.cleanZone.CleaningProgress;

    // ================================================================================================================
    // Order: lightning fence (+ levels: more time)
    // ================================================================================================================

    private static void Order(OrderObjective? order, float now)
    {
        if (order == null || order.isDespawning) return;
        LongerTimer(order.endTimer, "Order");
        if (!Taskmaster.On(TaskUpgrade.Order)) return;
        var pillars = order.interactableObjects;
        if (pillars == null) return;
        for (var i = 0; i < pillars.Count; i++)
        {
            var pillar = pillars[i];
            if (pillar == null) continue;
            var state = (int)pillar.state;
            var before = OrderStates.TryGetValue(i, out var b) ? b : (int)OrderObjectiveInteractableState.Idle;
            OrderStates[i] = state;
            if (state == before) continue;
            if (state == (int)OrderObjectiveInteractableState.Correct) PillarCorrect(order, i);
            else if (state == (int)OrderObjectiveInteractableState.Incorrect && Time.unscaledTime - OrderSpare.LastForgivenAt > 3f) PillarWrong();
        }

        OrderSpare.Watch(order, now);
        if (Fence.LinkCount == 0 || !Cool.TryUse(4, now, TaskmasterRules.ZapInterval)) return;
        foreach (var (from, to) in Fence.Links())
        {
            if (from >= pillars.Count || to >= pillars.Count || pillars[from] == null || pillars[to] == null) continue;
            var a = pillars[from].transform.position;
            var b2 = pillars[to].transform.position;
            var mid = (a + b2) * 0.5f;
            var reach = Vector3.Distance(a, b2) * 0.5f + TaskmasterRules.FenceReach;
            foreach (var (enemy, health, _) in EnemiesNear(mid, reach))
            {
                var p = enemy.transform.position;
                if (TaskmasterRules.SegmentDistance(p.x, p.z, a.x, a.z, b2.x, b2.z) > TaskmasterRules.FenceReach) continue;
                Hurt(health, TaskmasterRules.ShareDamage(health.MaxHealth, TaskmasterRules.ZapHealthShare, Tough(enemy, health)));
                if (GameVfx.Play(GameVfx.LightningHit, p + Vector3.up * 0.5f, 1.2f, 1.5f) == null) TaskFx.Ring(p, 0.2f, 1.2f, 0.25f, TaskFx.Spark, 0.12f);
                Zaps++;
            }
        }
    }

    /// <summary>A pillar went to Correct: link it to the previous correct one (self-test calls this directly too).</summary>
    public static void PillarCorrect(OrderObjective order, int index)
    {
        if (!Fence.Correct(index)) return;
        var pillars = order.interactableObjects;
        var links = 0;
        TaskFx.ClearBeams();
        foreach (var (from, to) in Fence.Links())
        {
            if (from >= pillars.Count || to >= pillars.Count || pillars[from] == null || pillars[to] == null) continue;
            TaskFx.Beam(pillars[from].transform.position, pillars[to].transform.position);
            links++;
        }

        ModLog.Info($"Taskmaster: lightning fence now has {links} beam(s).");
    }

    public static void PillarWrong()
    {
        if (Fence.LinkCount > 0) ModLog.Info("Taskmaster: wrong pillar, the lightning fence comes down.");
        Fence.Wrong();
        TaskFx.ClearBeams();
    }

    public static int FenceLinks => Fence.LinkCount;

    public static IReadOnlyList<int> FencePillars => Fence.Pillars;

    /// <summary>Spare mistake: the fence and the lit pillars come back as they were before the wrong press.</summary>
    public static void RestoreFence(OrderObjective order, List<int> fence, List<int> lit)
    {
        foreach (var i in lit) OrderStates[i] = (int)OrderObjectiveInteractableState.Correct;
        Fence.Clear();
        TaskFx.ClearBeams();
        foreach (var i in fence) Fence.Correct(i);
        var pillars = order.interactableObjects;
        foreach (var (from, to) in Fence.Links())
        {
            if (pillars == null || from >= pillars.Count || to >= pillars.Count || pillars[from] == null || pillars[to] == null) continue;
            TaskFx.Beam(pillars[from].transform.position, pillars[to].transform.position);
        }
    }

    // ================================================================================================================
    // shared helpers
    // ================================================================================================================

    /// <summary>Levels on timed objectives without a progress bar to speed up: the time limit grows by the same percent, once.</summary>
    private static void LongerTimer(CountDownTimer? timer, string what)
    {
        if (timer == null || Taskmaster.Factor <= 1f || !(timer.timeLimitInSeconds > 0f)) return;
        if (!Done.Add(timer.Pointer.GetHashCode() ^ 0x5A5A)) return;
        var before = timer.timeLimitInSeconds;
        timer.timeLimitInSeconds = before * Taskmaster.Factor;
        LastTimer2 = (before, timer.timeLimitInSeconds);
        ModLog.Info(FormattableString.Invariant($"Taskmaster: {what} time limit {before:0} s -> {timer.timeLimitInSeconds:0} s."));
    }

    internal static bool Tough(Enemy enemy, EnemyHealthContainer health) =>
        health.IsBoss || enemy.EnemyType.ToString().StartsWith("Elite", StringComparison.Ordinal) || enemy.EnemyType == EnemyType.Crablodon || enemy.EnemyType == EnemyType.Hydra;

    /// <summary>Living, not-corrupted enemies within <paramref name="reach"/> on the ground plane, with their Health.</summary>
    public static List<(Enemy Enemy, EnemyHealthContainer Health, float Distance)> EnemiesNear(Vector3 center, float reach)
    {
        var found = new List<(Enemy, EnemyHealthContainer, float)>();
        var all = Enemy.AllEnemies;
        if (all == null) return found;
        for (var i = 0; i < all.Count; i++)
        {
            var enemy = all[i];
            if (enemy == null) continue;
            var p = enemy.transform.position;
            var d = TaskmasterRules.Distance(center.x, center.z, p.x, p.z);
            if (d > reach) continue;
            var hitbox = enemy.hitbox;
            var health = hitbox == null || hitbox.HealthContainer == null ? null : hitbox.HealthContainer.TryCast<EnemyHealthContainer>();
            if (health == null || !(health.CurrentHealth > 0f)) continue;
            found.Add((enemy, health, d));
        }

        return found;
    }

    /// <summary>True while our own damage is being dealt (TaskmasterHook leaves it alone).</summary>
    public static bool OwnHit { get; private set; }

    /// <summary>Damage from the owner (the host's wizard) to an enemy, on the host, after resistances; no crit, no player multipliers.</summary>
    public static void Hurt(HealthContainer health, float amount, bool own = true)
    {
        if (!(amount > 0f)) return;
        var identity = Taskmaster.Identity;
        var stats = identity == null ? null : identity.stats;
        if (stats == null) return;
        var spells = stats.GetEquippedSpells();
        var spell = spells != null && spells.Count > 0 ? spells[0] : default;
        var info = new PlayerSpellDamageInfo(Taskmaster.LocalClientId, spell, new IPlayerStats(stats.Pointer));
        info.Damage = amount;
        info.Element = ElementType.None;
        info.CriticalChance = 0f;
        OwnHit = own;
        try
        {
            health.TakeDamage(amount, info, false);
        }
        finally
        {
            OwnHit = false;
        }
    }

    /// <summary>The last knocks (enemy, where it was, which way), for the self-test.</summary>
    public static readonly List<(Enemy Enemy, Vector3 From, Vector3 Direction)> LastKnocks = new();

    /// <summary>Pushes an enemy with the game's own knockback (host). False if it has none.</summary>
    public static bool Knock(Enemy enemy, Vector3 direction, float speed, float seconds)
    {
        if (!(seconds > 0f) || enemy == null || !enemy.gameObject.activeInHierarchy) return false;
        // a knock still running when the enemy dies keeps poking its pooled navigator ("Stop" on an inactive agent)
        var health = enemy.GetComponentInChildren<EnemyHealthContainer>();
        if (health != null && health.CurrentHealth <= 0f) return false;
        var knock = enemy.GetComponentInChildren<KnockbackController>();
        if (knock == null)
        {
            ModLog.InfoOnce("tm-noknock-" + enemy.EnemyType, $"Taskmaster: {enemy.EnemyType} can't be knocked back.");
            return false;
        }

        knock.DoKnockback(direction, speed, seconds);
        ModLog.InfoOnce("tm-knock-" + enemy.EnemyType, FormattableString.Invariant($"Taskmaster: {enemy.EnemyType} knockback multiplier {knock.forceMultiplier:0.###}."));
        if (LastKnocks.Count > 32) LastKnocks.RemoveAt(0);
        LastKnocks.Add((enemy, enemy.transform.position, direction));
        return true;
    }
}
