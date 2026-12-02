namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Taskmaster's visuals, on this PC only (co-op players without the mod see the game's own effects only): expanding
/// rings (circle pulse, altar lure, bites, zaps), lightning beams (fence) and copies of the game's own creature models
/// (crab kickers, treasure sniffer). Everything here is cosmetic: a failure is logged once and the effect skipped.
/// </summary>
internal static class TaskFx
{
    private const int RingPoints = 72;

    private static readonly List<RingFx> Rings = new();
    private static readonly List<BeamFx> Beams = new();
    private static Material? _material;
    private static int _made;

    /// <summary>Visual effects made so far (self-test).</summary>
    public static int Made => _made;

    /// <summary>Rings and beams alive right now (self-test).</summary>
    public static int Alive => Rings.Count + Beams.Count;

    public static readonly Color Gold = new(1f, 0.78f, 0.25f, 1f);
    public static readonly Color Violet = new(0.72f, 0.35f, 1f, 1f);
    public static readonly Color Blood = new(1f, 0.25f, 0.2f, 1f);
    public static readonly Color Green = new(0.45f, 1f, 0.4f, 1f);
    public static readonly Color Spark = new(0.55f, 0.9f, 1f, 1f);

    private static Material? Material()
    {
        if (_material != null) return _material;
        foreach (var name in new[] { "Sprites/Default", "UI/Default", "Universal Render Pipeline/Unlit" })
        {
            var shader = Shader.Find(name);
            if (shader == null) continue;
            _material = new Material(shader) { name = "TaskmasterFx", hideFlags = HideFlags.DontUnloadUnusedAsset };
            _material.renderQueue = 3100;
            ModLog.Info($"Taskmaster: effects use shader '{name}'.");
            return _material;
        }

        ModLog.WarnOnce("taskfx-shader", "Taskmaster: no unlit shader found; rings and beams are off.");
        return null;
    }

    private static LineRenderer? Line(string name, int points, float width, Color color, bool loop)
    {
        var material = Material();
        if (material == null) return null;
        var go = new GameObject(name);
        var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.useWorldSpace = true;
        line.loop = loop;
        line.positionCount = points;
        line.widthMultiplier = width;
        line.numCapVertices = 2;
        line.numCornerVertices = 2;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.startColor = color;
        line.endColor = color;
        _made++;
        return line;
    }

    /// <summary>A flat ring on the ground that grows from <paramref name="from"/> to <paramref name="to"/> and fades out.</summary>
    public static void Ring(Vector3 center, float from, float to, float seconds, Color color, float width = 0.35f)
    {
        try
        {
            var line = Line("TaskmasterRing", RingPoints, width, color, true);
            if (line == null) return;
            var ring = new RingFx(line, center + Vector3.up * 0.15f, from, to, seconds, color, Time.time);
            ring.Draw(0f);
            Rings.Add(ring);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("taskfx-ring", $"Taskmaster: a ring effect failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>A jagged lightning beam between two points; stays until <see cref="ClearBeams"/>.</summary>
    public static void Beam(Vector3 a, Vector3 b)
    {
        try
        {
            var game = GameVfx.LightningLine(null, 1.2f);
            // r17 review: one straight segment read as a laser; the bolt needs kinks (fewer, larger ones on the textured game line)
            var segments = game != null
                ? Math.Clamp((int)(Vector3.Distance(a, b) / 1.5f), 3, 16)
                : Math.Clamp((int)(Vector3.Distance(a, b) / 0.8f), 4, 40);
            var line = game;
            if (line != null) line.positionCount = segments + 1;
            else line = Line("TaskmasterFence", segments + 1, 0.22f, Spark, false);
            if (line == null) return;
            var beam = new BeamFx(line, a + Vector3.up * 1.2f, b + Vector3.up * 1.2f, segments, game != null);
            beam.Draw();
            Beams.Add(beam);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("taskfx-beam", $"Taskmaster: a beam effect failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    public static int BeamCount => Beams.Count;

    private static readonly List<(LineRenderer Line, Transform Target, Vector3 Anchor, float Start, float Seconds, Color Color)> Tethers = new();

    /// <summary>A glowing line from a moving thing to a fixed point that fades out (an enemy being dragged to the altar).</summary>
    public static void Tether(Transform target, Vector3 anchor, float seconds, Color color)
    {
        try
        {
            var game = GameVfx.LightningLine(color, 1.1f);
            var line = game ?? Line("TaskmasterTether", TetherPoints, 0.18f, color, false);
            if (line == null) return;
            line.positionCount = TetherPoints; // r18 review: a two-point tether was the old straight hairline
            Tethers.Add((line, target, anchor + Vector3.up * 0.6f, Time.time, Math.Max(0.1f, seconds), color));
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("taskfx-tether", $"Taskmaster: a tether effect failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    private const int TetherPoints = 7;
    private static readonly System.Random TetherRng = new();

    private static void UpdateTethers(float now)
    {
        for (var i = Tethers.Count - 1; i >= 0; i--)
        {
            var t = Tethers[i];
            var k = (now - t.Start) / t.Seconds;
            if (k >= 1f || t.Line == null || t.Target == null)
            {
                if (t.Line != null) Object.Destroy(t.Line.gameObject);
                Tethers.RemoveAt(i);
                continue;
            }

            var from = t.Target.position + Vector3.up * 0.6f;
            var last = TetherPoints - 1;
            for (var p = 0; p <= last; p++)
            {
                var q = Vector3.Lerp(from, t.Anchor, p / (float)last);
                if (p > 0 && p < last)
                    q += new Vector3((float)TetherRng.NextDouble() - 0.5f, ((float)TetherRng.NextDouble() - 0.5f) * 0.4f, (float)TetherRng.NextDouble() - 0.5f) * 0.7f;
                t.Line.SetPosition(p, q);
            }
            var c = t.Color;
            c.a = 1f - k * k;
            t.Line.startColor = c;
            c.a *= 0.3f;
            t.Line.endColor = c;
        }
    }

    /// <summary>A line the caller keeps and moves itself (markers that follow something); destroy its GameObject when done.</summary>
    public static LineRenderer? Persistent(string name, int points, float width, Color color, bool loop) => Line(name, points, width, color, loop);

    /// <summary>Draws a flat circle into a looped line from <see cref="Persistent"/>.</summary>
    public static void Circle(LineRenderer line, Vector3 center, float radius)
    {
        var n = line.positionCount;
        for (var i = 0; i < n; i++)
        {
            var a = i * Mathf.PI * 2f / n;
            line.SetPosition(i, center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
        }
    }

    public static void ClearBeams()
    {
        foreach (var beam in Beams) beam.Destroy();
        Beams.Clear();
    }

    /// <summary>Animates rings (grow + fade) and makes beams crackle. Every frame.</summary>
    public static void Update()
    {
        var now = Time.time;
        UpdateTethers(now);
        for (var i = Rings.Count - 1; i >= 0; i--)
        {
            var ring = Rings[i];
            var t = (now - ring.Start) / ring.Seconds;
            if (t >= 1f || ring.Line == null)
            {
                ring.Destroy();
                Rings.RemoveAt(i);
                continue;
            }

            ring.Draw(t);
        }

        for (var i = Beams.Count - 1; i >= 0; i--)
        {
            if (Beams[i].Line == null)
            {
                Beams.RemoveAt(i);
                continue;
            }

            if (Time.frameCount % 4 == 0) Beams[i].Draw();
        }
    }

    public static void ClearAll()
    {
        foreach (var ring in Rings) ring.Destroy();
        Rings.Clear();
        ClearBeams();
    }

    private static Material? _discMaterial;

    /// <summary>A flat opaque disc (no collider), for drawing into a camera that only sees its layer. Null on failure.</summary>
    public static GameObject? Disc(string name, float radius, Color color)
    {
        try
        {
            var shared = Material();
            if (shared == null) return null;
            if (_discMaterial == null)
            {
                _discMaterial = new Material(shared) { name = "TaskmasterDisc", hideFlags = HideFlags.DontUnloadUnusedAsset, color = color };
            }

            var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = name;
            var collider = disc.GetComponent<Collider>();
            if (collider != null) Object.Destroy(collider);
            disc.transform.localScale = new Vector3(radius * 2f, 0.02f, radius * 2f);
            var renderer = disc.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = _discMaterial;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            _made++;
            return disc;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("taskfx-disc", $"Taskmaster: a splash disc failed ({ex.GetType().Name}: {ex.Message}).");
            return null;
        }
    }

    /// <summary>
    /// A copy of a game creature's model (its <c>Enemy.visualsRoot</c>): renderers and animator only, no colliders,
    /// scripts or network parts, so it can't be hit and doesn't count as an enemy. Null if the creature isn't found.
    /// </summary>
    public static GameObject? Creature(EnemyType type, string name, float scale)
    {
        try
        {
            var spawner = EnemySpawner.Instance;
            var registry = spawner == null ? null : spawner.enemyPrefabRegistry;
            var prefab = registry == null ? null : registry.GetPrefab(type);
            var enemy = prefab == null ? null : prefab.GetComponent<Enemy>();
            var visuals = enemy == null ? null : enemy.visualsRoot;
            if (visuals == null)
            {
                ModLog.WarnOnce("taskfx-creature-" + type, $"Taskmaster: no {type} model found; that helper is invisible.");
                return null;
            }

            // copied under an inactive holder, so the model's own scripts never wake up (no Awake/OnEnable/OnDisable)
            var holder = new GameObject("TaskmasterHolder");
            holder.SetActive(false);
            var copy = Object.Instantiate(visuals.gameObject, holder.transform);
            copy.name = name;
            foreach (var collider in copy.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(collider);
            foreach (var behaviour in copy.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(behaviour);
            copy.transform.SetParent(null, false);
            Object.Destroy(holder);
            var size = visuals.lossyScale;
            if (size.x < 0.05f || size.y < 0.05f || size.z < 0.05f) size = Vector3.one; // a model that grows in when it spawns
            copy.transform.localScale = size * scale;
            copy.SetActive(true);
            var renderers = copy.GetComponentsInChildren<Renderer>(true);
            var shown = 0;
            foreach (var renderer in renderers)
            {
                if (renderer.enabled && renderer.gameObject.activeInHierarchy) shown++;
            }

            if (shown == 0)
            {
                // the game turns this model on when it spawns: switch its renderers on ourselves
                foreach (var renderer in renderers)
                {
                    renderer.enabled = true;
                    for (var t = renderer.transform; t != null && t != copy.transform; t = t.parent) t.gameObject.SetActive(true);
                }
            }

            var animator = copy.GetComponentInChildren<Animator>(true);
            if (animator != null) animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            ModLog.InfoOnce("taskfx-creature-info-" + type, FormattableString.Invariant(
                $"Taskmaster: {type} model copy: {renderers.Length} renderer(s), {shown} shown as copied, prefab scale {visuals.lossyScale.x:0.###}, used {copy.transform.localScale.x:0.###}, animator {(animator == null ? "none" : "yes")}."));
            _made++;
            return copy;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("taskfx-creature-" + type, $"Taskmaster: copying the {type} model failed ({ex.GetType().Name}: {ex.Message}); that helper is invisible.");
            return null;
        }
    }

    private sealed class RingFx
    {
        public RingFx(LineRenderer line, Vector3 center, float from, float to, float seconds, Color color, float start)
        {
            Line = line;
            Center = center;
            From = from;
            To = to;
            Seconds = Math.Max(0.05f, seconds);
            Color = color;
            Start = start;
        }

        public LineRenderer Line { get; }
        public Vector3 Center { get; }
        public float From { get; }
        public float To { get; }
        public float Seconds { get; }
        public Color Color { get; }
        public float Start { get; }

        public void Draw(float t)
        {
            var eased = 1f - (1f - t) * (1f - t);
            var radius = From + (To - From) * eased;
            for (var i = 0; i < RingPoints; i++)
            {
                var a = i * Mathf.PI * 2f / RingPoints;
                Line.SetPosition(i, Center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }

            var c = Color;
            c.a = Color.a * (1f - t);
            Line.startColor = c;
            Line.endColor = c;
        }

        public void Destroy()
        {
            if (Line != null) Object.Destroy(Line.gameObject);
        }
    }

    private sealed class BeamFx
    {
        private readonly Vector3 _a;
        private readonly Vector3 _b;
        private readonly int _segments;
        private readonly bool _game;
        private readonly System.Random _rng = new();

        public BeamFx(LineRenderer line, Vector3 a, Vector3 b, int segments, bool game = false)
        {
            Line = line;
            _a = a;
            _b = b;
            _segments = segments;
            _game = game;
        }

        public LineRenderer Line { get; }

        public void Draw()
        {
            for (var i = 0; i <= _segments; i++)
            {
                var p = Vector3.Lerp(_a, _b, i / (float)_segments);
                if (i > 0 && i < _segments)
                    p += new Vector3((float)_rng.NextDouble() - 0.5f, ((float)_rng.NextDouble() - 0.5f) * 0.6f, (float)_rng.NextDouble() - 0.5f) * (_game ? 0.9f : 0.55f);
                Line.SetPosition(i, p);
            }

            if (_game)
            {
                // the game's material keeps its own colour; only flicker the width
                Line.widthMultiplier = 0.8f + 0.3f * (float)_rng.NextDouble();
                return;
            }

            var flicker = 0.75f + 0.25f * (float)_rng.NextDouble();
            var c = Spark;
            c.a = flicker;
            Line.startColor = c;
            Line.endColor = c;
            Line.widthMultiplier = 0.16f + 0.1f * (float)_rng.NextDouble();
        }

        public void Destroy()
        {
            if (Line != null) Object.Destroy(Line.gameObject);
        }
    }
}
