namespace SpellBrigadeArcane.Game;

using System;
using SpellBrigadeArcane.Core;
using UnityEngine;

/// <summary>
/// Shrinks the Enchantments grid when its seventh column would run under the details text (narrow or small screens,
/// 16:10, 4:3). The game's own layout stays: we only scale the row container and keep its left edge in place.
/// Refits when the screen opens and whenever the window size changes.
/// </summary>
internal static class ShopFitter
{
    // r23: a managed Vector3[] is copied into the game and the corners never came back (every reading was 0);
    // an Il2Cpp array is the game's own memory, so GetWorldCorners fills it
    private static readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> Corners = new(4);

    private static IntPtr _container;
    private static Vector3 _baseScale;
    private static Vector2 _ourShift; // what we added to the container's anchoredPosition, so it can be taken off exactly
    private static int _width;
    private static int _height;
    private static float _fitAt = -1f;

    public static float LastScale { get; private set; } = 1f;

    /// <summary>Forget the container (a new Enchantments screen was built).</summary>
    public static void Reset()
    {
        _container = IntPtr.Zero;
        _fitAt = -1f;
        LastScale = 1f;
    }

    /// <summary>Call while the screen is open. Fits shortly after it opens (its slide-in animation done) and on window resizes.</summary>
    public static void Tick(UpgradeBuyerUI buyer, bool justOpened, float now)
    {
        // r23 fix: the size is remembered when the change is seen (it used to be only after fitting, so a first
        // look at any size pushed the fit back forever and it never ran)
        if (justOpened || Screen.width != _width || Screen.height != _height)
        {
            _width = Screen.width;
            _height = Screen.height;
            _fitAt = now + 0.4f;
        }

        if (_fitAt < 0f || now < _fitAt) return;
        _fitAt = -1f;
        try
        {
            Fit(buyer);
        }
        catch (Exception ex)
        {
            ModLog.Warn($"ShopFitter: could not fit the grid ({ex.GetType().Name}: {ex.Message})");
        }
    }

    private static void Fit(UpgradeBuyerUI buyer)
    {
        var tiers = buyer.tiers;
        if (tiers == null || tiers.Count == 0) return;
        var container = tiers[0].transform.parent;
        if (container == null) return;
        if (_container != container.Pointer)
        {
            _container = container.Pointer;
            _baseScale = container.localScale;
            _ourShift = Vector2.zero;
        }

        // Start from the game's layout every time, so fits never stack.
        // r25: restoring a saved localPosition put back the position of the size it was saved at (the layout is
        // anchored, so it moves with the window) and pushed the grid off the left edge; take off only our own shift
        var rect = container.TryCast<RectTransform>();
        container.localScale = _baseScale;
        if (rect != null) rect.anchoredPosition -= _ourShift;
        _ourShift = Vector2.zero;

        var left = float.MaxValue;
        var right = float.MinValue;
        var bottom = float.MaxValue;
        var top = float.MinValue;
        for (var i = 0; i < container.childCount; i++)
        {
            var child = container.GetChild(i).TryCast<RectTransform>();
            if (child == null || !child.gameObject.activeSelf) continue;
            child.GetWorldCorners(Corners);
            left = Math.Min(left, Corners[0].x);
            right = Math.Max(right, Corners[2].x);
            bottom = Math.Min(bottom, Corners[0].y);
            top = Math.Max(top, Corners[2].y);
        }

        var limit = Limit(buyer);
        if (left == float.MaxValue || limit == null) return;
        // both edges: the grid must start on screen and end left of the details text
        var edge = Screen.width * ShopFit.ScreenMargin;
        var (scale, newLeft) = ShopFit.Fit(left, right, limit.Value, edge);
        LastScale = scale;
        if (scale >= 0.999f && Math.Abs(newLeft - left) < 0.5f)
        {
            ModLog.Info($"ShopFitter: {Screen.width}x{Screen.height}, grid fits ({left:0}..{right:0}, text at {limit:0})");
            return;
        }

        var pivot = container.position;
        container.localScale = _baseScale * scale;
        // after scaling about the pivot, move so the left edge lands on newLeft and the vertical centre stays
        var scaledLeft = pivot.x + (left - pivot.x) * scale;
        var world = new Vector3(newLeft - scaledLeft, ShopFit.Shift((bottom + top) / 2f, pivot.y, scale), 0f);
        var parent = container.parent;
        var local = parent == null ? world : parent.InverseTransformVector(world);
        if (rect != null)
        {
            _ourShift = new Vector2(local.x, local.y);
            rect.anchoredPosition += _ourShift;
        }

        ModLog.Info($"ShopFitter: {Screen.width}x{Screen.height}, grid {left:0}..{right:0} didn't fit between {edge:0} and the text at {limit:0}; scaled to {scale:0.###}, left edge {left:0} -> {newLeft:0}");
    }

    /// <summary>Self-test: the grid's right edge and the details text's left edge as they are on screen now (pixels).</summary>
    public static (float Left, float Right, float Limit)? Probe(UpgradeBuyerUI buyer)
    {
        var tiers = buyer.tiers;
        if (tiers == null || tiers.Count == 0) return null;
        var container = tiers[0].transform.parent;
        var left = float.MaxValue;
        var right = float.MinValue;
        for (var i = 0; i < container.childCount; i++)
        {
            var child = container.GetChild(i).TryCast<RectTransform>();
            if (child == null || !child.gameObject.activeSelf) continue;
            child.GetWorldCorners(Corners);
            left = Math.Min(left, Corners[0].x);
            right = Math.Max(right, Corners[2].x);
        }

        var limit = Limit(buyer);
        return right == float.MinValue || limit == null ? null : (left, right, limit.Value);
    }

    /// <summary>The left edge of the details text (name, description, Refund All), in world space.</summary>
    private static float? Limit(UpgradeBuyerUI buyer)
    {
        float? limit = null;
        void Take(Component? c)
        {
            var rect = c == null ? null : c.transform.TryCast<RectTransform>();
            if (rect == null) return;
            rect.GetWorldCorners(Corners);
            limit = limit == null ? Corners[0].x : Math.Min(limit.Value, Corners[0].x);
        }

        var details = buyer.upgradeDetailsUI;
        if (details != null)
        {
            Take(details.nameText);
            Take(details.titleLevelText);
        }

        if (buyer.refundButton != null) Take(buyer.refundButton);
        return limit;
    }
}
