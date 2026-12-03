using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SpellBrigadeArcane.Game;

/// <summary>
/// The game's own effects, reused for Taskmaster (Stefan 12-02: helpers must look like the game, not drawn lines).
/// A prefab (or one child of it, "Root/child/child") is copied under an inactive holder, its scripts are removed so it
/// can't do anything but look, optionally recoloured (every colour property, particle colours, line colours keep their
/// brightness and alpha and take the tint's hue), scaled to a radius and played. Null when the game hasn't loaded it.
/// </summary>
internal static class GameVfx
{
    // names from the 12-02 effect survey (taskmaster-vfx-r14.txt)
    public const string Shockwave = "PushObjectivePushable_Explosion";           // shockwave ring (flash, shrapnel and cleaner dropped)

    /// <summary>Parts of the explosion that blow out when scaled up (r15: white stretched shards) or clean sludge.</summary>
    public static readonly string[] ShockwaveDrops = { "ExplosionCleaner", "Ps_Flash", "Ps_Shrapnel" };
    public const string Burst = "PushObjectivePushable/PS_Performed";             // radial burst (core kicked)
    public const string WindUp = "PushObjectivePushable/PS_WindUp";               // smoke ring pulling in
    public const string MagicCircle = "MagicCircle_ApplyDamage";                  // rune circle with edge, wall and sparks
    public const string Lightning = "LightningLine";                              // animated lightning line
    public const string LightningHit = "PetrifiedEnemy_Fleshcrab/LightingStrikeVisualizer/Lightning_hit";
    public const string StoneDust = "PS_Destroy_Statue_FleshCrab/Ps_Swirl/Ps_Smoke";
    public const string StoneBurst = "PS_Destroy_Statue_FleshCrab";
    public const string Cleaner = "PushObjectivePushable_Explosion/ExplosionCleaner"; // cleans the Clean objective's sludge

    private static readonly Dictionary<string, GameObject> Roots = new();
    private static float _indexedAt = -100f;
    private static GameObject? _holder;
    private static readonly HashSet<string> Missing = new();
    private static readonly Dictionary<(IntPtr, int), Material> Tinted = new();

    /// <summary>Spawned copies (self-test).</summary>
    public static int Spawned;

    public static GameObject? Find(string path)
    {
        var parts = path.Split('/');
        if (!Roots.TryGetValue(parts[0], out var root) || root == null || root.WasCollected)
        {
            // perf: FindObjectsOfTypeAll is very slow; re-index only for a path not already known to be missing
            if (!Missing.Contains(path) && Time.realtimeSinceStartup - _indexedAt > 10f) Index();
            if (!Roots.TryGetValue(parts[0], out root) || root == null)
            {
                if (Missing.Add(path)) ModLog.Info($"Taskmaster: game effect {path} isn't loaded; using the plain look.");
                return null;
            }
        }

        var t = root.transform;
        for (var i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
        if (t == null && Missing.Add(path)) ModLog.Info($"Taskmaster: game effect {path} has no such part.");
        return t == null ? null : t.gameObject;
    }

    /// <summary>
    /// Indexes the game's loaded effect prefabs at mission start (once a session), so the slow search (100+ ms) doesn't
    /// land in the middle of the first objective.
    /// </summary>
    public static void Prewarm()
    {
        if (Roots.Count > 0) return;
        var start = Time.realtimeSinceStartup;
        Index();
        ModLog.Info(FormattableString.Invariant($"Taskmaster: indexed {Roots.Count} game effect prefab(s) at mission start ({(Time.realtimeSinceStartup - start) * 1000f:0} ms)."));
    }

    private static void Index()
    {
        _indexedAt = Time.realtimeSinceStartup;
        foreach (var go in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (go == null || go.transform.parent != null || go.scene.IsValid()) continue;
            if (!Roots.ContainsKey(go.name)) Roots[go.name] = go;
        }
    }

    private static Transform Holder()
    {
        if (_holder == null)
        {
            _holder = new GameObject("TaskmasterVfxHolder");
            _holder.SetActive(false);
            Object.DontDestroyOnLoad(_holder);
        }

        return _holder.transform;
    }

    /// <summary>A stripped, inactive copy (call <see cref="Show"/> to place and start it). Null if not loaded.</summary>
    public static GameObject? Copy(string path, Color? tint, params string[] drop) => Copy(path, tint, false, drop);

    /// <summary>As above; <paramref name="bright"/> lifts dark source colours (the damage circle is maroon) to a glowing tint.</summary>
    public static GameObject? Copy(string path, Color? tint, bool bright, params string[] drop)
    {
        var source = Find(path);
        if (source == null) return null;
        try
        {
            var copy = Object.Instantiate(source, Holder());
            copy.name = "Taskmaster_" + source.name;
            foreach (var mb in copy.GetComponentsInChildren<MonoBehaviour>(true))
                if (mb != null) Object.DestroyImmediate(mb);
            foreach (var name in drop)
            {
                var part = FindDeep(copy.transform, name);
                if (part != null) Object.DestroyImmediate(part.gameObject);
            }

            foreach (var c in copy.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (var ps in copy.GetComponentsInChildren<ParticleSystem>(true))
            {
                var main = ps.main;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                main.playOnAwake = true;
            }

            if (tint != null) Tint(copy, tint.Value, bright);
            Spawned++;
            return copy;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamevfx-" + path, $"Taskmaster: copying game effect {path} failed ({ex.GetType().Name}: {ex.Message}).");
            return null;
        }
    }

    /// <summary>Places a copy, scales it so its widest part is <paramref name="radius"/> (0 = as is), plays it and removes it after <paramref name="seconds"/> (0 = keep).</summary>
    public static GameObject Show(GameObject copy, Vector3 at, float radius, float seconds, bool flat = false)
    {
        var t = copy.transform;
        t.SetParent(null, false);
        t.position = at;
        if (flat) t.rotation = Quaternion.identity;
        if (radius > 0f)
        {
            var natural = NaturalRadius(copy);
            if (natural > 0.01f) t.localScale = t.localScale * (radius / natural);
        }

        copy.SetActive(true);
        foreach (var ps in copy.GetComponentsInChildren<ParticleSystem>(true))
        {
            ps.Clear(false);
            ps.Play(false);
        }

        if (seconds > 0f) Object.Destroy(copy, seconds);
        return copy;
    }

    /// <summary>Copy + Show in one go; null if the effect isn't loaded.</summary>
    public static GameObject? Play(string path, Vector3 at, float radius, float seconds, Color? tint = null, params string[] drop) =>
        Play(path, at, radius, seconds, tint, false, drop);

    public static GameObject? Play(string path, Vector3 at, float radius, float seconds, Color? tint, bool bright, params string[] drop)
    {
        var copy = Copy(path, tint, bright, drop);
        return copy == null ? null : Show(copy, at, radius, seconds);
    }

    /// <summary>How wide the effect is before scaling: its meshes' footprint, or its biggest particle.</summary>
    private static float NaturalRadius(GameObject copy)
    {
        var r = 0f;
        foreach (var mf in copy.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf == null || mf.sharedMesh == null) continue;
            var e = mf.sharedMesh.bounds.extents;
            var s = mf.transform.lossyScale;
            r = Math.Max(r, Math.Max(e.x * Math.Abs(s.x), e.z * Math.Abs(s.z)));
            r = Math.Max(r, e.y * Math.Abs(s.y) * (mf.transform.up.y < 0.5f ? 1f : 0f)); // quads lying flat
        }

        if (r > 0.01f) return r;
        foreach (var ps in copy.GetComponentsInChildren<ParticleSystem>(true))
        {
            var size = ps.main.startSize;
            var max = size.mode == ParticleSystemCurveMode.Constant ? size.constant : size.constantMax;
            r = Math.Max(r, max * 0.5f * Math.Abs(ps.transform.lossyScale.x));
        }

        return r;
    }

    private static Transform? FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        for (var i = 0; i < t.childCount; i++)
        {
            var found = FindDeep(t.GetChild(i), name);
            if (found != null) return found;
        }

        return null;
    }

    // ------------------------------------------------------------------------------------------------- recolouring

    /// <summary>Gives a colour the tint's hue and saturation, keeping its brightness (HDR glow included) and alpha.</summary>
    public static Color Map(Color c, Color tint, bool bright = false)
    {
        var v = Math.Max(c.r, Math.Max(c.g, c.b));
        if (bright) v = Math.Max(v, 2.5f); // glow (HDR) instead of the source's dark shade
        var t = Math.Max(tint.r, Math.Max(tint.g, tint.b));
        var k = t > 0.001f ? v / t : 0f;
        return new Color(tint.r * k, tint.g * k, tint.b * k, c.a);
    }

    public static void Tint(GameObject root, Color tint, bool bright = false)
    {
        var key = ColourKey(tint) ^ (bright ? 1 << 30 : 0);
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            var mats = r.sharedMaterials;
            var changed = false;
            for (var i = 0; mats != null && i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null) continue;
                if (!Tinted.TryGetValue((m.Pointer, key), out var copy))
                {
                    copy = new Material(m) { name = m.name + "_Taskmaster", hideFlags = HideFlags.DontUnloadUnusedAsset };
                    foreach (var id in ColourIds(copy)) copy.SetColor(id, Map(copy.GetColor(id), tint, bright));
                    Tinted[(m.Pointer, key)] = copy;
                }

                mats[i] = copy;
                changed = true;
            }

            if (changed) r.sharedMaterials = mats;
            var lr = r.TryCast<LineRenderer>();
            if (lr != null)
            {
                lr.startColor = Map(lr.startColor, tint);
                lr.endColor = Map(lr.endColor, tint);
            }
        }

        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            main.startColor = Map(main.startColor, tint);
            var col = ps.colorOverLifetime;
            if (col.enabled) col.color = Map(col.color, tint);
        }
    }

    private static int ColourKey(Color c) => ((int)(c.r * 255) << 16) | ((int)(c.g * 255) << 8) | (int)(c.b * 255);

    private static List<int> ColourIds(Material m)
    {
        var ids = new List<int>();
        var shader = m.shader;
        if (shader == null) return ids;
        for (var i = 0; i < shader.GetPropertyCount(); i++)
            if (shader.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Color) ids.Add(shader.GetPropertyNameId(i));
        return ids;
    }

    private static ParticleSystem.MinMaxGradient Map(ParticleSystem.MinMaxGradient src, Color tint)
    {
        var mode = src.mode;
        var o = new ParticleSystem.MinMaxGradient(Map(src.color, tint));
        switch (mode)
        {
            case ParticleSystemGradientMode.Color:
                break;
            case ParticleSystemGradientMode.TwoColors:
                o.colorMin = Map(src.colorMin, tint);
                o.colorMax = Map(src.colorMax, tint);
                break;
            case ParticleSystemGradientMode.Gradient:
            case ParticleSystemGradientMode.RandomColor:
                if (src.gradient != null) o.gradient = Map(src.gradient, tint);
                break;
            case ParticleSystemGradientMode.TwoGradients:
                if (src.gradientMin != null) o.gradientMin = Map(src.gradientMin, tint);
                if (src.gradientMax != null) o.gradientMax = Map(src.gradientMax, tint);
                break;
            default:
                return src;
        }

        o.mode = mode;
        return o;
    }

    private static Gradient Map(Gradient src, Color tint)
    {
        var keys = src.colorKeys;
        var outKeys = new GradientColorKey[keys.Length];
        for (var i = 0; i < keys.Length; i++) outKeys[i] = new GradientColorKey(Map(keys[i].color, tint), keys[i].time);
        var alphas = src.alphaKeys;
        var outAlphas = new GradientAlphaKey[alphas.Length];
        for (var i = 0; i < alphas.Length; i++) outAlphas[i] = alphas[i];
        var g = new Gradient { mode = src.mode };
        g.SetKeys(outKeys, outAlphas);
        return g;
    }

    // ------------------------------------------------------------------------------------------------- lines

    /// <summary>A copy of the game's animated lightning line (optionally recoloured), active, with two points. Null if not loaded.</summary>
    public static LineRenderer? LightningLine(Color? tint, float width)
    {
        var copy = Copy(Lightning, tint, tint != null);
        if (copy == null) return null;
        var line = copy.GetComponentInChildren<LineRenderer>(true);
        if (line == null)
        {
            Object.Destroy(copy);
            return null;
        }

        copy.transform.SetParent(null, false);
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.widthMultiplier = 1f;
        line.startWidth = width;
        line.endWidth = width;
        line.alignment = LineAlignment.View; // r16: the prefab faces its own Z axis, edge-on (a hairline) from the top-down camera
        copy.SetActive(true);
        return line;
    }
}
