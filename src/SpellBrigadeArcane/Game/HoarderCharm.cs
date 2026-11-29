namespace SpellBrigadeArcane.Game;

using System;
using System.Reflection;
using HarmonyLib;
using SpellBrigadeArcane.Core;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The Collector's Mastery, Hoarder Charm: when the owner's hit would take a Hoarder (the orb thief) below 30% Health,
/// it is corrupted with the game's own Dark charm (<c>HealthContainer.InstantlyCorruptRpc</c>) instead of dying. One
/// charmed Hoarder per player per stage. An altar marks the spot; while the Hoarder is charmed it keeps gathering orbs,
/// and when the owner stands at the altar its stash drops there with 20% extra. The game ends a charm after a while
/// and kills the enemy, so the charm is renewed every few seconds.
/// Steering the Hoarder and cashing in need the host (the game runs enemies there); a client still charms it.
/// </summary>
internal static class HoarderCharm
{
    private const float RenewSeconds = 4f;
    private const float AltarReach = 3f;
    private const float CashInCooldown = 2f;
    private const float CorruptionAmountFactor = 3f; // × max Health: comfortably past the game's threshold

    private static bool _installTried;
    private static bool _installed;
    private static bool _active;
    private static ulong _localClientId;
    private static int _stageId;
    private static Hoarder? _charmed;
    private static EnemyHealthContainer? _charmedHealth;
    private static Vector3 _altar;
    private static GameObject? _altarMarker;
    private static float _nextRenew;
    private static float _nextCashIn;
    private static bool _hostWarned;
    private static bool _usedThisStage;
    private static int _errors;
    private static float _lastDropped = -1f;

    public static void Update(float now)
    {
        var identity = MissionBonuses.Identity;
        _active = MissionBonuses.HoarderCharmActive && identity != null;
        if (!_active)
        {
            Reset();
            return;
        }

        if (!_installTried) Install();
        if (!_installed) return;

        var id = identity!.GetInstanceID();
        if (id != _stageId)
        {
            Reset();
            _stageId = id; // a new identity each stage: one charm per stage
            _usedThisStage = false;
        }

        _localClientId = identity.OwnerClientId;
        if (_charmed == null || _charmedHealth == null)
        {
            if (_altarMarker != null) RemoveAltar(); // the charmed Hoarder died: its stash dropped where it fell
            return;
        }

        if (now >= _nextRenew)
        {
            _nextRenew = now + RenewSeconds;
            Corrupt(_charmedHealth, null);
        }

        if (!_charmed.IsServer)
        {
            if (!_hostWarned)
            {
                _hostWarned = true;
                ModLog.Info("HoarderCharm: you are not the host, so the charmed Hoarder fights for you but can't be steered or cashed in at the altar.");
            }

            return;
        }

        SteerToOrbs(_charmed);
        var body = identity.currentGameplayPlayer;
        if (body != null && now >= _nextCashIn && Vector3.Distance(body.transform.position, _altar) <= AltarReach) CashIn(_charmed, now);
    }

    /// <summary>Keeps the charmed Hoarder hunting orbs instead of the corrupted enemies' usual "attack other enemies".</summary>
    private static void SteerToOrbs(Hoarder hoarder)
    {
        var navigator = hoarder.GetNavigator();
        if (navigator == null || navigator.closestExperienceOrbTargeter == null) return;
        navigator.activeTargeter = navigator.closestExperienceOrbTargeter;
    }

    /// <summary>The Hoarder brings its stash to the altar and drops it there, with the altar bonus.</summary>
    private static void CashIn(Hoarder hoarder, float now)
    {
        var stash = hoarder.gatheredExperience;
        if (stash == null || !(stash.Value > 0f)) return;
        _nextCashIn = now + CashInCooldown;
        var before = stash.Value;
        if (_lastDropped > 0f && Math.Abs(before - _lastDropped) < 0.01f)
        {
            // The game didn't empty the stash after the last drop: never pay the same stash twice.
            ModLog.WarnOnce("altar-stash-kept", "HoarderCharm: the Hoarder kept its stash after dropping it; cash-in stopped to avoid double XP.");
            return;
        }

        var navigator = hoarder.GetNavigator();
        var agent = navigator != null ? navigator.agent : null;
        if (agent != null && agent.isOnNavMesh) agent.Warp(_altar);
        else hoarder.transform.position = _altar;
        stash.Value = CollectorRules.OrbValue(before, CollectorRules.AltarBonus * 100f);
        _lastDropped = stash.Value;
        hoarder.DropGatheredExperienceRpc();
        ModLog.Info(FormattableString.Invariant($"HoarderCharm: cashed in {before:0.#} XP at the altar as {stash.Value:0.#}."));
    }

    private static void Install()
    {
        _installTried = true;
        const string label = "EnemyHealthContainer.TakeDamage(float, DamageInfo, bool) [Hoarder Charm]";
        try
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var method = typeof(EnemyHealthContainer).GetMethod(nameof(EnemyHealthContainer.TakeDamage), flags, null,
                new[] { typeof(float), typeof(DamageInfo), typeof(bool) }, null);
            if (method == null)
            {
                ModLog.Warn($"HoarderCharm: {label} not found in this game version; Hoarder Charm is off.");
                return;
            }

            if (!NativeCode.CanPatch(method, label, out var why))
            {
                ModLog.Warn($"HoarderCharm: not patching {label}: {why}. Hoarder Charm is off.");
                return;
            }

            ModLog.Step($"HoarderCharm: patching {label} ({why})");
            Plugin.Harmony.Patch(method, prefix: new HarmonyMethod(AccessTools.Method(typeof(HoarderCharm), nameof(Prefix))));
            _installed = true;
            ModLog.Info($"HoarderCharm: installed on {label}.");
        }
        catch (Exception ex)
        {
            ModLog.Warn($"HoarderCharm: could not patch {label}: {ex.GetType().Name}: {ex.Message}. Hoarder Charm is off.");
        }
    }

    /// <summary>Before every enemy TakeDamage on this PC: charms a Hoarder the owner is about to take below 30%. Never throws.</summary>
    private static void Prefix(EnemyHealthContainer __instance, ref float amount, DamageInfo damageInfo)
    {
        if (!_active || _usedThisStage || __instance == null || damageInfo == null) return;
        try
        {
            var fromPlayer = damageInfo.TryCast<PlayerDamageInfo>();
            if (fromPlayer == null || fromPlayer.OwnerClientId != _localClientId) return;
            var hoarder = __instance.GetComponent<Hoarder>();
            if (hoarder == null) return;
            var dark = __instance.darkEffectHandler;
            if (dark != null && dark.IsCorrupted()) return;

            var max = __instance.MaxHealth;
            var current = __instance.CurrentHealth;
            if (!(max > 0f) || !(current > 0f)) return;
            if ((current - amount) / max > CollectorRules.CharmHealthFraction) return;

            if (current - amount < 1f) amount = Math.Max(0f, current - 1f); // the charming hit never kills it
            Corrupt(__instance, damageInfo.TryCast<PlayerSpellDamageInfo>());
            _usedThisStage = true;
            _charmed = hoarder;
            _charmedHealth = __instance;
            _altar = hoarder.transform.position;
            _nextRenew = Time.unscaledTime + RenewSeconds;
            MakeAltar();
            ModLog.Info(FormattableString.Invariant($"HoarderCharm: charmed a Hoarder at {current / max * 100f:0}% Health; altar at {_altar}."));
        }
        catch (Exception ex)
        {
            _errors++;
            ModLog.ErrorThrottled("hoarder-charm", ex, Time.unscaledTime);
            if (_errors >= 5)
            {
                _active = false;
                _installed = false; // stays patched but inert this session
                ModLog.Warn("HoarderCharm: turned off for this session after repeated errors.");
            }
        }
    }

    private static void Corrupt(HealthContainer health, PlayerSpellDamageInfo? spellHit)
    {
        var spell = spellHit != null ? spellHit.Spell : default;
        health.InstantlyCorruptRpc(_localClientId, spell, ElementType.Dark, health.MaxHealth * CorruptionAmountFactor, CorruptionElementBehaviour.UseDarkElement);
    }

    /// <summary>A small pillar of orb glow where the Hoarder was charmed (this PC only).</summary>
    private static void MakeAltar()
    {
        RemoveAltar();
        Transform? look = null;
        var all = ExperienceOrb.AllOrbs;
        if (all != null)
            for (var i = 0; i < all.Count && look == null; i++)
                if (all[i] != null && all[i].visual != null) look = all[i].visual;

        var altar = new GameObject("ARC_HoarderAltar");
        altar.transform.position = _altar;
        if (look != null)
        {
            for (var i = 0; i < 3; i++)
            {
                var part = Object.Instantiate(look.gameObject, altar.transform, false);
                foreach (var behaviour in part.GetComponentsInChildren<MonoBehaviour>(true))
                    if (behaviour != null) Object.Destroy(behaviour);
                foreach (var collider in part.GetComponentsInChildren<Collider>(true))
                    if (collider != null) Object.Destroy(collider);
                part.transform.localPosition = new Vector3(0f, 0.6f + i * 0.9f, 0f);
                part.transform.localScale = look.localScale * (2.2f - i * 0.5f);
            }
        }
        else
        {
            ModLog.WarnOnce("altar-no-look", "HoarderCharm: no orb on the map to copy the altar's look from; the altar is invisible this time.");
        }

        _altarMarker = altar;
    }

    private static void RemoveAltar()
    {
        if (_altarMarker != null) Object.Destroy(_altarMarker);
        _altarMarker = null;
    }

    private static void Reset()
    {
        _charmed = null;
        _charmedHealth = null;
        _hostWarned = false;
        _lastDropped = -1f;
        RemoveAltar();
    }
}
