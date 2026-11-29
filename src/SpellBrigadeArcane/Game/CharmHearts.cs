namespace SpellBrigadeArcane.Game;

using System;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Hearts over the charmed Hoarder, so it reads as charmed: the heart particles of the game's charmed lamas (copied from
/// the lama prefab), or floating heart glyphs when this game version has none to copy. This PC only.
/// </summary>
internal static class CharmHearts
{
    private static GameObject? _template;
    private static bool _searched;
    private static GameObject? _hearts; // the copied particles on the monkey
    private static readonly WorldLabel?[] Glyphs = new WorldLabel?[3];
    private static bool _glyphMode;

    public static void Show(Transform monkey, float time, float height)
    {
        if (monkey == null) return;
        if (_hearts == null && !_glyphMode) Attach(monkey, height);
        if (_hearts != null)
        {
            _hearts.transform.position = monkey.position + Vector3.up * height;
            return;
        }

        for (var i = 0; i < Glyphs.Length; i++)
        {
            Glyphs[i] ??= WorldLabel.Create("ARC_CharmHeart", new Color(1f, 0.35f, 0.6f));
            var a = time * 1.2f + i * 2.094f;
            var rise = (time * 0.6f + i / 3f) % 1f;
            Glyphs[i]?.Show(monkey.position + new Vector3(Mathf.Cos(a) * 0.6f, height + rise * 0.8f, Mathf.Sin(a) * 0.6f), "♥");
        }
    }

    public static void Hide()
    {
        if (_hearts != null) Object.Destroy(_hearts);
        _hearts = null;
        _glyphMode = false;
        for (var i = 0; i < Glyphs.Length; i++)
        {
            Glyphs[i]?.Destroy();
            Glyphs[i] = null;
        }
    }

    private static void Attach(Transform monkey, float height)
    {
        var template = FindTemplate();
        if (template == null)
        {
            _glyphMode = true;
            return;
        }

        try
        {
            _hearts = Object.Instantiate(template);
            _hearts.name = "ARC_CharmHearts";
            _hearts.SetActive(true);
            _hearts.transform.position = monkey.position + Vector3.up * height;
            foreach (var ps in _hearts.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps == null) continue;
                ps.gameObject.SetActive(true);
                var main = ps.main;
                main.loop = true;
                ps.Play(true);
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn($"CharmHearts: could not copy the lama hearts: {ex.GetType().Name}: {ex.Message}");
            if (_hearts != null) Object.Destroy(_hearts);
            _hearts = null;
            _glyphMode = true;
        }
    }

    /// <summary>The heart particle object of the lama prefab (the herding objective's charmed lamas).</summary>
    private static GameObject? FindTemplate()
    {
        if (_template != null) return _template;
        if (_searched) return null;
        _searched = true;
        try
        {
            var prefabs = NetworkManager.Singleton?.NetworkConfig?.Prefabs?.m_Prefabs;
            var seen = new System.Collections.Generic.List<string>();
            for (var i = 0; prefabs != null && i < prefabs.Count; i++)
            {
                var go = prefabs[i]?.Prefab;
                if (go == null || go.GetComponentInChildren<HerdingTargetAnimationPlayer>(true) == null) continue;
                foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (ps == null) continue;
                    var name = ps.gameObject.name;
                    seen.Add(name);
                    var lower = name.ToLowerInvariant();
                    if (!lower.Contains("heart") && !lower.Contains("love")) continue;
                    _template = ps.gameObject;
                    ModLog.Info($"CharmHearts: using the lama's '{name}' hearts from '{go.name}'.");
                    return _template;
                }
            }

            ModLog.Info($"CharmHearts: no heart particles found on the lama (particles seen: {string.Join(", ", seen)}); using heart glyphs.");
        }
        catch (Exception ex)
        {
            ModLog.Warn($"CharmHearts: could not read the game's prefabs: {ex.GetType().Name}: {ex.Message}; using heart glyphs.");
        }

        return null;
    }
}
