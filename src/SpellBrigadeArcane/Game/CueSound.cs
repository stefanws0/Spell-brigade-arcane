namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

/// <summary>
/// The Collector's and Taskmaster's big moments make sound: each cue is one of the game's own FMOD events, played once
/// at the spot, at most one of a kind per 0.15 s. A cue that fails once stays silent; nothing here can break the mod.
/// </summary>
internal static class CueSound
{
    public const string Frenzy = "event:/Environment/SFX_MagicCircle_Charge_Complete";
    public const string BirdDive = "event:/Enemies/Boss_Toad/SFX_Toad_Dive_Swoosh";
    public const string BirdMark = "event:/Augmentations/SFX_Spell_Critical_Mastery";
    public const string CrabKick = "event:/Objectives/Push/SFX_Objective_Push_Impact";
    public const string CirclePulse = "event:/Environment/SFX_MagicCircle_Damage";
    public const string AltarLure = "event:/Enemies/Boss_Toad/SFX_Toad_Pull_Attack";
    public const string MushroomCharm = "event:/Objectives/Collect/SFX_Objective_Collect_Show";

    private static readonly Dictionary<string, float> Last = new();
    private static readonly HashSet<string> Bad = new();
    private static readonly Dictionary<string, int> Counts = new();

    /// <summary>Self-test: how often a cue was played this session.</summary>
    public static int Played(string path) => Counts.TryGetValue(path, out var n) ? n : 0;

    public static void Play(string path, Vector3 at, float volume = 1f)
    {
        volume *= Math.Clamp(ModConfig.CueVolume.Value, 0f, 1f);
        if (volume <= 0f || Bad.Contains(path)) return;
        if (float.IsNaN(at.x) || float.IsNaN(at.y) || float.IsNaN(at.z)) return;
        var now = Time.unscaledTime;
        if (Last.TryGetValue(path, out var last) && now - last < 0.15f && now >= last) return;
        Last[path] = now;
        try
        {
            Core(path, at, Math.Clamp(volume, 0f, 1f));
            Counts[path] = Played(path) + 1;
        }
        catch (Exception ex)
        {
            Bad.Add(path);
            ModLog.Warn($"Sound '{path}' could not be played ({ex.Message}); it stays silent.");
        }
    }

    // separate method: a missing FMOD interop type surfaces as an exception inside the try above
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Core(string path, Vector3 at, float volume)
    {
        if (!FMODUnity.RuntimeManager.IsInitialized) return;
        FMODUnity.RuntimeManager.StudioSystem.getEvent(path, out var description);
        description.isOneshot(out var oneShot);
        if (!oneShot) throw new InvalidOperationException("it is a looping sound");
        var inst = FMODUnity.RuntimeManager.CreateInstance(path);
        inst.set3DAttributes(FMODUnity.RuntimeUtils.To3DAttributes(at));
        inst.setVolume(volume);
        inst.start();
        inst.release();
    }
}
