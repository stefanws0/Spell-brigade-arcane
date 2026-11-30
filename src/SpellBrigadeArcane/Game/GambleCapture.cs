namespace SpellBrigadeArcane.Game;

using System;
using System.Collections;
using System.IO;
using BepInEx;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// [Debug] GambleCaptures: screenshots of the first few slot machine pulls each session (at the pull, mid-spin, and as
/// each reel lands) in BepInEx/ArcaneCaptures/, so the look can be checked from the files. Off by default.
/// </summary>
internal static class GambleCapture
{
    private const int MaxPulls = 2;
    private const float Every = 0.2f; // a frame every 0.2 s through the whole spin

    private static int _pulls;
    private static bool _active;
    private static int _nextDuring;
    private static string _stamp = "";

    public static void StartPull()
    {
        _active = ModConfig.GambleCaptures.Value && _pulls < MaxPulls;
        if (!_active) return;
        _pulls++;
        _nextDuring = 0;
        _stamp = DateTime.Now.ToString("HHmmss");
        Shot("pull");
    }

    private static int _shopShots;

    /// <summary>One screenshot of the open shop with the lever (the first 2 shops of a session).</summary>
    public static void ShopShot()
    {
        if (!ModConfig.GambleCaptures.Value || _shopShots >= 2 || ArcaneRunner.Instance == null) return;
        _shopShots++;
        var dir = Path.Combine(Paths.BepInExRootPath, "ArcaneCaptures");
        var file = Path.Combine(dir, $"gamble_{DateTime.Now:HHmmss}_shop{_shopShots}.jpg");
        ArcaneRunner.Instance.StartCoroutine(Capture(dir, file).WrapToIl2Cpp());
    }

    public static void During(float elapsed)
    {
        if (!_active || elapsed < (_nextDuring + 1) * Every) return;
        _nextDuring++;
        Shot(FormattableString.Invariant($"spin{_nextDuring * Every:00.0}s"));
    }

    public static void Shot(string tag)
    {
        if (!_active || ArcaneRunner.Instance == null) return;
        var dir = Path.Combine(Paths.BepInExRootPath, "ArcaneCaptures");
        var file = Path.Combine(dir, $"gamble_{_stamp}_{_pulls}_{tag}.jpg");
        ArcaneRunner.Instance.StartCoroutine(Capture(dir, file).WrapToIl2Cpp());
    }

    /// <summary>
    /// The whole screen, UI included, read at the end of the frame into a texture and written as JPG. (The game's
    /// ScreenCapture.CaptureScreenshot(path) can't be called through this interop: its string argument fails.)
    /// </summary>
    private static IEnumerator Capture(string dir, string file)
    {
        yield return new WaitForEndOfFrame();
        Texture2D? tex = null;
        try
        {
            Directory.CreateDirectory(dir);
            tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(file, ImageConversion.EncodeToJPG(tex, 80));
            ModLog.Info($"GambleCapture: {file}");
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-capture", $"GambleCapture: can't save a screenshot ({ex.Message}).");
            _active = false;
        }
        finally
        {
            if (tex != null) Object.Destroy(tex);
        }
    }
}
