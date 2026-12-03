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

    public static void Play(string name, float volume = 1f, float pitch = 1f, float pan = 0f)
    {
        if (Volume <= 0f || volume <= 0f) return;
        try
        {
            CheckSystem();
            if (!TryGet(name, out var sound)) return;
            var result = RuntimeManager.CoreSystem.playSound(sound, Group(), true, out var channel);
            if (result != RESULT.OK)
            {
                Fail(name, "playSound " + result);
                return;
            }

            channel.setVolume(volume * Volume);
            if (Math.Abs(pitch - 1f) > 0.001f) channel.setPitch(pitch);
            if (Math.Abs(pan) > 0.001f) channel.setPan(Math.Clamp(pan, -1f, 1f));
            channel.setPaused(false);
            Played++;
        }
        catch (Exception ex)
        {
            Fail(name, ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static bool _busTried;
    private static FMOD.Studio.Bus _bus;
    private static bool _hasBus;
    private static ChannelGroup _group;
    private static bool _hasGroup;

    /// <summary>
    /// The game's own SFX (or UI) mixer bus, so the player's sound sliders and pause apply to the slot machine too;
    /// the master group (default) if the game has none we can find.
    /// </summary>
    /// <summary>Where the sounds go ("bus:/UI", or "master" when no bus or it is paused); the self-test logs it.</summary>
    public static string Route { get; private set; } = "master";

    private static ChannelGroup Group()
    {
        var group = BusGroup();
        // a paused or silenced bus (the game pauses gameplay sound while the shop is up) would swallow the slot
        if (_hasGroup && (_bus.getPaused(out var paused) == RESULT.OK && paused || group.getPaused(out var gp) == RESULT.OK && gp))
        {
            Route = "master (" + Path(_bus) + " is paused)";
            return default;
        }

        Route = _hasGroup ? Path(_bus) : "master";
        return _hasGroup ? group : default;
    }

    private static ChannelGroup BusGroup()
    {
        if (_hasGroup) return _group;
        try
        {
            if (!_busTried)
            {
                _busTried = true;
                FindBus();
            }

            if (!_hasBus) return default;
            _bus.lockChannelGroup(); // makes the bus's group exist even while nothing of the game plays on it
            if (_bus.getChannelGroup(out var group) == RESULT.OK && group.hasHandle())
            {
                _group = group;
                _hasGroup = true;
                return group;
            }
        }
        catch (Exception ex)
        {
            _hasBus = false;
            ModLog.WarnOnce("gamble-sound-bus", $"GambleSound: no game mixer bus ({ex.GetType().Name}: {ex.Message}); playing on the master group.");
        }

        return default;
    }

    private static void FindBus()
    {
        var paths = new List<string>();
        FMOD.Studio.Bus? ui = null, sfx = null;
        if (RuntimeManager.StudioSystem.getBankList(out var banks) != RESULT.OK || banks == null) return;
        foreach (var bank in banks)
        {
            if (bank.getBusList(out var buses) != RESULT.OK || buses == null) continue;
            foreach (var bus in buses)
            {
                if (bus.getPath(out var path) != RESULT.OK || string.IsNullOrEmpty(path)) continue;
                paths.Add(path);
                var lower = path.ToLowerInvariant();
                var leaf = lower.Substring(lower.LastIndexOf('/') + 1);
                if (ui == null && (leaf == "ui" || leaf.StartsWith("ui ", StringComparison.Ordinal) || leaf.Contains("menu"))) ui = bus;
                if (sfx == null && (leaf.Contains("sfx") || leaf.Contains("effects"))) sfx = bus;
            }
        }

        var chosen = ui ?? sfx;
        ModLog.Info($"GambleSound: game mixer buses: {string.Join(", ", paths)}; slot sounds on {(chosen != null ? Path(chosen.Value) : "the master group")}.");
        if (chosen == null) return;
        _bus = chosen.Value;
        _hasBus = true;
    }

    private static string Path(FMOD.Studio.Bus bus) => bus.getPath(out var p) == RESULT.OK ? p : "?";

    private static StorePanelSoundPlayer? _storePlayer;

    /// <summary>The game's own reroll sound from the shop panel (a sampled layer under the synthesised lever).</summary>
    public static void GameReroll()
    {
        try
        {
            // perf: one search, then the cached player (a pull happens during the run's level-up shop)
            if (_storePlayer == null || _storePlayer.WasCollected || !_storePlayer) _storePlayer = UnityEngine.Object.FindObjectOfType<StorePanelSoundPlayer>();
            var player = _storePlayer;
            if (player == null)
            {
                ModLog.WarnOnce("gamble-sound-reroll", "GambleSound: no StorePanelSoundPlayer; the lever plays without the game's reroll layer.");
                return;
            }

            player.PlayRerollSound();
            Played++;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-sound-reroll", $"GambleSound: the game's reroll sound failed ({ex.Message}).");
        }
    }

    /// <summary>Forget the bus (a new scene can reload the banks).</summary>
    public static void Reset()
    {
        if (_hasBus)
        {
            try
            {
                _bus.unlockChannelGroup();
            }
            catch
            {
                // the bank may be gone already
            }
        }

        _busTried = false;
        _hasBus = false;
        _hasGroup = false;
    }

    private static IntPtr _system;

    /// <summary>
    /// Sounds and the bus belong to one FMOD system: if the game re-creates it (an audio device or settings change), the
    /// cached handles are stale, so they are forgotten (not released: their system is gone) and made again.
    /// </summary>
    private static void CheckSystem()
    {
        var now = RuntimeManager.CoreSystem.handle;
        if (now == _system) return;
        if (_system != IntPtr.Zero) ModLog.Info("GambleSound: the game's FMOD system changed; reloading the slot sounds.");
        _system = now;
        Loaded.Clear();
        Missing.Clear();
        _busTried = false;
        _hasBus = false;
        _hasGroup = false;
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
