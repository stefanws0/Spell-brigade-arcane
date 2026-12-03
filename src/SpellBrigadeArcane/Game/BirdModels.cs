namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SpellBrigadeArcane.Core;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Loads the Collector bird's models from <c>plugins/SpellBrigadeArcane/birds/</c>: <c>bird-1.obj</c>, <c>bird-2.obj</c>
/// and <c>bird-3.obj</c> (one per look stage), each with a texture of the same name (<c>.png</c> or <c>.jpg</c>). A
/// missing stage uses the nearest lower one. The texture goes on a copy of the wizard's own material so the bird is lit
/// like the rest of the game. Meshes are read once per session and kept.
/// </summary>
internal static class BirdModels
{
    private const float ModelSize = 0.75f; // the model's largest side in the world at stage 1 (before StageScale)

    private static readonly Dictionary<int, Mesh?> Meshes = new();
    private static readonly Dictionary<int, Texture2D?> Textures = new();
    private static readonly Dictionary<int, Flapper> Flappers = new();
    private static Color _originalDark = Color.white;
    private static Material? _current; // the material of the bird made last (only one bird flies)

    /// <summary>Tints the current model bird (white = its own colours) and adds a glow, if its material supports one.</summary>
    public static void Tint(Color color, Color glow)
    {
        var m = _current;
        if (m == null) return;
        // perf: called every frame; skip when nothing visible changed, and use property ids (a string name is copied
        // onto the game's heap on every call)
        if (m.Pointer == _tintedPtr && Close(color, _tintedColor) && Close(glow, _tintedGlow)) return;
        if (m.Pointer != _tintedPtr) _emissionOn = false; // a new bird's material
        _tintedPtr = m.Pointer;
        _tintedColor = color;
        _tintedGlow = glow;
        if (_baseColorId == 0)
        {
            _baseColorId = Shader.PropertyToID("_BaseColor");
            _colorId = Shader.PropertyToID("_Color");
            _darkColorId = Shader.PropertyToID("_DarkColor");
            _emissionColorId = Shader.PropertyToID("_EmissionColor");
        }

        if (m.HasProperty(_baseColorId)) m.SetColor(_baseColorId, color);
        if (m.HasProperty(_colorId)) m.SetColor(_colorId, color);
        if (m.HasProperty(_darkColorId)) m.SetColor(_darkColorId, _originalDark * color); // the game's shader shades with this too
        if (m.HasProperty(_emissionColorId))
        {
            if (!_emissionOn) m.EnableKeyword("_EMISSION");
            _emissionOn = true;
            m.SetColor(_emissionColorId, glow);
        }
    }

    private static IntPtr _tintedPtr;
    private static Color _tintedColor, _tintedGlow;
    private static int _baseColorId, _colorId, _darkColorId, _emissionColorId;
    private static bool _emissionOn;

    private static bool Close(Color a, Color b) =>
        Math.Abs(a.r - b.r) < 0.004f && Math.Abs(a.g - b.g) < 0.004f && Math.Abs(a.b - b.b) < 0.004f && Math.Abs(a.a - b.a) < 0.004f;

    /// <summary>A model's wing bender plus reusable buffers, so a flap allocates nothing but Unity's own copy.</summary>
    private sealed class Flapper
    {
        public Flapper(Mesh mesh, WingFlap flap, int count, bool hasNormals)
        {
            Mesh = mesh;
            Flap = flap;
            Vertices = new System.Numerics.Vector3[count];
            Normals = hasNormals ? new System.Numerics.Vector3[count] : Array.Empty<System.Numerics.Vector3>();
            // perf: kept on the game's heap; a managed Vector3[] handed to Mesh.vertices was copied into a fresh game
            // array every frame (two of those per flap filled ~30 MB/s of the game's heap)
            UnityVertices = new Il2CppStructArray<Vector3>(count);
            UnityNormals = new Il2CppStructArray<Vector3>(hasNormals ? count : 0);
        }

        public Mesh Mesh { get; }
        public WingFlap Flap { get; }
        public System.Numerics.Vector3[] Vertices { get; }
        public System.Numerics.Vector3[] Normals { get; }
        public Il2CppStructArray<Vector3> UnityVertices { get; }
        public Il2CppStructArray<Vector3> UnityNormals { get; }
    }

    /// <summary>Bends the wings of a stage's model (the one <see cref="Make"/> returned) to an angle; positive lifts them.</summary>
    public static void Flap(int stage, float degrees)
    {
        if (!Flappers.TryGetValue(stage, out var f) || f.Mesh == null) return;
        f.Flap.Apply(degrees, f.Vertices, f.Normals);
        MemoryMarshal.Cast<System.Numerics.Vector3, Vector3>(f.Vertices).CopyTo(f.UnityVertices.AsSpan());
        f.Mesh.vertices = f.UnityVertices;
        if (f.Normals.Length > 0)
        {
            MemoryMarshal.Cast<System.Numerics.Vector3, Vector3>(f.Normals).CopyTo(f.UnityNormals.AsSpan());
            f.Mesh.normals = f.UnityNormals;
        }
    }

    private static string Folder => Path.Combine(Path.GetDirectoryName(typeof(BirdModels).Assembly.Location) ?? ".", "birds");

    /// <summary>The model for a stage under a new object, or null when no model file is there (or it can't be read).</summary>
    public static Transform? Make(int stage, Component? wizard, out int modelStage)
    {
        modelStage = 0;
        for (var s = stage; s >= 1; s--)
        {
            var mesh = LoadMesh(s);
            if (mesh == null) continue;
            var model = new GameObject($"ARC_BirdModel_{s}");
            model.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = model.AddComponent<MeshRenderer>();
            var material = MakeMaterial(wizard, LoadTexture(s));
            if (material != null) renderer.sharedMaterial = material;
            _current = material;
            if (material != null && material.HasProperty("_DarkColor")) _originalDark = material.GetColor("_DarkColor");
            model.transform.localScale = Vector3.one * ModelSize;
            modelStage = s;
            return model.transform;
        }

        return null;
    }

    private static Mesh? LoadMesh(int stage)
    {
        if (Meshes.TryGetValue(stage, out var cached)) return cached; // a missing or broken file is remembered as null

        Mesh? mesh = null;
        var path = Path.Combine(Folder, $"bird-{stage}.obj");
        if (File.Exists(path))
        {
            try
            {
                var obj = ObjModel.Parse(File.ReadAllText(path));
                mesh = new Mesh { name = $"ARC_Bird_{stage}" };
                if (obj.Vertices.Length > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                var vertices = new Vector3[obj.Vertices.Length];
                for (var i = 0; i < vertices.Length; i++) vertices[i] = new Vector3(obj.Vertices[i].X, obj.Vertices[i].Y, obj.Vertices[i].Z);
                var uvs = new Vector2[obj.Uvs.Length];
                for (var i = 0; i < uvs.Length; i++) uvs[i] = new Vector2(obj.Uvs[i].X, obj.Uvs[i].Y);
                mesh.vertices = vertices;
                mesh.uv = uvs;
                if (obj.Normals.Length == vertices.Length)
                {
                    var normals = new Vector3[obj.Normals.Length];
                    for (var i = 0; i < normals.Length; i++) normals[i] = new Vector3(obj.Normals[i].X, obj.Normals[i].Y, obj.Normals[i].Z);
                    mesh.normals = normals;
                }

                mesh.triangles = obj.Triangles;
                if (obj.Normals.Length != vertices.Length) mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                mesh.hideFlags = HideFlags.DontUnloadUnusedAsset; // survives the game's asset clean-up between stages
                mesh.MarkDynamic(); // its wings are bent every frame
                var hasNormals = obj.Normals.Length == obj.Vertices.Length;
                Flappers[stage] = new Flapper(mesh, new WingFlap(obj.Vertices, hasNormals ? obj.Normals : Array.Empty<System.Numerics.Vector3>()), obj.Vertices.Length, hasNormals);
                ModLog.Info($"BirdModels: loaded {Path.GetFileName(path)} ({vertices.Length} vertices, {obj.Triangles.Length / 3} triangles).");
            }
            catch (Exception ex)
            {
                mesh = null;
                ModLog.Warn($"BirdModels: could not read {path}: {ex.GetType().Name}: {ex.Message}. Using the orb-look bird.");
            }
        }

        Meshes[stage] = mesh;
        return mesh;
    }

    private static Texture2D? LoadTexture(int stage)
    {
        if (Textures.TryGetValue(stage, out var cached)) return cached;
        Texture2D? texture = null;
        foreach (var ext in new[] { ".png", ".jpg", ".jpeg" })
        {
            var path = Path.Combine(Folder, $"bird-{stage}{ext}");
            if (!File.Exists(path)) continue;
            try
            {
                texture = new Texture2D(2, 2) { name = $"ARC_BirdTexture_{stage}" };
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(path)))
                {
                    Object.Destroy(texture);
                    texture = null;
                    ModLog.Warn($"BirdModels: {path} is not an image the game can read.");
                }
                else
                {
                    texture.hideFlags = HideFlags.DontUnloadUnusedAsset;
                }
            }
            catch (Exception ex)
            {
                texture = null;
                ModLog.Warn($"BirdModels: could not read {path}: {ex.Message}");
            }

            break;
        }

        if (texture == null) ModLog.WarnOnce($"bird-texture-{stage}", $"BirdModels: no bird-{stage}.png or .jpg next to the model; the bird is untextured.");
        Textures[stage] = texture;
        return texture;
    }

    /// <summary>A copy of a textured material from the wizard (so the bird gets the game's lighting), with the bird's texture.</summary>
    internal static Material? MakeMaterial(Component? wizard, Texture2D? texture)
    {
        Material? source = null;
        if (wizard != null)
        {
            foreach (var renderer in wizard.GetComponentsInChildren<Renderer>(true))
            {
                var m = renderer != null ? renderer.sharedMaterial : null;
                if (m != null && (m.HasProperty("_BaseMap") || m.HasProperty("_MainTex")))
                {
                    source = m;
                    break;
                }
            }
        }

        if (source == null)
        {
            ModLog.WarnOnce("bird-no-material", "BirdModels: found no material on the wizard to copy; the bird uses Unity's default.");
            return null;
        }

        var material = new Material(source) { name = "ARC_BirdMaterial" };
        if (texture != null)
        {
            if (material.HasProperty("_BaseMap")) material.SetTexture("_BaseMap", texture);
            if (material.HasProperty("_MainTex")) material.SetTexture("_MainTex", texture);
        }

        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
        if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
        material.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return material;
    }
}
