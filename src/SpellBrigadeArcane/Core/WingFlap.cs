namespace SpellBrigadeArcane.Core;

using System;
using System.Numerics;

/// <summary>
/// Flaps the wings of a one-piece bird model (wings spread along X, as Meshy makes them) by bending its vertices: every
/// vertex farther out than the shoulder turns around a hinge line along Z at the shoulder, fully past the shoulder plus
/// a blend zone and partly inside it, so the wing bends smoothly out of the body without tearing. Positive angles lift
/// both wings.
/// </summary>
public sealed class WingFlap
{
    /// <summary>The shoulder sits at this share of the half wingspan.</summary>
    public const float ShoulderShare = 0.33f;

    /// <summary>The bend fades in over this share of the half wingspan past the shoulder.</summary>
    public const float BlendShare = 0.18f;

    private readonly Vector3[] _vertices;
    private readonly Vector3[] _normals;

    public WingFlap(Vector3[] vertices, Vector3[] normals)
    {
        _vertices = vertices;
        _normals = normals.Length == vertices.Length ? normals : Array.Empty<Vector3>();
        var half = 0f;
        foreach (var v in vertices) half = MathF.Max(half, MathF.Abs(v.X));
        Shoulder = half * ShoulderShare;
        Blend = MathF.Max(half * BlendShare, 1e-4f);

        // The hinge height: where the wing meets the body.
        float sum = 0f;
        var count = 0;
        foreach (var v in vertices)
        {
            var ax = MathF.Abs(v.X);
            if (ax < Shoulder || ax > Shoulder + Blend) continue;
            sum += v.Y;
            count++;
        }

        HingeY = count > 0 ? sum / count : 0f;
    }

    public float Shoulder { get; }

    public float Blend { get; }

    public float HingeY { get; }

    /// <summary>How much of the bend a vertex at this X gets: 0 in the body, 1 out on the wing, smooth in between.</summary>
    public float Weight(float x)
    {
        var t = Math.Clamp((MathF.Abs(x) - Shoulder) / Blend, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>Writes the model bent by <paramref name="degrees"/> into the output arrays (normals only when the model has them).</summary>
    public void Apply(float degrees, Vector3[] vertices, Vector3[] normals)
    {
        var radians = degrees * MathF.PI / 180f;
        for (var i = 0; i < _vertices.Length; i++)
        {
            var v = _vertices[i];
            var w = Weight(v.X);
            if (w <= 0f)
            {
                vertices[i] = v;
                if (_normals.Length > 0) normals[i] = _normals[i];
                continue;
            }

            var side = v.X >= 0f ? 1f : -1f;
            var a = radians * w * side; // right wing turns counter-clockwise (up), left wing clockwise (up)
            var cos = MathF.Cos(a);
            var sin = MathF.Sin(a);
            var px = v.X - side * Shoulder;
            var py = v.Y - HingeY;
            vertices[i] = new Vector3(side * Shoulder + px * cos - py * sin, HingeY + px * sin + py * cos, v.Z);
            if (_normals.Length > 0)
            {
                var n = _normals[i];
                normals[i] = new Vector3(n.X * cos - n.Y * sin, n.X * sin + n.Y * cos, n.Z);
            }
        }
    }
}
