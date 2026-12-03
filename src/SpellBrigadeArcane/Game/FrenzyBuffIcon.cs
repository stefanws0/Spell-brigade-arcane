namespace SpellBrigadeArcane.Game;

using System;
using System.Reflection;
using Il2CppInterop.Runtime;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// The golden frenzy's buff icon with a timer, above the health bar. With the Trinkets mod (0.1.39+) it goes into the
/// Trinkets buff row through <c>SpellBrigadeTrinkets.TrinketsBuffApi</c> (same ring, counter and end blink as the
/// trinket buffs, never overlapping them); without it Arcane draws the same kind of icon itself.
/// </summary>
internal static class FrenzyBuffIcon
{
    private const string Key = "arcane-golden-frenzy";
    private static bool _apiLooked;
    private static MethodInfo? _show, _hide;

    // own icon (no Trinkets)
    private static GameObject? _root;
    private static Image? _ring;
    private static TMP_Text? _seconds;
    private static float _total = 1f;
    private static Sprite? _ringSprite;

    /// <summary>Self-test: where the icon went ("trinkets", "own" or "none").</summary>
    public static string ShownBy { get; private set; } = "none";

    public static void Show(float seconds, Color color)
    {
        var icon = IconSprites.Named("frenzy_buff.png");
        if (icon == null) return;
        if (TryTrinkets(icon, color, seconds))
        {
            ShownBy = "trinkets";
            return;
        }

        try
        {
            if (_root == null && !Build(icon, color)) return;
            _total = Math.Max(0.1f, seconds);
            _root!.SetActive(true);
            ShownBy = "own";
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("frenzy-icon", $"Taskmaster: the frenzy buff icon could not be drawn ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    /// <summary>Every frame while the frenzy runs (own icon only; Trinkets runs its own timer).</summary>
    public static void Tick(float left)
    {
        if (ShownBy != "own" || _root == null) return;
        if (_ring != null) _ring.fillAmount = Mathf.Clamp01(left / _total);
        if (_seconds != null)
        {
            var text = Mathf.CeilToInt(Math.Max(0f, left)).ToString();
            if (_seconds.text != text) _seconds.text = text;
        }

        // the last 2 s it blinks, like the trinket buffs
        var on = left > 2f || Mathf.Repeat(left * 4f, 1f) > 0.35f;
        if (_root.activeSelf != on) _root.SetActive(on);
    }

    public static void Hide()
    {
        if (ShownBy == "trinkets")
        {
            try
            {
                _hide?.Invoke(null, new object[] { Key });
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("frenzy-icon-hide", $"Taskmaster: hiding the frenzy icon in the Trinkets row failed ({ex.Message}).");
            }
        }

        if (_root != null) _root.SetActive(false);
        ShownBy = "none";
    }

    private static bool TryTrinkets(Sprite icon, Color color, float seconds)
    {
        if (!_apiLooked)
        {
            _apiLooked = true;
            try
            {
                var type = Type.GetType("SpellBrigadeTrinkets.TrinketsBuffApi, SpellBrigadeTrinkets");
                _show = type?.GetMethod("ShowBuff", BindingFlags.Public | BindingFlags.Static);
                _hide = type?.GetMethod("HideBuff", BindingFlags.Public | BindingFlags.Static);
                ModLog.Info(_show != null
                    ? "Taskmaster: the frenzy buff icon goes into the Trinkets buff row."
                    : "Taskmaster: no Trinkets buff row (Trinkets 0.1.39+ not installed); the frenzy draws its own buff icon.");
            }
            catch (Exception ex)
            {
                ModLog.WarnOnce("frenzy-trinkets-api", $"Taskmaster: looking for the Trinkets buff row failed ({ex.Message}).");
            }
        }

        if (_show == null) return false;
        try
        {
            return _show.Invoke(null, new object[] { Key, icon, color, seconds }) is true;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("frenzy-trinkets-show", $"Taskmaster: the Trinkets buff row refused the frenzy icon ({ex.Message}); drawing our own.");
            _show = null;
            return false;
        }
    }

    /// <summary>Icon, timer ring and seconds counter, just above the left end of the game's health bar.</summary>
    private static bool Build(Sprite icon, Color color)
    {
        var display = Object.FindObjectOfType(Il2CppType.Of<PlayerHealthDisplay>())?.TryCast<PlayerHealthDisplay>();
        var bar = display == null || display.bar == null ? null : display.bar.transform.TryCast<RectTransform>();
        if (bar == null) return false;
        var size = Mathf.Max(bar.rect.height * 1.6f, 40f);

        _root = Child("ARC_FrenzyBuff", bar);
        var rootRect = _root.GetComponent<RectTransform>();
        rootRect.anchorMin = rootRect.anchorMax = new Vector2(0f, 1f);
        rootRect.pivot = new Vector2(0f, 0f);
        rootRect.anchoredPosition = new Vector2(size * 0.1f, size * 0.25f);
        rootRect.sizeDelta = new Vector2(size, size);

        var back = Child("Back", rootRect).AddComponent<Image>();
        back.sprite = RingSprite();
        back.color = new Color(0f, 0f, 0f, 0.55f);
        back.raycastTarget = false;
        Stretch(back.rectTransform, 0f);

        _ring = Child("Ring", rootRect).AddComponent<Image>();
        _ring.sprite = RingSprite();
        _ring.type = Image.Type.Filled;
        _ring.fillMethod = Image.FillMethod.Radial360;
        _ring.fillOrigin = (int)Image.Origin360.Top;
        _ring.fillClockwise = false;
        _ring.color = color;
        _ring.raycastTarget = false;
        Stretch(_ring.rectTransform, 0f);

        var glyph = Child("Icon", rootRect).AddComponent<Image>();
        glyph.sprite = icon;
        glyph.color = Color.Lerp(color, Color.white, 0.3f);
        glyph.raycastTarget = false;
        Stretch(glyph.rectTransform, size * 0.2f);

        var font = display!.text == null ? null : display.text.font;
        if (font != null)
        {
            var label = Child("Seconds", rootRect).AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.fontSize = size * 0.38f;
            label.alignment = TextAlignmentOptions.BottomRight;
            label.color = Color.white;
            label.outlineWidth = 0.25f;
            label.raycastTarget = false;
            Stretch(label.rectTransform, -size * 0.08f);
            _seconds = label;
        }

        ModLog.Info(FormattableString.Invariant($"Taskmaster: frenzy buff icon built above the health bar ({size:0} px)."));
        return true;
    }

    private static GameObject Child(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.AddComponent<RectTransform>();
        go.transform.SetParent(parent, false);
        go.layer = parent.gameObject.layer;
        return go;
    }

    private static void Stretch(RectTransform rect, float inset)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);
    }

    /// <summary>A soft-edged ring (drawn once), the timer's track and fill.</summary>
    private static Sprite RingSprite()
    {
        if (_ringSprite != null) return _ringSprite;
        const int n = 128;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "ARC_FrenzyRing", wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        var pixels = new Color32[n * n];
        for (var y = 0; y < n; y++)
        for (var x = 0; x < n; x++)
        {
            var dx = x + 0.5f - n / 2f;
            var dy = y + 0.5f - n / 2f;
            var r = Mathf.Sqrt(dx * dx + dy * dy) / (n / 2f);
            // full disc for the dark back, bright band at the rim for the timer
            var disc = Mathf.Clamp01((1f - r) * n / 2f);
            var band = Mathf.Clamp01(1f - Mathf.Abs(r - 0.9f) / 0.09f);
            var a = Math.Max(band, disc * 0.35f);
            pixels[y * n + x] = new Color32(255, 255, 255, (byte)(a * 255));
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        _ringSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        _ringSprite.hideFlags = HideFlags.HideAndDontSave;
        return _ringSprite;
    }
}
