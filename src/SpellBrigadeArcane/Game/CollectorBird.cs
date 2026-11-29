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
    private const float CarryOffset = -0.6f; // carried orbs hang just below the bird
    private const float WingFlapSpeed = 11f;
    private const float WingFlapAngle = 40f;
    private const float BodyScale = 1.6f;
    private const float MaxBank = 40f; // degrees of roll in a hard turn
    private const float MaxPitch = 30f;
    private const float PoseSmoothing = 8f;
    private const float MeshFlapScale = 1.1f; // the bent model's wingbeat, relative to the orb bird's
    private const float MeshFlapLift = 5f; // wings rest slightly raised

    private static readonly List<OrbSpot> Spots = new();
    private static readonly Dictionary<int, ExperienceOrb> OrbsByKey = new();

    private static BirdBrain? _brain;
    private static GameObject? _bird;
    private static Transform? _leftWing;
    private static Transform? _rightWing;
    private static Transform? _pose; // banks and pitches inside the bird, which only turns to its heading
    private static Transform? _body; // the model: Meshy mesh or orb-look parts
    private static readonly List<Transform> CarryGlows = new();
    private static int _stage;
    private static int _modelStage;
    private static Vector3 _glowBase = Vector3.one;
    private static bool _meshModel;
    private static float _heading;
    private static float _bank;
    private static float _pitch;
    private static float _flapPhase;
    private static ExperienceOrbAttractor? _attractor;
    private static ICanAttractExperience? _attractorTarget;
    private static int _fetched;
    private static int _delivered;

    public static void Update(float now)
    {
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

        CollectOrbs();
        if (_bird == null && !TryMakeBird()) return; // needs an orb on the map to copy its look
        _brain ??= new BirdBrain(ToNumerics(owner + Vector3.up * BirdBrain.Height), MissionBonuses.CollectorCapacity);
        _bird!.SetActive(true);

        var brain = _brain;
        foreach (var key in new List<int>(brain.Carried))
            if (!OrbsByKey.ContainsKey(key)) brain.Lost(key); // collected by a teammate or destroyed

        var dt = Time.deltaTime;
        var step = brain.Tick(dt, ToNumerics(owner), Spots);
        var position = ToUnity(brain.Position);
        _bird.transform.position = position;
        Pose(ToUnity(brain.Velocity), dt, brain.Carried.Count > 0);
        ShowCarried(brain.Carried.Count, now);

        if (step.Picked != null) _fetched++;
        for (var i = 0; i < brain.Carried.Count; i++)
        {
            if (!OrbsByKey.TryGetValue(brain.Carried[i], out var orb) || orb == null) continue;
            orb.SetPosition(position + new Vector3(0f, CarryOffset - 0.25f * i, 0f));
        }

        if (step.Delivered) Deliver();
        else TrackCarried();
    }

    /// <summary>The orbs the bird may fetch this frame: on the map, ready, and not already flying to someone.</summary>
    private static void CollectOrbs()
    {
        Spots.Clear();
        var carried = _brain?.Carried;
        var all = ExperienceOrb.AllOrbs;
        if (all == null)
        {
            OrbsByKey.Clear();
            return;
        }

        var seen = new HashSet<int>();
        for (var i = 0; i < all.Count; i++)
        {
            var orb = all[i];
            if (orb == null) continue;
            var key = orb.GetInstanceID();
            var isCarried = carried != null && carried.Contains(key);
            if (!isCarried && (!orb.IsReadyToBeAttracted || !orb.IsNotBeingAttracted)) continue;
            seen.Add(key);
            OrbsByKey[key] = orb;
            if (!isCarried) Spots.Add(new OrbSpot(key, ToNumerics(orb.GetPosition())));
        }

        foreach (var key in new List<int>(OrbsByKey.Keys))
            if (!seen.Contains(key)) OrbsByKey.Remove(key);
    }

    /// <summary>Hands what the bird brought to the wizard: the Collector's level bonus first, then the game's own attraction.</summary>
    private static void Deliver()
    {
        // The brain has already emptied its list; deliver every orb we were moving along with it.
        var percent = MissionBonuses.CollectorOrbPercent;
        var count = 0;
        foreach (var orb in CarriedOrbs)
        {
            if (orb == null) continue;
            try
            {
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
            if (OrbsByKey.TryGetValue(key, out var orb) && orb != null && !CarriedOrbs.Contains(orb)) CarriedOrbs.Add(orb);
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

        CarryGlows.Clear();
        _glowBase = template.visual.localScale * 1.4f;
        for (var i = 0; i < BirdBrain.MaxCapacity; i++)
        {
            var glow = MakePart(template.visual, bird.transform, new Vector3(0f, CarryOffset - 0.4f * i, 0f), Vector3.one * 1.4f);
            glow.name = "ARC_BirdCarryGlow";
            glow.gameObject.SetActive(false);
            CarryGlows.Add(glow);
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
    /// Turns the bird to where it flies, banks it into turns and pitches it up or down with its climb, all smoothed.
    /// Wings beat fast when climbing or carrying, slowly when cruising, and are held still in a dive (a glide).
    /// </summary>
    private static void Pose(Vector3 velocity, float dt, bool carrying)
    {
        if (_bird == null || _pose == null || !(dt > 0f)) return;
        var flat = new Vector3(velocity.x, 0f, velocity.z);
        var speed = flat.magnitude;
        var turnRate = 0f;
        if (speed > 0.3f)
        {
            var heading = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
            turnRate = Mathf.DeltaAngle(_heading, heading) / dt;
            _heading = Mathf.LerpAngle(_heading, heading, 1f - Mathf.Exp(-PoseSmoothing * 1.5f * dt));
        }

        _bird.transform.rotation = Quaternion.Euler(0f, _heading, 0f);
        var smoothing = 1f - Mathf.Exp(-PoseSmoothing * dt);
        var targetBank = Mathf.Clamp(-turnRate * 0.25f, -MaxBank, MaxBank);
        var targetPitch = speed > 0.3f || Mathf.Abs(velocity.y) > 0.3f
            ? Mathf.Clamp(-Mathf.Atan2(velocity.y, Mathf.Max(speed, 0.5f)) * Mathf.Rad2Deg, -MaxPitch, MaxPitch)
            : 0f;
        _bank = Mathf.Lerp(_bank, targetBank, smoothing);
        _pitch = Mathf.Lerp(_pitch, targetPitch, smoothing);
        _pose.localRotation = Quaternion.Euler(_pitch, 0f, _bank);

        var diving = velocity.y < -2f;
        var climbing = velocity.y > 1f;
        var beat = diving ? 0f : climbing || carrying ? WingFlapSpeed * 1.4f : WingFlapSpeed * (speed > 4f ? 0.8f : 1f);
        _flapPhase += beat * dt;
        var angle = diving ? -WingFlapAngle * 0.35f : Mathf.Sin(_flapPhase) * WingFlapAngle;
        if (_leftWing != null) _leftWing.localRotation = Quaternion.Euler(0f, 0f, -angle);
        if (_rightWing != null) _rightWing.localRotation = Quaternion.Euler(0f, 0f, angle);

        // A Meshy model is one piece: its wings are bent at the shoulders, and the body bobs against the beat.
        if (_meshModel && _body != null)
        {
            BirdModels.Flap(_modelStage, angle * MeshFlapScale + MeshFlapLift);
            var pulse = diving ? 0f : Mathf.Sin(_flapPhase);
            _body.localPosition = new Vector3(0f, -pulse * 0.05f, 0f);
        }
    }

    /// <summary>One bright glow under the bird per carried orb, pulsing, so you can see at a glance that it has orbs.</summary>
    private static void ShowCarried(int count, float now)
    {
        for (var i = 0; i < CarryGlows.Count; i++)
        {
            var glow = CarryGlows[i];
            if (glow == null) continue;
            var on = i < count;
            if (glow.gameObject.activeSelf != on) glow.gameObject.SetActive(on);
            if (!on) continue;
            var pulse = 1f + 0.2f * Mathf.Sin(now * 9f + i);
            glow.localScale = _glowBase * (pulse * CollectorRules.StageScale(_stage));
        }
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
        CarryGlows.Clear();
        _brain = null;
        _attractor = null;
        _attractorTarget = null;
        _fetched = 0;
        _delivered = 0;
        Spots.Clear();
        OrbsByKey.Clear();
        CarriedOrbs.Clear();
    }

    private static System.Numerics.Vector3 ToNumerics(Vector3 v) => new(v.x, v.y, v.z);

    private static Vector3 ToUnity(System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);
}
