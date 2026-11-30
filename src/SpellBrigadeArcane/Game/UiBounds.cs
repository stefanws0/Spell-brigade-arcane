namespace SpellBrigadeArcane.Game;

using UnityEngine;

/// <summary>
/// The box around everything visible under a UI object, in another object's local space. The game build strips
/// Unity's RectTransformUtility.CalculateRelativeRectTransformBounds ("Method unstripping failed"), so this does the
/// same from each active RectTransform's rect and TransformPoint. The mod's own ARC_ objects are left out.
/// </summary>
internal static class UiBounds
{
    public static Bounds Of(Transform space, Transform root)
    {
        var any = false;
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var rect in root.GetComponentsInChildren<RectTransform>(false))
        {
            if (rect == null || IsOurs(rect.transform, root)) continue;
            var r = rect.rect;
            if (r.width <= 0.5f || r.height <= 0.5f) continue;
            for (var i = 0; i < 4; i++)
            {
                var corner = new Vector3(i % 2 == 0 ? r.xMin : r.xMax, i < 2 ? r.yMin : r.yMax, 0f);
                var p = space.InverseTransformPoint(rect.transform.TransformPoint(corner));
                min = Vector2.Min(min, new Vector2(p.x, p.y));
                max = Vector2.Max(max, new Vector2(p.x, p.y));
                any = true;
            }
        }

        if (!any) return new Bounds(Vector3.zero, Vector3.zero);
        var centre = (min + max) / 2f;
        var size = max - min;
        return new Bounds(new Vector3(centre.x, centre.y, 0f), new Vector3(size.x, size.y, 0f));
    }

    private static bool IsOurs(Transform t, Transform root)
    {
        for (var x = t; x != null && x != root; x = x.parent)
            if (x.name.StartsWith("ARC_", System.StringComparison.Ordinal)) return true;
        return false;
    }
}
