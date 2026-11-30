namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FMOD;
using FMODUnity;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

/// <summary>
/// The slot machine's sounds (art/sound, synthesised by make_sounds.py, so there's nothing to license), played through
/// the game's own FMOD system as 2D one-shots on the master channel group:
/// - lever: ratchet, clunk, spring
/// - tick: one detent per face a reel passes
/// - stop: a reel latching
/// - up / down / dud / jackpot: the result stingers
/// Any failure is logged once and the shop keeps working silently.
/// </summary>
internal static class GambleSound
{
    private const string Prefix = "SpellBrigadeArcane.Sounds.";
    private static readonly Dictionary<string, Sound> Loaded = new();
    private static readonly HashSet<string> Missing = new();

    /// <summary>Sounds started / failed (the self-test checks these).</summary>
    public static int Played { get; private set; }
    public static int Failed { get; private set; }
    public static string LastError { get; private set; } = "";

    /// <summary>Overall volume of these sounds next to the game's (its own buses don't apply to them).</summary>
    public static float Volume => Math.Clamp(ModConfig.GambleVolume.Value, 0f, 1f);

    public static void Play(string name, float volume = 1f, float pitch = 1f)
    {
        if (Volume <= 0f || volume <= 0f) return;
        try
        {
            if (!TryGet(name, out var sound)) return;
            var result = RuntimeManager.CoreSystem.playSound(sound, default, true, out var channel);
            if (result != RESULT.OK)
            {
                Fail(name, "playSound " + result);
                return;
            }

            channel.setVolume(volume * Volume);
            if (Math.Abs(pitch - 1f) > 0.001f) channel.setPitch(pitch);
            channel.setPaused(false);
            Played++;
        }
        catch (Exception ex)
        {
            Fail(name, ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static bool TryGet(string name, out Sound sound)
    {
        if (Loaded.TryGetValue(name, out sound)) return true;
        if (Missing.Contains(name)) return false;
        using var stream = typeof(GambleSound).Assembly.GetManifestResourceStream(Prefix + "gamble_" + name + ".wav");
        if (stream == null)
        {
            Missing.Add(name);
            Fail(name, "not built in");
            return false;
        }

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var bytes = ms.ToArray();
        var info = new CREATESOUNDEXINFO { length = (uint)bytes.Length };
        try
        {
            info.cbsize = Marshal.SizeOf<CREATESOUNDEXINFO>();
        }
        catch
        {
            info.cbsize = 224; // FMOD 2.x, 64-bit
        }

        Il2CppStructArray<byte> data = bytes;
        var result = RuntimeManager.CoreSystem.createSound(data, MODE.OPENMEMORY | MODE.CREATESAMPLE | MODE.LOOP_OFF | MODE._2D, ref info, out sound);
        if (result != RESULT.OK)
        {
            Missing.Add(name);
            Fail(name, "createSound " + result);
            return false;
        }

        Loaded[name] = sound;
        ModLog.InfoOnce("gamble-sound-loaded", $"GambleSound: sounds load through FMOD (first: {name}, {bytes.Length} bytes).");
        return true;
    }

    private static void Fail(string name, string why)
    {
        Failed++;
        LastError = name + ": " + why;
        ModLog.WarnOnce("gamble-sound-" + name, $"GambleSound: can't play '{name}' ({why}); the slot machine stays silent there.");
    }
}
