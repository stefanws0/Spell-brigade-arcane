namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using SpellBrigadeArcane.Core;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Co-op: a client tells the host which of its Arcane Row levels need the host to count (<see cref="CoopBonuses"/>).
/// The game runs every player's spells on every PC and only the host's copy really damages enemies, and objectives
/// run on the host, so without this a joining player's Long Shot, Minionmancer, Speed/Range and Taskmaster did
/// nothing real. One Netcode named message, client to host (the Trinkets / Coop Pause pattern); a host without the
/// mod never sees it. The host then
///  * scales that player's hits (LongShotHook, TierSevenHook read <see cref="TryGet"/>),
///  * adds that player's Speed and Range to its own copy of that player's spells,
///  * runs the Taskmaster upgrades when any player has them (Taskmaster reads <see cref="TaskmasterOwner"/>).
/// Alone nothing here does anything.
/// </summary>
internal static class CoopSync
{
    public const string MessageName = "SpellBrigadeArcane.Run";
    private const ulong ServerClientId = 0;
    private const float ResendEvery = 10f;
    private const float HostEvery = 0.5f;

    private sealed class Remote
    {
        public CoopBonuses Bonuses = CoopBonuses.None;
        public GameplayPlayerIdentity? Identity;
        public int IdentityId;
        public Vector3 Position;
        public bool HasPosition;
        public readonly HashSet<(SpellType, StatType)> SpellsDone = new();
    }

    private static CustomMessagingManager.HandleNamedMessageDelegate? _handler; // kept alive for IL2CPP
    private static IntPtr _registeredOn;
    private static readonly Dictionary<ulong, Remote> Remotes = new();
    private static string _lastSent = "";
    private static float _nextSend;
    private static float _nextHost;

    /// <summary>Host: at least one joined player has Long Shot / Minionmancer levels / Taskmaster.</summary>
    public static bool AnyLongShot { get; private set; }

    public static bool AnyMinion { get; private set; }

    public static bool AnyTaskmasterMastery { get; private set; }

    public static float MaxTaskmasterPercent { get; private set; }

    /// <summary>Host: a joined player's bonuses this mission.</summary>
    public static bool TryGet(ulong client, out CoopBonuses bonuses)
    {
        if (Remotes.TryGetValue(client, out var r))
        {
            bonuses = r.Bonuses;
            return true;
        }

        bonuses = CoopBonuses.None;
        return false;
    }

    /// <summary>Host: where that joined player's wizard stands now (false while it has no body).</summary>
    public static bool TryPosition(ulong client, out Vector3 position)
    {
        if (Remotes.TryGetValue(client, out var r) && r.HasPosition)
        {
            position = r.Position;
            return true;
        }

        position = default;
        return false;
    }

    /// <summary>Host: the first joined player with Taskmaster whose wizard has a body, or null.</summary>
    public static Vector3? TaskmasterOwnerPosition()
    {
        foreach (var r in Remotes.Values)
            if (r.Bonuses.HasTaskmaster && r.HasPosition) return r.Position;
        return null;
    }

    public static void Tick(float now)
    {
        NetworkManager? nm;
        try
        {
            nm = NetworkManager.Singleton;
        }
        catch
        {
            nm = null;
        }

        if (nm == null || !nm.IsListening || nm.CustomMessagingManager == null)
        {
            if (_registeredOn != IntPtr.Zero) Reset();
            return;
        }

        var cmm = nm.CustomMessagingManager;
        if (_registeredOn != cmm.Pointer)
        {
            Reset();
            _handler ??= DelegateSupport.ConvertDelegate<CustomMessagingManager.HandleNamedMessageDelegate>(
                new Action<ulong, FastBufferReader>(OnReceived));
            cmm.RegisterNamedMessageHandler(MessageName, _handler);
            _registeredOn = cmm.Pointer;
            ModLog.Info($"Co-op: Arcane Row sync listening ({(nm.IsServer ? "host" : "client")}, client id {nm.LocalClientId}).");
        }

        if (nm.IsServer) HostTick(now);
        else ClientTick(cmm, now);
    }

    // ---- client: say what this mission's levels are

    private static void ClientTick(CustomMessagingManager cmm, float now)
    {
        var mine = MissionBonuses.Identity == null ? CoopBonuses.None : MissionBonuses.ForCoop();
        var text = mine.Encode();
        if (text == _lastSent && now < _nextSend) return;
        if (text == _lastSent && !mine.Any) return; // nothing to keep alive
        var changed = text != _lastSent;
        _lastSent = text;
        _nextSend = now + ResendEvery;
        Send(cmm, ServerClientId, text);
        if (changed) ModLog.Info($"Co-op: told the host this mission's Arcane Row levels ({text}).");
    }

    // ---- host: keep the joined players' bonuses usable

    private static void HostTick(float now)
    {
        if (Remotes.Count == 0) return;

        // positions every frame (Long Shot measures from the wizard)
        foreach (var r in Remotes.Values)
        {
            r.HasPosition = false;
            try
            {
                var identity = r.Identity;
                if (identity == null || identity.WasCollected) continue;
                var body = identity.currentGameplayPlayer;
                if (body == null) continue;
                r.Position = body.transform.position;
                r.HasPosition = true;
            }
            catch
            {
                r.Identity = null;
            }
        }

        if (now < _nextHost) return;
        _nextHost = now + HostEvery;
        var found = Object.FindObjectsOfType(Il2CppType.Of<GameplayPlayerIdentity>());
        var byClient = new Dictionary<ulong, GameplayPlayerIdentity>();
        if (found != null)
        {
            foreach (var obj in found)
            {
                var identity = obj?.TryCast<GameplayPlayerIdentity>();
                if (identity != null && identity.stats != null) byClient[identity.OwnerClientId] = identity;
            }
        }

        foreach (var (client, r) in Remotes)
        {
            byClient.TryGetValue(client, out var identity);
            var id = identity == null ? 0 : identity.GetInstanceID();
            if (id != r.IdentityId)
            {
                r.IdentityId = id; // a new mission's wizard: its spells start without our bonuses again
                r.SpellsDone.Clear();
            }

            r.Identity = identity;
            if (identity != null) AddSpellBonuses(client, r, identity);
        }

        Summarise();
    }

    /// <summary>The joined player's Speed and Range on the host's copy of that player's spells (also spells added later).</summary>
    private static void AddSpellBonuses(ulong client, Remote r, GameplayPlayerIdentity identity)
    {
        if (r.Bonuses.SpellBonuses.Count == 0) return;
        var stats = identity.stats;
        var spells = stats == null ? null : stats.GetEquippedSpells();
        if (spells == null) return;
        for (var i = 0; i < spells.Count; i++)
        {
            var spell = spells[i];
            foreach (var b in r.Bonuses.SpellBonuses)
            {
                if (!PlayerAccess.TryStatType(b.Stat, out var type)) continue;
                if (!r.SpellsDone.Add((spell, type))) continue;
                var before = PlayerAccess.SpellValue(stats!, spell, type);
                var bonus = new StatBonus(b.Stat, b.Amount, b.IsPercent, BonusTarget.EverySpell, $"co-op player {client}");
                var added = PlayerAccess.AddSpellBonus(stats!, spell, type, bonus);
                if (added != null)
                    ModLog.Info(FormattableString.Invariant(
                        $"Co-op: player {client}'s {spell} {b.Stat} {before:0.###} -> {PlayerAccess.SpellValue(stats!, spell, type):0.###} on the host."));
            }
        }
    }

    private static void Summarise()
    {
        AnyLongShot = Remotes.Values.Any(r => r.Bonuses.LongShot);
        AnyMinion = Remotes.Values.Any(r => r.Bonuses.MinionPercent > 0f);
        AnyTaskmasterMastery = Remotes.Values.Any(r => r.Bonuses.TaskmasterMastery);
        MaxTaskmasterPercent = Remotes.Count == 0 ? 0f : Remotes.Values.Max(r => r.Bonuses.TaskmasterPercent);
    }

    private static void Reset()
    {
        _registeredOn = IntPtr.Zero;
        Remotes.Clear();
        _lastSent = "";
        _nextSend = 0f;
        Summarise();
    }

    private static void Send(CustomMessagingManager cmm, ulong to, string payload)
    {
        try
        {
            var writer = new FastBufferWriter(payload.Length * 2 + 64, Allocator.Temp, -1);
            try
            {
                writer.WriteValueSafe(payload, false);
                cmm.SendNamedMessage(MessageName, to, writer, NetworkDelivery.ReliableSequenced);
            }
            finally
            {
                writer.Dispose();
            }
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("coop-send", ex, Time.unscaledTime);
        }
    }

    private static void OnReceived(ulong sender, FastBufferReader reader)
    {
        try
        {
            reader.ReadValueSafe(out string payload, false);
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsServer || sender == nm.LocalClientId) return; // only the host listens
            var bonuses = CoopBonuses.Decode(payload);
            if (bonuses == null)
            {
                ModLog.WarnOnce("coop-payload", $"Co-op: ignored an Arcane Row message this version doesn't understand ('{payload}').");
                return;
            }

            if (!Remotes.TryGetValue(sender, out var r))
            {
                r = new Remote();
                Remotes[sender] = r;
            }

            if (r.Bonuses.Encode() != bonuses.Encode())
            {
                ModLog.Info($"Co-op: player {sender}'s Arcane Row levels this mission: {payload}.");
            }

            r.Bonuses = bonuses;
            Summarise();
            _nextHost = 0f;
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("coop-receive", ex, Time.unscaledTime);
        }
    }
}
