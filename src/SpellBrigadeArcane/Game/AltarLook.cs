namespace SpellBrigadeArcane.Game;

using System;
using System.IO;
using SpellBrigadeArcane.Core;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The Hoarder altar's look (this PC only): the monkey idol shrine from <c>plugins/SpellBrigadeArcane/altar/altar.obj</c>
/// (with <c>altar.png</c>), facing you, with the game's pink orb hovering over its offering bowl and small blue and purple
/// orbs circling in it. The pink orb swells as the monkey's stash grows. Without the model file it falls back to a stone
/// pedestal cut from a rock on the map.
/// </summary>
internal sealed class AltarLook
{
    private const float PedestalHeight = 1.5f;
    private const float IdolHeight = 1.7f; // about a wizard and a half

    // Where the idol's bowl is, as shares of the model's height (measured on the Meshy model: rim 0.538 up, centre 0.22 forward,
    // radius 0.196).
    private const float BowlUp = 0.538f;
    private const float BowlForward = 0.22f;
    private const float BowlRadius = 0.196f;

    private static Mesh? _idolMesh;
    private static Texture2D? _idolTexture;
    private static bool _idolTried;

    private Vector3 _orbCentre; // local: where the orbs gather
    private float _orbitRadius = 0.95f;
    private float _bigWorld = 0.9f; // the pink orb's largest side in the world, before it swells
    private float _smallWorld = 0.35f;

    private readonly GameObject _root;
    private readonly Transform?[] _slots = new Transform?[3];
    private readonly int[] _slotRanks = { -1, -1, -1 };
    private readonly Vector3[] _lookScale = { Vector3.one, Vector3.one, Vector3.one };
    private readonly float[] _lookSize = { 1f, 1f, 1f };

    public AltarLook(Vector3 at, Vector3 facing, Component? wizard)
    {
        _root = new GameObject("ARC_HoarderAltar");
        _root.transform.position = at;
        var look = facing - at;
        look.y = 0f;
        if (look.sqrMagnitude > 0.01f) _root.transform.rotation = Quaternion.LookRotation(look.normalized, Vector3.up);
        if (!MakeIdol(wizard))
        {
            MakePedestal();
            _orbCentre = new Vector3(0f, PedestalHeight + 0.75f, 0f);
        }
    }

    private float _hitUntil;

    /// <summary>Shakes the altar a moment: enemies are wearing it down.</summary>
    public void Hit(float now) => _hitUntil = now + 0.15f;

    public void Destroy()
    {
        if (_root != null) Object.Destroy(_root);
    }

    /// <summary>Circles up to 3 of the game's orbs in the bowl, showing what the altar holds (<see cref="CollectorRules.AltarOrbs"/>).</summary>
    public void Animate(float time, int[] ranks)
    {
        if (_root == null) return;
        LearnLooks();
        var shake = time < _hitUntil ? new Vector3(Mathf.Sin(time * 90f), 0f, Mathf.Cos(time * 77f)) * 0.04f : Vector3.zero;
        for (var c = 0; c < _root.transform.childCount; c++)
        {
            var child = _root.transform.GetChild(c);
            if (child.name == "ARC_AltarIdol") child.localPosition = new Vector3(shake.x, child.localPosition.y, shake.z);
        }

        for (var i = 0; i < _slots.Length; i++)
        {
            var rank = i < ranks.Length ? ranks[i] : -1;
            if (rank != _slotRanks[i] || (rank > 0 && _slots[i] == null))
            {
                if (_slots[i] != null) Object.Destroy(_slots[i]!.gameObject);
                _slots[i] = rank > 0 ? MakeOrb(rank, out _lookSize[i]) : null;
                if (_slots[i] != null) _lookScale[i] = _slots[i]!.localScale;
                _slotRanks[i] = rank;
            }

            var orb = _slots[i];
            if (orb == null) continue;
            var count = Mathf.Max(1, ranks.Length);
            var a = time * 1.6f + i * (Mathf.PI * 2f / count);
            var radius = count == 1 ? 0f : _orbitRadius;
            var world = rank switch { 1 => _smallWorld, 2 => (_smallWorld + _bigWorld) * 0.5f, _ => _bigWorld * 0.8f };
            orb.localPosition = _orbCentre + new Vector3(Mathf.Cos(a) * radius, world * 0.6f + Mathf.Sin(time * 2f + i) * 0.04f, Mathf.Sin(a) * radius);
            orb.localScale = _lookScale[i] * (world / Mathf.Max(0.01f, _lookSize[i]));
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

    /// <summary>The idol model, if its file is there; the orbs then sit in its bowl.</summary>
    private bool MakeIdol(Component? wizard)
    {
        LoadIdol();
        if (_idolMesh == null) return false;
        var idol = new GameObject("ARC_AltarIdol");
        idol.transform.SetParent(_root.transform, false);
        idol.AddComponent<MeshFilter>().sharedMesh = _idolMesh;
        var material = BirdModels.MakeMaterial(wizard, _idolTexture);
        if (material != null) idol.AddComponent<MeshRenderer>().sharedMaterial = material;
        else idol.AddComponent<MeshRenderer>();
        var height = _idolMesh.bounds.size.y; // the model is normalised: its largest side (here its height) is 1
        var scale = IdolHeight / Mathf.Max(0.01f, height);
        idol.transform.localScale = Vector3.one * scale;
        idol.transform.localPosition = new Vector3(0f, -_idolMesh.bounds.min.y * scale, 0f); // stands on the ground
        _orbCentre = new Vector3(0f, IdolHeight * BowlUp, IdolHeight * BowlForward);
        _orbitRadius = IdolHeight * BowlRadius * 0.6f;
        _bigWorld = IdolHeight * 0.13f;
        _smallWorld = IdolHeight * 0.06f;
        return true;
    }

    private static string Folder => Path.Combine(Path.GetDirectoryName(typeof(AltarLook).Assembly.Location) ?? ".", "altar");

    private static void LoadIdol()
    {
        if (_idolTried) return;
        _idolTried = true;
        var obj = Path.Combine(Folder, "altar.obj");
        if (!File.Exists(obj))
        {
            ModLog.Info("AltarLook: no altar/altar.obj next to the mod; the altar is a stone pedestal.");
            return;
        }

        try
        {
            var model = ObjModel.Parse(File.ReadAllText(obj));
            var mesh = new Mesh { name = "ARC_AltarIdol" };
            if (model.Vertices.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            var v = new Vector3[model.Vertices.Length];
            for (var i = 0; i < v.Length; i++) v[i] = new Vector3(model.Vertices[i].X, model.Vertices[i].Y, model.Vertices[i].Z);
            var uv = new Vector2[model.Uvs.Length];
            for (var i = 0; i < uv.Length; i++) uv[i] = new Vector2(model.Uvs[i].X, model.Uvs[i].Y);
            mesh.vertices = v;
            mesh.uv = uv;
            if (model.Normals.Length == v.Length)
            {
                var n = new Vector3[v.Length];
                for (var i = 0; i < n.Length; i++) n[i] = new Vector3(model.Normals[i].X, model.Normals[i].Y, model.Normals[i].Z);
                mesh.normals = n;
            }

            mesh.triangles = model.Triangles;
            if (model.Normals.Length != v.Length) mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            _idolMesh = mesh;

            foreach (var ext in new[] { ".png", ".jpg", ".jpeg" })
            {
                var png = Path.Combine(Folder, "altar" + ext);
                if (!File.Exists(png)) continue;
                var texture = new Texture2D(2, 2) { name = "ARC_AltarTexture" };
                if (ImageConversion.LoadImage(texture, File.ReadAllBytes(png)))
                {
                    texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
                    _idolTexture = texture;
                }

                break;
            }

            ModLog.Info($"AltarLook: loaded the monkey idol ({v.Length} vertices{(_idolTexture == null ? ", no texture" : string.Empty)}).");
        }
        catch (Exception ex)
        {
            _idolMesh = null;
            ModLog.Warn($"AltarLook: could not read {obj}: {ex.GetType().Name}: {ex.Message}. Using the stone pedestal.");
        }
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
