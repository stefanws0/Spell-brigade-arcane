namespace SpellBrigadeArcane.Game;

using UnityEngine;

/// <summary>
/// The box around everything visible under a UI object, in another object's local space. The game build strips
/// Unity's RectTransformUtility.CalculateRelativeRectTransformBounds ("Method unstripping failed"), so this does the
/// same from each active RectTransform's rect and TransformPoint. Only drawn images and texts count; the mod's own ARC_ objects and tooltips are left out.
/// </summary>
internal static class UiBounds
{
    public static UiBox Of(Transform space, Transform root)
    {
        var any = false;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var rect in root.GetComponentsInChildren<RectTransform>(false))
        {
            if (rect == null || IsOurs(rect.transform, root)) continue;
            // only what is drawn: an enabled, visible image or text (layout boxes and hidden panels can be far bigger)
            var graphic = rect.GetComponent<UnityEngine.UI.Graphic>();
            if (graphic == null || !graphic.enabled || graphic.color.a < 0.05f) continue;
            var r = rect.rect;
            float w = r.width, h = r.height; // (only width/height: the build may strip other Rect members)
            if (w <= 0.5f || h <= 0.5f) continue;
            var pivot = rect.pivot;
            var x0 = -pivot.x * w;
            var y0 = -pivot.y * h;
            for (var i = 0; i < 4; i++)
            {
                var corner = new Vector3(i % 2 == 0 ? x0 : x0 + w, i < 2 ? y0 : y0 + h, 0f);
                var p = space.InverseTransformPoint(rect.transform.TransformPoint(corner));
                minX = System.Math.Min(minX, p.x);
                minY = System.Math.Min(minY, p.y);
                maxX = System.Math.Max(maxX, p.x);
                maxY = System.Math.Max(maxY, p.y);
                any = true;
            }
        }

        return any ? new UiBox(minX, minY, maxX, maxY) : default;
    }

    private static bool IsOurs(Transform t, Transform root)
    {
        for (var x = t; x != null && x != root; x = x.parent)
            if (x.name.StartsWith("ARC_", System.StringComparison.Ordinal) ||
                x.name.IndexOf("tooltip", System.StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }
}

/// <summary>A plain box (no Unity struct methods, which this game build may strip).</summary>
internal readonly struct UiBox
{
    public UiBox(float minX, float minY, float maxX, float maxY)
    {
        MinX = minX;
        MinY = minY;
        MaxX = maxX;
        MaxY = maxY;
    }

    public float MinX { get; }
    public float MinY { get; }
    public float MaxX { get; }
    public float MaxY { get; }
    public float Width => MaxX - MinX;
    public float Height => MaxY - MinY;
    public float CentreX => (MinX + MaxX) / 2f;
    public float CentreY => (MinY + MaxY) / 2f;
}
