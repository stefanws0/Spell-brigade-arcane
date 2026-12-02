using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;

namespace SpellBrigadeArcane.Game;

/// <summary>
/// Self-test helper: writes the game's loaded effects (particle systems, line renderers, VFX graphs, materials and
/// textures whose names look like rings, beams, lightning, shockwaves, pulls or stone) to BepInEx/taskmaster-vfx.txt,
/// so Taskmaster can reuse the game's own art instead of drawing its own.
/// </summary>
internal static class VfxSurvey
{
    private static readonly string[] Words =
    {
        "ring", "circle", "shock", "wave", "pulse", "nova", "lightning", "chain", "beam", "bolt", "arc", "tether", "rope",
        "vortex", "pull", "suck", "swirl", "magic", "aura", "glow", "rune", "danger", "indicator", "telegraph", "marker",
        "stone", "rock", "petrif", "dust", "debris", "smash", "impact", "spark", "zap", "electric", "clap", "slam", "trail",
        "capture", "sacrifice", "altar", "collect", "hunt", "order", "push", "clean", "herd", "objective", "target", "zone",
    };

    public static string FilePath => System.IO.Path.Combine(Paths.BepInExRootPath, "taskmaster-vfx.txt");

    public static int Run()
    {
        var lines = new List<string>();
        var roots = new SortedDictionary<string, SortedSet<string>>();
        void Add(Transform t, string what)
        {
            var root = t.root;
            var key = (root.gameObject.scene.IsValid() ? "scene " : "prefab ") + root.name;
            if (!roots.TryGetValue(key, out var set)) roots[key] = set = new SortedSet<string>();
            if (set.Count < 16) set.Add(what);
        }

        foreach (var ps in Resources.FindObjectsOfTypeAll<ParticleSystem>())
        {
            if (ps == null) continue;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            Add(ps.transform, $"PS {Where(ps.transform)} {Mat(r == null ? null : r.sharedMaterial)} mode={(r == null ? "-" : r.renderMode.ToString())}");
        }

        foreach (var lr in Resources.FindObjectsOfTypeAll<LineRenderer>())
            if (lr != null) Add(lr.transform, $"LINE {Where(lr.transform)} {Mat(lr.sharedMaterial)} width={lr.widthMultiplier:0.##}");
        foreach (var tr in Resources.FindObjectsOfTypeAll<TrailRenderer>())
            if (tr != null) Add(tr.transform, $"TRAIL {Where(tr.transform)} {Mat(tr.sharedMaterial)}");
        foreach (var mr in Resources.FindObjectsOfTypeAll<MeshRenderer>())
        {
            if (mr == null) continue;
            var n = (mr.name + " " + mr.transform.root.name).ToLowerInvariant();
            if (!Words.Any(n.Contains)) continue;
            var mf = mr.GetComponent<MeshFilter>();
            Add(mr.transform, $"MESH {Where(mr.transform)} mesh={(mf == null || mf.sharedMesh == null ? "-" : mf.sharedMesh.name)} {Mat(mr.sharedMaterial)}");
        }

        var interesting = new List<string>();
        var rest = new List<string>();
        foreach (var kv in roots)
        {
            var line = kv.Key + ": " + string.Join(" | ", kv.Value);
            if (Words.Any(line.ToLowerInvariant().Contains)) interesting.Add(line); else rest.Add(line);
        }

        lines.Add($"== {roots.Count} effect roots, {interesting.Count} match the keywords");
        lines.AddRange(interesting);
        lines.Add("== materials matching keywords");
        foreach (var m in Resources.FindObjectsOfTypeAll<Material>().Where(m => m != null && Words.Any(m.name.ToLowerInvariant().Contains)).Select(m => Mat(m)).Distinct().OrderBy(s => s))
            lines.Add("  " + m);
        lines.Add("== textures matching keywords");
        foreach (var t in Resources.FindObjectsOfTypeAll<Texture2D>().Where(t => t != null && Words.Any(t.name.ToLowerInvariant().Contains)).Select(t => $"{t.name} {t.width}x{t.height}").Distinct().OrderBy(s => s))
            lines.Add("  " + t);
        lines.Add("== other effect roots");
        lines.AddRange(rest);
        File.WriteAllLines(FilePath, lines);
        ModLog.Info($"Taskmaster: VFX survey wrote {lines.Count} lines to {FilePath} ({interesting.Count} matching effect roots).");
        return interesting.Count;
    }

    private static string Where(Transform t)
    {
        var parts = new List<string>();
        for (var c = t; c != null && parts.Count < 4; c = c.parent) parts.Insert(0, c.name);
        return string.Join("/", parts);
    }

    private static string Mat(Material? m)
    {
        if (m == null) return "[no material]";
        var tex = !m.HasProperty("_MainTex") || m.mainTexture == null ? "-" : m.mainTexture.name;
        return $"[{m.name} / {(m.shader == null ? "-" : m.shader.name)} / tex {tex}]";
    }
}
