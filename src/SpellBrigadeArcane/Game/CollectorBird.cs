namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using System.Linq;
using SpellBrigadeArcane.Core;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The Collector's bird (seventh tier, from its first level): a small glowing bird, made from the game's own XP orb look, that flies
/// to orbs out of the wizard's reach and brings them back (logic in <see cref="BirdBrain"/>). It lives on this PC only:
/// it steers orbs the same way the game's magnet does on the owner's side, then hands them to the wizard's own
/// ExperienceOrbAttractor, so the game collects them as usual. Other players see the orbs fly, not the bird.
/// </summary>
internal static class CollectorBird
{
    private const float CarryOffset = 0f; // carried orbs ride (hidden) inside the bird
    private const float WingFlapSpeed = 11f;
    private const float WingFlapAngle = 60f;
    private const float BodyScale = 1.6f;
    private const float MaxBank = 55f; // degrees of roll in the hardest turn
    private const float Gravity = 9.81f;
    private const float GlideAngle = 6f; // wings held just above level in a glide
    private const float MaxPitch = 30f;
    private const float PoseSmoothing = 10f;
    private const float BundleDrop = -0.35f; // how far below the bird's centre it hangs
    private const float GroundSearch = 8f;
    private const float CarrySwell = 0.35f; // +35% size when full
    private static readonly Color FullTint = new(1f, 0.8f, 0.3f); // warm orb gold
    private static readonly Color FullGlow = new(0.6f, 0.45f, 0.1f);
    private const float MeshFlapScale = 1.15f; // the bent model's wingbeat, relative to the orb bird's
    private const float MeshFlapLift = 5f; // wings rest slightly raised

    private static readonly List<OrbSpot> Spots = new();
    private static readonly Dictionary<int, ExperienceOrb> OrbsByKey = new();

    private static BirdBrain? _brain;
    private static GameObject? _bird;
    private static Transform? _leftWing;
    private static Transform? _rightWing;
    private static Transform? _pose; // banks and pitches inside the bird, which only turns to its heading
    private static Transform? _body; // the model: Meshy mesh or orb-look parts
    private static readonly List<ExperienceOrb> HiddenOrbs = new(); // carried orbs ride inside the bird, out of sight
    private static Transform? _bundle; // the game's own orb look in the bird's claws: blue, then purple, then pink
    private static int _bundleRank = -1;
    private static int _bundleLookRank = -1;
    private static GameObject? _lookHolder; // hidden copies of each orb size's look, taken from orbs on the map
    private static readonly Dictionary<int, Transform> OrbLooks = new();
    private static readonly Dictionary<int, Vector3> OrbLookSizes = new();
    private static float _fullness; // 0 empty .. 1 full, smoothed: drives the bird's swell and gold tint
    private static int _stage;
    private static int _modelStage;
    private static bool _meshModel;
    private static float _bank;
    private static float _pitch;
    private static float _flapPhase;
    private static float _effort;
    private static float _flapWeight = 1f;
    private static ExperienceOrbAttractor? _attractor;
    private static ICanAttractExperience? _attractorTarget;
    private static int _fetched;
    private static int _delivered;

    // Mastery (Magpie): potions it fetches too, and its dives onto elites and bosses
    private static readonly Dictionary<int, HealthPickup> PotionsByKey = new();
    private static readonly List<HealthPickup> CarriedPotions = new();
    private static readonly List<HealthPickup> PotionCache = new();
    private static float _potionScanAt = -10f;
    private static (Enemy Enemy, EnemyHealthContainer Health)? _dive;
    private static float _nextDive;

    /// <summary>Self-test: potions fetched and delivered, dives flown, and the bird's state.</summary>
    public static int PotionsFetched, PotionsDelivered, Dives;
    public static BirdState? State => _brain?.State;
    public static Vector3? BirdAt => _bird == null ? null : _bird.transform.position;
    public static Transform? BirdTransform => _bird == null ? null : _bird.transform;
    public static int CarriedCount => _brain == null ? 0 : _brain.Carried.Count;

    /// <summary>Self-test: the next dive may start now.</summary>
    public static void DiveNow() => _nextDive = 0f;

    public static void Update(float now)
    {
        var heap = HeapTrace.Now();
        BirdMark.Update();
        HeapTrace.Add(14, heap);
        var identity = MissionBonuses.Identity;
        if (!MissionBonuses.CollectorActive || identity == null)
        {
            Stop();
            return;
        }

        var body = identity.currentGameplayPlayer;
        if (body == null)
        {
            Hide(); // down or between bodies
            return;
        }

        var owner = body.transform.position;
        if (_attractor == null || _attractorTarget == null)
        {
            ModLog.StepOnce("collector-attractor", "CollectorBird: finding the wizard's ExperienceOrbAttractor");
            _attractor = body.GetComponentInChildren<ExperienceOrbAttractor>(true);
            if (_attractor == null)
            {
                ModLog.WarnOnce("collector-no-attractor", "CollectorBird: the wizard has no ExperienceOrbAttractor yet; waiting.");
                return;
            }

            _attractorTarget = new ICanAttractExperience(_attractor.Pointer);
        }

        heap = HeapTrace.Now();
        CollectOrbs();
        HeapTrace.Add(15, heap);
        if (_bird == null && !TryMakeBird()) return; // needs an orb on the map to copy its look
        _brain ??= new BirdBrain(ToNumerics(owner + Vector3.up * BirdBrain.Height), MissionBonuses.CollectorCapacity) { Ground = GroundAt };
        // Keep the whole bird (body, dipping wings, the load in its claws) above the ground, at its current size.
        _brain.MinClearance = 0.35f + 0.6f * CollectorRules.StageScale(_stage == 0 ? 1 : _stage) * (1f + CarrySwell * _fullness);
        _bird!.SetActive(true);

        var brain = _brain;
        for (var i = brain.Carried.Count - 1; i >= 0; i--)
        {
            var key = brain.Carried[i];
            if (!OrbsByKey.ContainsKey(key) && !PotionsByKey.ContainsKey(key)) brain.Lost(key); // collected by a teammate or destroyed
        }

        Dive(brain, owner);
        var dt = Time.deltaTime;
        var step = brain.Tick(dt, ToNumerics(owner), Spots);
        if (step.Struck && _dive != null)
        {
            var (enemy, health) = _dive.Value;
            if (enemy != null && health != null && health.CurrentHealth > 0f)
            {
                try
                {
                    BirdMark.Add(enemy, health);
                }
                catch (Exception ex)
                {
                    ModLog.Error($"Collector: marking {enemy.EnemyType} failed: {ex}");
                }
            }
            else ModLog.Info("Collector: the dive struck, but its target was gone or dead.");
            _dive = null;
        }
        else if (brain.State != BirdState.Diving && _dive != null)
        {
            var (enemy, _) = _dive.Value;
            var gap = enemy == null || enemy.WasCollected ? -1f : Vector3.Distance(ToUnity(brain.Position), enemy.transform.position);
            if (++_diveMisses <= 10)
                ModLog.Info(FormattableString.Invariant(
                    $"Collector: a dive ended without a strike (bird {brain.State}, {gap:0.0} m from its target, dt {dt:0.000})."));
            _dive = null;
        }

        var position = ToUnity(brain.Position);
        _bird.transform.position = position;
        Pose(brain, dt, brain.Carried.Count > 0);
        DiveTrail(brain.State == BirdState.Diving);
        ShowCarried(brain.Carried.Count, now);

        if (step.Picked != null)
        {
            _fetched++;
            if (PotionsByKey.ContainsKey(step.Picked.Value))
            {
                PotionsFetched++;
                brain.ReturnNow(); // r27: with orbs around it kept fetching and the potion never reached the wizard
            }
        }

        for (var i = 0; i < brain.Carried.Count; i++)
        {
            if (PotionsByKey.TryGetValue(brain.Carried[i], out var potion) && potion != null)
            {
                potion.SetPosition(position + new Vector3(0f, -1.2f, 0f)); // the potion hangs under the bird, in view
                continue;
            }

            if (!OrbsByKey.TryGetValue(brain.Carried[i], out var orb) || orb == null) continue;
            orb.SetPosition(position + new Vector3(0f, CarryOffset, 0f));
        }

        HideCarried(brain.Carried);

        if (step.Delivered) Deliver();
        else TrackCarried();
    }

    /// <summary>The orbs the bird may fetch this frame: on the map, ready, and not already flying to someone.</summary>
    /// <summary>Seconds between walks of the game's whole orb list (hundreds to thousands of orbs late in a run).</summary>
    private const float OrbScanSeconds = 0.1f;
    private static float _orbScanAt = -1f;
    private static readonly List<OrbSpot> ScannedSpots = new();
    private static readonly HashSet<int> SeenOrbs = new();
    private static readonly List<int> GoneOrbs = new();

    /// <summary>
    /// The orbs the bird can fetch. Reading every orb costs several calls into the game each, so the whole list is
    /// walked ten times a second (orbs lie still until something attracts them); in between, the last walk's spots
    /// are used, minus what the bird has picked up since.
    /// </summary>
    private static void CollectOrbs()
    {
        Spots.Clear();
        var carried = _brain?.Carried;
        var real = Time.unscaledTime;
        if (real - _orbScanAt >= OrbScanSeconds || real < _orbScanAt)
        {
            _orbScanAt = real;
            ScanOrbs(carried);
        }

        for (var i = 0; i < ScannedSpots.Count; i++)
            if (carried == null || !carried.Contains(ScannedSpots[i].Key)) Spots.Add(ScannedSpots[i]);

        CollectPotions(carried);
    }

    private static void ScanOrbs(IReadOnlyList<int>? carried)
    {
        ScannedSpots.Clear();
        var all = ExperienceOrb.AllOrbs;
        if (all == null)
        {
            OrbsByKey.Clear();
            return;
        }

        var seen = SeenOrbs;
        seen.Clear();
        for (var i = 0; i < all.Count; i++)
        {
            var orb = all[i];
            if (orb == null) continue;
            var key = orb.GetInstanceID();
            RememberLook(orb);
            var isCarried = carried != null && carried.Contains(key);
            if (!isCarried && orb.IsReadyToBeAttracted && orb.NumberOfExperience > 0f) OrbXp[Rank(orb.size)] = orb.NumberOfExperience;
            if (!isCarried && (!orb.IsReadyToBeAttracted || !orb.IsNotBeingAttracted)) continue;
            seen.Add(key);
            OrbsByKey[key] = orb;
            if (!isCarried) ScannedSpots.Add(new OrbSpot(key, ToNumerics(orb.GetPosition())));
        }

        GoneOrbs.Clear();
        foreach (var key in OrbsByKey.Keys)
            if (!seen.Contains(key)) GoneOrbs.Add(key);
        for (var i = 0; i < GoneOrbs.Count; i++) OrbsByKey.Remove(GoneOrbs[i]);
    }

    /// <summary>Mastery: health potions on the map are fetched like orbs (the list is refreshed twice a second).</summary>
    private static void CollectPotions(IReadOnlyList<int>? carried)
    {
        if (!MissionBonuses.CollectorMasteryActive)
        {
            PotionsByKey.Clear();
            return;
        }

        var now = Time.unscaledTime;
        if (now - _potionScanAt > 0.5f)
        {
            _potionScanAt = now;
            PotionCache.Clear();
            PotionCache.AddRange(Spawned.Potions.Live()); // perf: kept from the potions' own spawn calls, no level search
        }

        PotionsByKey.Clear();
        foreach (var potion in PotionCache)
        {
            if (potion == null || potion.WasCollected || !potion.isActiveAndEnabled || potion.hasBeenPickedUp) continue;
            var key = potion.GetInstanceID();
            PotionsByKey[key] = potion;
            if (carried == null || !carried.Contains(key)) Spots.Add(new OrbSpot(key, ToNumerics(potion.GetPosition()), Potion: true));
        }
    }

    private static TrailRenderer? _trail;

    /// <summary>A short gold streak behind the bird while it dives (the plunge has to read at a glance).</summary>
    private static void DiveTrail(bool on)
    {
        if (_bird == null) return;
        if (_trail == null)
        {
            if (!on) return;
            var holder = new GameObject("ARC_BirdTrail");
            holder.transform.SetParent(_bird.transform, false);
            _trail = holder.AddComponent<TrailRenderer>();
            _trail.time = 0.25f;
            _trail.startWidth = 0.55f;
            _trail.endWidth = 0f;
            _trail.minVertexDistance = 0.1f;
            var shader = Shader.Find("Sprites/Default");
            if (shader != null) _trail.material = new Material(shader);
            _trail.startColor = new Color(1f, 0.85f, 0.35f, 0.9f);
            _trail.endColor = new Color(1f, 0.6f, 0.1f, 0f);
        }

        _trail.emitting = on;
    }

    /// <summary>Mastery: every few seconds the bird dives onto the nearest elite or boss and marks it.</summary>
    private static int _diveMisses;

    private static void Dive(BirdBrain brain, Vector3 owner)
    {
        if (_dive != null)
        {
            var (enemy, health) = _dive.Value;
            if (enemy == null || enemy.WasCollected || health == null || !(health.CurrentHealth > 0f))
            {
                brain.CancelDive();
                _dive = null;
            }
            else brain.DiveTarget = ToNumerics(enemy.transform.position);

            return;
        }

        var now = Time.time;
        if (!CollectorRules.CanDive(MissionBonuses.CollectorMasteryActive, now, _nextDive, (brain.State == BirdState.Idle || brain.State == BirdState.Fetching) && brain.Carried.Count == 0)) return;
        var target = BirdMark.Nearest(owner, CollectorRules.DiveReach);
        if (target == null)
        {
            _nextDive = now + 1f; // look again soon
            return;
        }

        if (!brain.Dive(ToNumerics(target.Value.Enemy.transform.position))) return;
        _dive = target;
        _nextDive = now + CollectorRules.DiveInterval;
        Dives++;
        CueSound.Play(CueSound.BirdDive, target.Value.Enemy.transform.position, 0.7f);
        if (Dives <= 3) ModLog.Info($"Collector: the bird dives at {target.Value.Enemy.EnemyType}.");
    }

    /// <summary>Hands what the bird brought to the wizard: the Collector's level bonus first, then the game's own attraction.</summary>
    private static void Deliver()
    {
        // The brain has already emptied its list; deliver every orb we were moving along with it.
        var percent = MissionBonuses.CollectorOrbPercent;
        var count = 0;
        foreach (var potion in CarriedPotions)
        {
            if (potion == null || potion.WasCollected || potion.hasBeenPickedUp) continue;
            var body = MissionBonuses.Identity?.currentGameplayPlayer;
            if (body == null) continue;
            potion.SetPosition(body.transform.position + Vector3.up * 0.5f); // dropped on the wizard: the game picks it up as usual
            PotionsDelivered++;
        }

        CarriedPotions.Clear();
        foreach (var orb in CarriedOrbs)
        {
            if (orb == null) continue;
            try
            {
                Reveal(orb);
                orb.NumberOfExperience = CollectorRules.OrbValue(orb.NumberOfExperience, percent);
                orb.AttractTowards(_attractorTarget!);
                count++;
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("collector-deliver", $"CollectorBird: handing an orb over failed: {ex.Message}");
            }
        }

        CarriedOrbs.Clear();
        _delivered += count;
        if (count > 0)
            ModLog.InfoOnce("collector-first-delivery", FormattableString.Invariant($"CollectorBird: first delivery, {count} orb(s) (orb value +{percent:0.#}%)."));
    }

    // Orbs picked up since the last delivery, kept here because the brain forgets them on delivery.
    private static readonly List<ExperienceOrb> CarriedOrbs = new();

    /// <summary>Called right after the brain's tick, so a delivered trip's orbs are known.</summary>
    private static void TrackCarried()
    {
        if (_brain == null) return;
        foreach (var key in _brain.Carried)
        {
            if (OrbsByKey.TryGetValue(key, out var orb) && orb != null && !CarriedOrbs.Contains(orb)) CarriedOrbs.Add(orb);
            if (PotionsByKey.TryGetValue(key, out var potion) && potion != null && !CarriedPotions.Contains(potion)) CarriedPotions.Add(potion);
        }
    }

    private static bool TryMakeBird()
    {
        ExperienceOrb? template = null;
        foreach (var orb in OrbsByKey.Values)
        {
            if (orb != null && orb.visual != null)
            {
                template = orb;
                break;
            }
        }

        if (template == null) return false; // the carry glows (and the fallback bird) copy an orb's look
        _stage = CollectorRules.Stage(MissionBonuses.CollectorLevel);
        ModLog.Step($"CollectorBird: making the stage {_stage} bird");
        var bird = new GameObject("ARC_CollectorBird");
        Object.DontDestroyOnLoad(bird);
        var pose = new GameObject("ARC_BirdPose").transform;
        pose.SetParent(bird.transform, false);
        pose.localScale = Vector3.one * CollectorRules.StageScale(_stage);
        _pose = pose;

        var model = BirdModels.Make(_stage, MissionBonuses.Identity?.currentGameplayPlayer, out _modelStage);
        if (model != null)
        {
            _meshModel = true;
            model.SetParent(pose, false);
            model.localRotation = Quaternion.Euler(0f, ModConfig.BirdYaw.Value, 0f);
            _body = model;
        }
        else
        {
            _meshModel = false;
            var body = new GameObject("ARC_BirdBody").transform;
            body.SetParent(pose, false);
            MakePart(template.visual, body, Vector3.zero, new Vector3(BodyScale, BodyScale * 0.8f, BodyScale * 1.3f));
            MakePart(template.visual, body, new Vector3(0f, 0.12f, 0.75f), new Vector3(0.7f, 0.7f, 0.7f)); // head
            MakePart(template.visual, body, new Vector3(0f, 0f, -0.8f), new Vector3(0.9f, 0.12f, 0.8f)); // tail
            _leftWing = MakeWing(template.visual, body, -1f);
            _rightWing = MakeWing(template.visual, body, 1f);
            _body = body;
        }

        _bird = bird;
        ModLog.Info($"CollectorBird: the Collector's stage {_stage} bird is out ({(_meshModel ? "your model" : "orb look; put bird-1.obj etc. in plugins/SpellBrigadeArcane/birds for a real model")}).");
        return true;
    }

    /// <summary>A wing that pivots at the body: the visible part sits out to the side of an empty hinge.</summary>
    private static Transform MakeWing(Transform visual, Transform body, float side)
    {
        var hinge = new GameObject("ARC_BirdWing").transform;
        hinge.SetParent(body, false);
        hinge.localPosition = new Vector3(0.35f * side, 0.15f, 0f);
        MakePart(visual, hinge, new Vector3(0.6f * side, 0f, 0f), new Vector3(1.5f, 0.12f, 0.75f));
        return hinge;
    }

    /// <summary>A copy of the orb's visual (its renderers only), placed and scaled as one part of the bird.</summary>
    private static Transform MakePart(Transform visual, Transform parent, Vector3 offset, Vector3 scale)
    {
        var part = Object.Instantiate(visual.gameObject, parent, false);
        part.name = "ARC_BirdPart";
        foreach (var behaviour in part.GetComponentsInChildren<MonoBehaviour>(true))
            if (behaviour != null) Object.Destroy(behaviour); // the look only: no orb scripts on the bird
        foreach (var collider in part.GetComponentsInChildren<Collider>(true))
            if (collider != null) Object.Destroy(collider);
        part.transform.localPosition = offset;
        part.transform.localRotation = Quaternion.identity;
        part.transform.localScale = Vector3.Scale(visual.localScale, scale);
        return part.transform;
    }

    /// <summary>
    /// Poses the bird the way a real one flies: it faces exactly where it is going (the brain only ever flies forward),
    /// banks into a turn by the angle the turn needs (tan(bank) = sideways acceleration / g), noses up in a climb and
    /// down in a dive, beats its wings harder when climbing, speeding up or flying slow, and holds them out to glide
    /// when diving or easing off.
    /// </summary>
    private static void Pose(BirdBrain brain, float dt, bool carrying)
    {
        if (_bird == null || _pose == null || !(dt > 0f)) return;
        var heading = brain.Heading;
        _bird.transform.rotation = Quaternion.Euler(0f, Mathf.Atan2(heading.X, heading.Z) * Mathf.Rad2Deg, 0f);

        var sideways = brain.YawRate * brain.Airspeed; // centripetal acceleration of the turn
        var targetBank = -Mathf.Clamp(Mathf.Atan(sideways / Gravity) * Mathf.Rad2Deg, -MaxBank, MaxBank);
        var targetPitch = -Mathf.Asin(Mathf.Clamp(heading.Y, -1f, 1f)) * Mathf.Rad2Deg * 0.8f;
        var smoothing = 1f - Mathf.Exp(-PoseSmoothing * dt);
        _bank = Mathf.Lerp(_bank, targetBank, smoothing);
        var pitchLimit = brain.State == BirdState.Diving ? 70f : MaxPitch; // r20: the dive read as level flight
        _pitch = Mathf.Lerp(_pitch, Mathf.Clamp(targetPitch, -pitchLimit, pitchLimit), smoothing);
        _pose.localRotation = Quaternion.Euler(_pitch, 0f, _bank);

        var effort = Mathf.Clamp01(brain.Effort + (carrying ? 0.15f : 0f));
        _effort = Mathf.Lerp(_effort, effort, 1f - Mathf.Exp(-4f * dt));
        _flapWeight = Mathf.MoveTowards(_flapWeight, _effort > 0.08f ? 1f : 0f, dt * 2.5f); // ease into and out of a glide
        _flapPhase += WingFlapSpeed * (0.7f + 0.6f * _effort) * dt;
        var amplitude = WingFlapAngle * (0.7f + 0.3f * _effort);

        // A quick downstroke and a slower upstroke, like a real wingbeat.
        var wave = Mathf.Sin(_flapPhase) + 0.25f * Mathf.Sin(2f * _flapPhase);
        var angle = Mathf.Lerp(GlideAngle, wave / 1.2f * amplitude, _flapWeight);
        if (_leftWing != null) _leftWing.localRotation = Quaternion.Euler(0f, 0f, -angle);
        if (_rightWing != null) _rightWing.localRotation = Quaternion.Euler(0f, 0f, angle);

        // A Meshy model is one piece: its wings are bent at the shoulders, and the body lifts on each downstroke.
        if (_meshModel && _body != null)
        {
            BirdModels.Flap(_modelStage, angle * MeshFlapScale + MeshFlapLift);
            _body.localPosition = new Vector3(0f, -Mathf.Cos(_flapPhase) * 0.05f * _flapWeight, 0f);
        }
    }

    /// <summary>
    /// Like the game's Hoarder: the more orbs the bird carries, the bigger it swells and the more golden it glows (the
    /// orbs themselves ride hidden inside it). Smoothed, with a gentle pulse while it carries anything.
    /// </summary>
    private static void ShowCarried(int count, float now)
    {
        var capacity = Math.Max(1, _brain?.Capacity ?? 1);
        var target = Math.Min(1f, count / (float)capacity);
        _fullness = Mathf.Lerp(_fullness, target, 1f - Mathf.Exp(-6f * Time.deltaTime));
        var pulse = count > 0 ? 0.03f * Mathf.Sin(now * 6f) : 0f;
        if (_pose != null) _pose.localScale = Vector3.one * (CollectorRules.StageScale(_stage) * (1f + CarrySwell * _fullness + pulse));
        if (_meshModel) BirdModels.Tint(Color.Lerp(Color.white, FullTint, _fullness), FullGlow * _fullness);

        // The load itself: one of the game's own orbs in its claws, at its real size, showing what the load is worth: a blue
        // until it carries a purple orb's worth of XP, then a purple, and a pink from a pink orb's worth.
        var rank = CollectorRules.CarryRank(CarriedXp(), OrbXpOf(2), OrbXpOf(3));
        if (rank != _bundleRank)
        {
            if (_bundle != null) Object.Destroy(_bundle.gameObject);
            _bundle = null;
            _bundleRank = rank;
            var look = LookFor(rank);
            if (look != null && _bird != null)
            {
                _bundle = Object.Instantiate(look.gameObject, _bird.transform, false).transform;
                _bundle.name = "ARC_BirdBundle";
                _bundle.gameObject.SetActive(true);
            }
        }

        if (_bundle != null && OrbLookSizes.TryGetValue(_bundleLookRank, out var real))
        {
            _bundle.localScale = real * (1f + 0.08f * Mathf.Sin(now * 8f));
            _bundle.localPosition = new Vector3(0f, BundleDrop * CollectorRules.StageScale(_stage), 0.1f);
        }
    }

    /// <summary>Hides the visuals of the orbs the bird carries and brings back any it no longer carries.</summary>
    private static void HideCarried(IReadOnlyList<int> carried)
    {
        for (var i = HiddenOrbs.Count - 1; i >= 0; i--)
        {
            var orb = HiddenOrbs[i];
            if (orb == null)
            {
                HiddenOrbs.RemoveAt(i);
                continue;
            }

            if (!carried.Contains(orb.GetInstanceID())) Reveal(orb);
        }

        foreach (var key in carried)
        {
            if (!OrbsByKey.TryGetValue(key, out var orb) || orb == null || HiddenOrbs.Contains(orb) || orb.visual == null) continue;
            orb.visual.gameObject.SetActive(false);
            HiddenOrbs.Add(orb);
        }
    }

    private static void Reveal(ExperienceOrb orb)
    {
        HiddenOrbs.Remove(orb);
        if (orb != null && orb.visual != null) orb.visual.gameObject.SetActive(true);
    }

    /// <summary>The game's orb sizes as ranks by worth: tiny 0, small (blue) 1, medium (purple) 2, big (pink) 3.</summary>
    private static int Rank(XPOrbSize size) => size switch
    {
        XPOrbSize.Tiny => 0,
        XPOrbSize.Small => 1,
        XPOrbSize.Medium => 2,
        _ => 3,
    };

    private static readonly Dictionary<int, float> OrbXp = new(); // the XP of each orb size, as last seen on the map

    internal static float OrbXpOf(int rank) => OrbXp.TryGetValue(rank, out var xp) ? xp : 0f;

    private static float CarriedXp()
    {
        var sum = 0f;
        if (_brain == null) return sum;
        foreach (var key in _brain.Carried)
            if (OrbsByKey.TryGetValue(key, out var orb) && orb != null) sum += orb.NumberOfExperience;
        return sum;
    }


    /// <summary>Keeps one hidden copy of each orb size's look the first time such an orb is on the map.</summary>
    private static void RememberLook(ExperienceOrb orb)
    {
        var rank = Rank(orb.size);
        if (OrbLooks.ContainsKey(rank) || orb.visual == null || !orb.IsReadyToBeAttracted) return; // after its drop animation, at full size
        if (_lookHolder == null)
        {
            _lookHolder = new GameObject("ARC_OrbLooks");
            Object.DontDestroyOnLoad(_lookHolder);
            _lookHolder.SetActive(false); // the copies never show here
        }

        var copy = MakePart(orb.visual, _lookHolder.transform, Vector3.zero, Vector3.one);
        copy.name = $"ARC_OrbLook_{orb.size}";
        OrbLooks[rank] = copy;
        OrbLookSizes[rank] = orb.visual.lossyScale; // its real size in the world
        ModLog.InfoOnce($"orb-look-{rank}", $"CollectorBird: learned the {orb.size} orb's look (rank {rank}).");
    }

    /// <summary>Lets others teach the shared orb looks.</summary>
    internal static void Learn(ExperienceOrb orb)
    {
        RememberLook(orb);
        if (orb.IsReadyToBeAttracted && orb.NumberOfExperience > 0f && orb.IsNotBeingAttracted) OrbXp[Rank(orb.size)] = orb.NumberOfExperience;
    }

    /// <summary>The hidden copy of a rank's orb look, if one was seen, with its real size in the world.</summary>
    internal static Transform? KnownLook(int rank, out Vector3 worldSize)
    {
        worldSize = Vector3.one;
        if (!OrbLooks.TryGetValue(rank, out var look) || look == null) return null;
        if (OrbLookSizes.TryGetValue(rank, out var size)) worldSize = size;
        return look;
    }

    /// <summary>The look for a rank, or the nearest one known (smaller first).</summary>
    private static Transform? LookFor(int rank)
    {
        if (rank < 0) return null;
        for (var r = rank; r >= 0; r--)
            if (OrbLooks.TryGetValue(r, out var look) && look != null)
            {
                _bundleLookRank = r;
                return look;
            }

        for (var r = rank + 1; r <= 3; r++)
            if (OrbLooks.TryGetValue(r, out var look) && look != null)
            {
                _bundleLookRank = r;
                return look;
            }

        return null;
    }

    private static void Hide()
    {
        if (_bird != null) _bird.SetActive(false);
    }

    /// <summary>Mission over or Collector off: removes the bird and lets go of carried orbs where they are.</summary>
    private static void Stop()
    {
        if (_brain == null && _bird == null) return;
        if (_fetched > 0 || _delivered > 0) ModLog.Info($"CollectorBird: {_fetched} orb(s) fetched, {_delivered} delivered this mission.");
        if (_bird != null) Object.Destroy(_bird);
        _bird = null;
        _leftWing = null;
        _rightWing = null;
        _pose = null;
        _body = null;
        _bundle = null;
        _bundleRank = -1;
        foreach (var orb in new List<ExperienceOrb>(HiddenOrbs)) Reveal(orb); // let go of carried orbs, visible again
        HiddenOrbs.Clear();
        _fullness = 0f;
        _brain = null;
        _attractor = null;
        _attractorTarget = null;
        _fetched = 0;
        _delivered = 0;
        Spots.Clear();
        ScannedSpots.Clear();
        _orbScanAt = -1f;
        OrbsByKey.Clear();
        CarriedOrbs.Clear();
        PotionsByKey.Clear();
        CarriedPotions.Clear();
        PotionCache.Clear();
        _dive = null;
        _nextDive = 0f;
        BirdMark.Clear();
    }

    /// <summary>The walkable ground under a spot (the enemies' navigation mesh), or null when there is none nearby.</summary>
    private static float? GroundAt(float x, float z)
    {
        var from = new Vector3(x, _brain != null ? _brain.Position.Y : 0f, z);
        if (!UnityEngine.AI.NavMesh.SamplePosition(from, out var hit, GroundSearch, UnityEngine.AI.NavMesh.AllAreas)) return null;
        var p = hit.position;
        // Only trust a point roughly under the bird: a far one belongs to some other floor.
        return (p.x - x) * (p.x - x) + (p.z - z) * (p.z - z) <= GroundSearch * GroundSearch * 0.25f ? p.y : null;
    }

    private static System.Numerics.Vector3 ToNumerics(Vector3 v) => new(v.x, v.y, v.z);

    private static Vector3 ToUnity(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}
