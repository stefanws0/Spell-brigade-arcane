namespace SpellBrigadeArcane.Core;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

/// <summary>
/// A triangle mesh read from a Wavefront .obj file (as Meshy exports it), ready for Unity: X is mirrored (OBJ is
/// right-handed, Unity left-handed) with the winding reversed to match, polygons are fanned into triangles, and every
/// distinct position/uv/normal corner becomes one vertex. The model is centred on its bounds and scaled so its largest
/// side is 1, so any export size works.
/// </summary>
public sealed class ObjModel
{
    private ObjModel(Vector3[] vertices, Vector2[] uvs, Vector3[] normals, int[] triangles, Vector3 size)
    {
        Vertices = vertices;
        Uvs = uvs;
        Normals = normals;
        Triangles = triangles;
        Size = size;
    }

    public Vector3[] Vertices { get; }

    public Vector2[] Uvs { get; }

    /// <summary>Empty when the file has no normals (the game layer then lets Unity compute them).</summary>
    public Vector3[] Normals { get; }

    public int[] Triangles { get; }

    /// <summary>The model's size after normalising (largest side 1).</summary>
    public Vector3 Size { get; }

    public static ObjModel Parse(string text)
    {
        var positions = new List<Vector3>();
        var uvs = new List<Vector2>();
        var normals = new List<Vector3>();
        var outVertices = new List<Vector3>();
        var outUvs = new List<Vector2>();
        var outNormals = new List<Vector3>();
        var triangles = new List<int>();
        var corners = new Dictionary<(int, int, int), int>();
        var face = new List<int>();
        var anyNormals = false;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            switch (parts[0])
            {
                case "v" when parts.Length >= 4:
                    positions.Add(new Vector3(-F(parts[1]), F(parts[2]), F(parts[3])));
                    break;
                case "vt" when parts.Length >= 3:
                    uvs.Add(new Vector2(F(parts[1]), F(parts[2])));
                    break;
                case "vn" when parts.Length >= 4:
                    normals.Add(new Vector3(-F(parts[1]), F(parts[2]), F(parts[3])));
                    break;
                case "f" when parts.Length >= 4:
                    face.Clear();
                    for (var i = 1; i < parts.Length; i++)
                    {
                        var ids = parts[i].Split('/');
                        var p = Index(ids, 0, positions.Count);
                        var t = Index(ids, 1, uvs.Count);
                        var n = Index(ids, 2, normals.Count);
                        if (p < 0) throw new FormatException($"Face corner '{parts[i]}' has no valid position.");
                        if (!corners.TryGetValue((p, t, n), out var vertex))
                        {
                            vertex = outVertices.Count;
                            corners[(p, t, n)] = vertex;
                            outVertices.Add(positions[p]);
                            outUvs.Add(t >= 0 ? uvs[t] : Vector2.Zero);
                            outNormals.Add(n >= 0 ? normals[n] : Vector3.Zero);
                            anyNormals |= n >= 0;
                        }

                        face.Add(vertex);
                    }

                    for (var i = 1; i + 1 < face.Count; i++)
                    {
                        // Reversed (0, i+1, i) because mirroring X flips the winding.
                        triangles.Add(face[0]);
                        triangles.Add(face[i + 1]);
                        triangles.Add(face[i]);
                    }

                    break;
            }
        }

        if (triangles.Count == 0) throw new FormatException("The .obj file has no faces.");
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var v in outVertices)
        {
            min = Vector3.Min(min, v);
            max = Vector3.Max(max, v);
        }

        var size = max - min;
        var largest = MathF.Max(size.X, MathF.Max(size.Y, size.Z));
        if (!(largest > 0f)) throw new FormatException("The .obj model has no size.");
        var centre = (min + max) / 2f;
        var vertices = outVertices.ToArray();
        for (var i = 0; i < vertices.Length; i++) vertices[i] = (vertices[i] - centre) / largest;
        return new ObjModel(vertices, outUvs.ToArray(), anyNormals ? outNormals.ToArray() : Array.Empty<Vector3>(), triangles.ToArray(), size / largest);
    }

    private static float F(string s) => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>OBJ indices are 1-based, or negative counting back from the end; -1 means "not given".</summary>
    private static int Index(string[] ids, int slot, int count)
    {
        if (ids.Length <= slot || ids[slot].Length == 0) return -1;
        var i = int.Parse(ids[slot], CultureInfo.InvariantCulture);
        var index = i > 0 ? i - 1 : count + i;
        return index >= 0 && index < count ? index : -1;
    }
}
