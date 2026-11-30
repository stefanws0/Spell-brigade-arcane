namespace SpellBrigadeArcane.Game;

using System;
using System.IO;
using BepInEx;
using UnityEngine;

/// <summary>
/// [Debug] GambleCaptures: screenshots of the first few slot machine pulls each session (at the pull, mid-spin, and as
/// each reel lands) in BepInEx/ArcaneCaptures/, so the look can be checked from the files. Off by default.
/// </summary>
internal static class GambleCapture
{
    private const int MaxPulls = 3;
    private static readonly float[] DuringAt = { 0.6f, 1.6f };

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

    public static void During(float elapsed)
    {
        if (!_active || _nextDuring >= DuringAt.Length || elapsed < DuringAt[_nextDuring]) return;
        Shot($"spin{DuringAt[_nextDuring]:0.0}s");
        _nextDuring++;
    }

    public static void Shot(string tag)
    {
        if (!_active) return;
        try
        {
            var dir = Path.Combine(Paths.BepInExRootPath, "ArcaneCaptures");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"gamble_{_stamp}_{_pulls}_{tag}.png");
            ScreenCapture.CaptureScreenshot(file);
            ModLog.Info($"GambleCapture: {file}");
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-capture", $"GambleCapture: can't save a screenshot ({ex.Message}).");
            _active = false;
        }
    }
}
