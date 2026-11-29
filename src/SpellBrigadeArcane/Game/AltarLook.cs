namespace SpellBrigadeArcane.Game;

using System;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The Hoarder altar's look (this PC only): a stone pedestal, cut from a rock on the map when one fits, with the game's
/// big pink orb floating above it and small blue and purple orbs circling it. The glow grows with the monkey's stash.
/// </summary>
internal sealed class AltarLook
{
    private const float PedestalHeight = 1.5f;
    private const float OrbitRadius = 0.95f;

    private readonly GameObject _root;
    private Transform? _big;
    private readonly Transform?[] _small = new Transform?[3];
    private static readonly int[] SmallRanks = { 1, 1, 2 };
    private float _bigSize = 1f;
    private readonly float[] _smallSize = new float[3];

    public AltarLook(Vector3 at)
    {
        _root = new GameObject("ARC_HoarderAltar");
        _root.transform.position = at;
        MakePedestal();
    }

    public void Destroy()
    {
        if (_root != null) Object.Destroy(_root);
    }

    /// <summary>Bobs and circles the orbs; <paramref name="fullness"/> 0..1 makes the big orb swell and glow.</summary>
    public void Animate(float time, float fullness)
    {
        if (_root == null) return;
        LearnLooks();
        if (_big == null) _big = MakeOrb(3, out _bigSize);
        for (var i = 0; i < _small.Length; i++)
            if (_small[i] == null) _small[i] = MakeOrb(SmallRanks[i], out _smallSize[i]);

        var top = PedestalHeight + 0.75f;
        if (_big != null)
        {
            _big.localPosition = new Vector3(0f, top + Mathf.Sin(time * 2f) * 0.15f, 0f);
            _big.localScale = Vector3.one * (_bigSize * 2.2f * (1f + 0.5f * Mathf.Clamp01(fullness)));
        }

        for (var i = 0; i < _small.Length; i++)
        {
            var orb = _small[i];
            if (orb == null) continue;
            var a = time * 1.6f + i * 2.094f;
            orb.localPosition = new Vector3(Mathf.Cos(a) * OrbitRadius, top - 0.15f + Mathf.Sin(a * 2f) * 0.2f, Mathf.Sin(a) * OrbitRadius);
            orb.localScale = Vector3.one * (_smallSize[i] * 1.3f);
        }
    }

    private static void LearnLooks()
    {
        var all = ExperienceOrb.AllOrbs;
        for (var i = 0; all != null && i < all.Count; i++)
            if (all[i] != null) CollectorBird.Learn(all[i]);
    }

    private Transform? MakeOrb(int rank, out float size)
    {
        size = 1f;
        var look = CollectorBird.KnownLook(rank, out var world);
        if (look == null) return null;
        var copy = Object.Instantiate(look.gameObject, _root.transform, false);
        copy.name = $"ARC_AltarOrb_{rank}";
        copy.SetActive(true);
        copy.transform.localRotation = Quaternion.identity;
        size = Mathf.Max(world.x, Mathf.Max(world.y, world.z));
        return copy.transform;
    }

    /// <summary>A rock from the map (its mesh and material) stretched into a pillar, or a plain stone cylinder.</summary>
    private void MakePedestal()
    {
        MeshRenderer? rock = null;
        try
        {
            foreach (var r in Object.FindObjectsOfType<MeshRenderer>())
            {
                if (r == null || !r.enabled) continue;
                var name = r.gameObject.name.ToLowerInvariant();
                if (!(name.Contains("rock") || name.Contains("stone") || name.Contains("boulder") || name.Contains("pillar") || name.Contains("ruin"))) continue;
                var size = r.bounds.size;
                if (size.y < 0.4f || size.y > 6f || size.x > 6f || size.z > 6f) continue;
                var filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                rock = r;
                break;
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn($"AltarLook: could not look for a rock: {ex.GetType().Name}: {ex.Message}");
        }

        GameObject pillar;
        if (rock != null)
        {
            pillar = new GameObject("ARC_AltarStone");
            pillar.AddComponent<MeshFilter>().sharedMesh = rock.GetComponent<MeshFilter>().sharedMesh;
            pillar.AddComponent<MeshRenderer>().sharedMaterials = rock.sharedMaterials;
            pillar.transform.SetParent(_root.transform, false);
            pillar.transform.rotation = rock.transform.rotation;
            var bounds = rock.bounds.size;
            var scale = rock.transform.lossyScale;
            var width = 1.1f / Mathf.Max(0.01f, Mathf.Max(bounds.x, bounds.z));
            var height = PedestalHeight / Mathf.Max(0.01f, bounds.y);
            pillar.transform.localScale = new Vector3(scale.x * width, scale.y * height, scale.z * width);
            var b = pillar.GetComponent<MeshRenderer>().bounds;
            pillar.transform.position += new Vector3(_root.transform.position.x - b.center.x, _root.transform.position.y - b.min.y, _root.transform.position.z - b.center.z);
            ModLog.InfoOnce("altar-rock", $"AltarLook: the altar's pedestal uses the map's '{rock.gameObject.name}'.");
        }
        else
        {
            pillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pillar.name = "ARC_AltarStone";
            var collider = pillar.GetComponent<Collider>();
            if (collider != null) Object.Destroy(collider);
            pillar.transform.SetParent(_root.transform, false);
            pillar.transform.localScale = new Vector3(0.9f, PedestalHeight / 2f, 0.9f);
            pillar.transform.localPosition = new Vector3(0f, PedestalHeight / 2f, 0f);
            var m = pillar.GetComponent<MeshRenderer>().material;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.5f, 0.48f, 0.43f));
            if (m.HasProperty("_Color")) m.SetColor("_Color", new Color(0.5f, 0.48f, 0.43f));
            ModLog.InfoOnce("altar-cylinder", "AltarLook: no rock on this map fits; the altar's pedestal is a plain stone cylinder.");
        }

        foreach (var c in pillar.GetComponentsInChildren<Collider>(true))
            if (c != null) Object.Destroy(c);
    }
}
