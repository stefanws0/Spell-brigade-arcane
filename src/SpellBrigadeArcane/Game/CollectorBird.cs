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
    private const float WingFlapSpeed = 14f;
    private const float WingFlapAngle = 40f;
    private const float BodyScale = 1.6f;

    private static readonly List<OrbSpot> Spots = new();
    private static readonly Dictionary<int, ExperienceOrb> OrbsByKey = new();

    private static BirdBrain? _brain;
    private static GameObject? _bird;
    private static Transform? _leftWing;
    private static Transform? _rightWing;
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

        var step = brain.Tick(Time.deltaTime, ToNumerics(owner), Spots);
        var position = ToUnity(brain.Position);
        var previous = _bird.transform.position;
        _bird.transform.position = position;
        var heading = position - previous;
        heading.y = 0f;
        if (heading.sqrMagnitude > 0.0001f) _bird.transform.rotation = Quaternion.LookRotation(heading.normalized, Vector3.up);
        Flap(now);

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

        if (template == null) return false;
        ModLog.Step("CollectorBird: making the bird from an orb's look");
        var bird = new GameObject("ARC_CollectorBird");
        Object.DontDestroyOnLoad(bird);
        var bodyPart = MakePart(template.visual, bird.transform, Vector3.zero, new Vector3(BodyScale, BodyScale * 0.8f, BodyScale * 1.3f));
        _leftWing = MakePart(template.visual, bird.transform, new Vector3(-0.55f, 0.1f, 0f), new Vector3(1.4f, 0.15f, 0.7f));
        _rightWing = MakePart(template.visual, bird.transform, new Vector3(0.55f, 0.1f, 0f), new Vector3(1.4f, 0.15f, 0.7f));
        if (bodyPart == null)
        {
            Object.Destroy(bird);
            return false;
        }

        _bird = bird;
        ModLog.Info("CollectorBird: the Collector's bird is out.");
        return true;
    }

    /// <summary>A copy of the orb's visual (its renderers only), placed and scaled as one part of the bird.</summary>
    private static Transform? MakePart(Transform visual, Transform parent, Vector3 offset, Vector3 scale)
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

    private static void Flap(float now)
    {
        var angle = Mathf.Sin(now * WingFlapSpeed) * WingFlapAngle;
        if (_leftWing != null) _leftWing.localRotation = Quaternion.Euler(0f, 0f, angle);
        if (_rightWing != null) _rightWing.localRotation = Quaternion.Euler(0f, 0f, -angle);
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
