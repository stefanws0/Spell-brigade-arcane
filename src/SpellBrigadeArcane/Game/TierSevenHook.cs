namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using SpellBrigadeArcane.Core;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// The seventh tier's damage enchantments, on <c>EnemyHealthContainer.TakeDamage(float, DamageInfo, bool)</c> (the method
/// Long Shot and Hoarder Charm patch too):
/// <list type="bullet">
/// <item>Minionmancer levels: the local player's Summon and Turret hits deal more Damage.</item>
/// <item>Bloodthirst (Minionmancer's Mastery): a kill by a summon or turret gives it a stack: +10% size and Damage, up to
/// 5, until it expires. Hits carry no minion, so a Summon kill goes to the owner's summon nearest the enemy and a Turret
/// kill to the owner's current turret.</item>
/// <item>Overkill levels: the local player's hits on elites and bosses deal more Damage.</item>
/// <item>Trophy Hunter (Overkill's Mastery): every elite or boss the local player kills (their summons and turrets
/// included) is a trophy, +3% Damage on all their hits for the rest of the mission, up to 20.</item>
/// </list>
/// The prefix runs before the other mods' prefixes (high priority), so Hoarder Charm judges the final damage; kills are
/// read in a postfix, so a hit Hoarder Charm turned into a charm is never counted as a kill.
/// As a co-op client the bonus Damage only changes the popup, like Long Shot.
/// </summary>
internal static class TierSevenHook
{
    private const int MaxErrors = 5;
    private const int LoggedEvents = 5;
    private const float RefreshInterval = 0.5f;
    private const float SummonCreditReach = 6f;

    private static readonly BloodthirstStacks Stacks = new();
    private static readonly Dictionary<int, Vector3> BaseScales = new();
    private static readonly Dictionary<int, Transform> Minions = new();
    private static readonly List<(int Id, float X, float Z)> SummonSpots = new();
    private static readonly Dictionary<int, bool> EliteCache = new();

    private static bool _installTried;
    private static bool _installed;
    private static bool _active;
    private static bool _bloodthirst;
    private static bool _trophyHunter;
    private static int _trophies;
    private static float _minionPercent;
    private static float _elitePercent;
    private static ulong _localClientId;
    private static int _turretId;
    private static int _missionId;
    private static float _nextRefresh;
    private static int _errors;

    // Set by the prefix for the postfix of the same call (TakeDamage doesn't nest).
    private static EnemyHealthContainer? _pendingTarget;
    private static int _pendingMinion;
    private static bool _pendingElite;

    private static int _scaledHits;
    private static int _kills;


    public static void Update(float now)
    {
        var identity = MissionBonuses.Identity;
        _minionPercent = MissionBonuses.MinionDamagePercent;
        _elitePercent = MissionBonuses.EliteDamagePercent;
        _bloodthirst = MissionBonuses.BloodthirstActive;
        _trophyHunter = MissionBonuses.TrophyHunterActive;
        var wanted = identity != null && _errors < MaxErrors &&
                     (_minionPercent > 0f || _elitePercent > 0f || _bloodthirst || _trophyHunter);
        if (!wanted)
        {
            if (_active) EndMission();
            _active = false;
            return;
        }

        if (!_installTried) Install();
        if (!_installed) return;

        var id = identity!.GetInstanceID();
        if (id != _missionId)
        {
            EndMission();
            _missionId = id;
        }

        _localClientId = identity.OwnerClientId;

        if (_bloodthirst && now >= _nextRefresh)
        {
            _nextRefresh = now + RefreshInterval;
            RefreshMinions();
        }

        _active = true;
    }

    /// <summary>Installs the prefix and postfix once, behind the patch guard.</summary>
    private static void Install()
    {
        _installTried = true;
        const string label = "EnemyHealthContainer.TakeDamage(float, DamageInfo, bool) [tier 7]";
        try
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var method = typeof(EnemyHealthContainer).GetMethod(nameof(EnemyHealthContainer.TakeDamage), flags, null,
                new[] { typeof(float), typeof(DamageInfo), typeof(bool) }, null);
            if (method == null)
            {
                ModLog.Warn($"TierSeven: {label} not found in this game version; Minionmancer and Overkill do nothing.");
                return;
            }

            if (!NativeCode.CanPatch(method, label, out var why))
            {
                ModLog.Warn($"TierSeven: not patching {label}: {why}. Minionmancer and Overkill do nothing.");
                return;
            }

            ModLog.Step($"TierSeven: patching {label} ({why})");
            var prefix = new HarmonyMethod(AccessTools.Method(typeof(TierSevenHook), nameof(Prefix))) { priority = Priority.High };
            var postfix = new HarmonyMethod(AccessTools.Method(typeof(TierSevenHook), nameof(Postfix)));
            Plugin.Harmony.Patch(method, prefix: prefix, postfix: postfix);
            ModLog.Step("TierSeven: patch ok");
            _installed = true;
            ModLog.Info($"TierSeven: installed on {label} ({why}).");
        }
        catch (Exception ex)
        {
            ModLog.Warn($"TierSeven: could not patch {label}: {ex.GetType().Name}: {ex.Message}. Minionmancer and Overkill do nothing.");
        }
    }

    /// <summary>Before every enemy TakeDamage on this PC: scales the local player's hits and notes what the postfix needs. Never throws.</summary>
    private static void Prefix(EnemyHealthContainer __instance, ref float amount, DamageInfo damageInfo)
    {
        _pendingTarget = null;
        if (!_active || __instance == null || damageInfo == null) return;
        try
        {
            var fromPlayer = damageInfo.TryCast<PlayerDamageInfo>();
            if (fromPlayer == null || fromPlayer.OwnerClientId != _localClientId) return;

            var spellHit = damageInfo.TryCast<PlayerSpellDamageInfo>();
            var spell = spellHit != null ? spellHit.Spell : default;
            var fromSummon = spellHit != null && spell == SpellType.Summon;
            var fromTurret = spellHit != null && spell == SpellType.Turret;
            var fromMinion = fromSummon || fromTurret;
            var minion = fromMinion && _bloodthirst ? CreditMinion(fromSummon, __instance.transform.position) : 0;
            var onElite = (_elitePercent > 0f || _trophyHunter) && IsElite(__instance);
            var trophies = _trophyHunter ? _trophies : 0;

            var before = amount;
            amount = TierSeven.ScaleHit(amount, fromMinion, _minionPercent, onElite, _elitePercent, Stacks.Get(minion), trophies);
            if (!amount.Equals(before))
            {
                if (_scaledHits < LoggedEvents)
                    ModLog.Info(FormattableString.Invariant($"TierSeven: {spell} hit{(onElite ? " on an elite" : "")}: {before:0.#} -> {amount:0.#} ({Stacks.Get(minion)} stack(s), {trophies} trophy(ies))."));
                _scaledHits++;
            }

            var wantsKill = (_bloodthirst && minion != 0) || (_trophyHunter && onElite);
            if (!wantsKill || !(__instance.CurrentHealth > 0f)) return;
            _pendingTarget = __instance;
            _pendingMinion = minion;
            _pendingElite = onElite;
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    /// <summary>After every enemy TakeDamage on this PC: on a kill, Bloodthirst's stack and Trophy Hunter's trophy. Never throws.</summary>
    private static void Postfix(EnemyHealthContainer __instance)
    {
        var target = _pendingTarget;
        _pendingTarget = null;
        if (target == null || __instance == null || target.Pointer != __instance.Pointer) return;
        try
        {
            if (!__instance.IsHealthZero()) return; // not a kill (or Hoarder Charm turned it into a charm)
            _kills++;
            if (_pendingMinion != 0) Grow(_pendingMinion);
            if (_trophyHunter && _pendingElite && _trophies < TierSeven.MaxTrophies)
            {
                _trophies++;
                ModLog.Info(FormattableString.Invariant($"TierSeven: Trophy Hunter: trophy {_trophies}, +{TierSeven.TrophyPercent(_trophies):0}% Damage this mission."));
            }
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    /// <summary>Bloodthirst: one more stack on the minion, and it grows to match.</summary>
    private static void Grow(int minion)
    {
        var stacks = Stacks.AddKill(minion);
        if (!Minions.TryGetValue(minion, out var transform) || transform == null) return;
        if (!BaseScales.TryGetValue(minion, out var baseScale))
        {
            baseScale = transform.localScale;
            BaseScales[minion] = baseScale;
        }

        transform.localScale = baseScale * TierSeven.StackMultiplier(stacks);
    }

    /// <summary>Which of the owner's minions made this hit: the nearest summon for Summon hits, the current turret for Turret hits. 0 if none.</summary>
    private static int CreditMinion(bool fromSummon, Vector3 enemy)
    {
        if (!fromSummon) return _turretId;
        return TierSeven.Nearest(enemy.x, enemy.z, SummonSpots, SummonCreditReach) ?? 0;
    }

    /// <summary>The owner's summons and current turret (twice a second), and drops the stacks of the ones that are gone.</summary>
    private static void RefreshMinions()
    {
        ModLog.StepOnce("tier7-find", "TierSeven: first FindObjectsOfType for summons and turrets");
        SummonSpots.Clear();
        Minions.Clear();
        _turretId = 0;
        foreach (var obj in Object.FindObjectsOfType(Il2CppType.Of<Summon>()))
        {
            var summon = obj.TryCast<Summon>();
            if (summon == null || summon.OwnerClientId != _localClientId) continue;
            var id = summon.GetInstanceID();
            var p = summon.transform.position;
            SummonSpots.Add((id, p.x, p.z));
            Minions[id] = summon.transform;
        }

        foreach (var obj in Object.FindObjectsOfType(Il2CppType.Of<TurretSpell>()))
        {
            var spell = obj.TryCast<TurretSpell>();
            if (spell == null || !spell.IsOwner) continue;
            var turret = spell.GetCurrentTurret();
            if (turret == null) continue;
            _turretId = turret.GetInstanceID();
            Minions[_turretId] = turret.transform;
        }

        Stacks.KeepOnly(Minions.Keys);
        var gone = new List<int>();
        foreach (var id in BaseScales.Keys)
            if (!Minions.ContainsKey(id)) gone.Add(id);
        foreach (var id in gone) BaseScales.Remove(id);
    }

    /// <summary>Bosses, and the game's elite enemy types. Cached per enemy for the mission.</summary>
    private static bool IsElite(EnemyHealthContainer health)
    {
        var id = health.GetInstanceID();
        if (EliteCache.TryGetValue(id, out var elite)) return elite;
        elite = health.IsBoss;
        if (!elite)
        {
            var enemy = health.GetComponent<Enemy>();
            elite = enemy != null && TierSeven.IsEliteType(enemy.EnemyType.ToString());
        }

        EliteCache[id] = elite;
        return elite;
    }

    private static void Fail(Exception ex)
    {
        _errors++;
        ModLog.ErrorThrottled("tier-seven", ex, Time.unscaledTime);
        if (_errors < MaxErrors) return;
        _active = false;
        ModLog.Warn("TierSeven: turned off for this session after repeated errors.");
    }

    private static void EndMission()
    {
        if (_scaledHits > 0 || _kills > 0 || _trophies > 0)
            ModLog.Info($"TierSeven: this mission {_scaledHits} hit(s) scaled, {_kills} kill(s) seen, {_trophies} trophy(ies).");
        _scaledHits = 0;
        _kills = 0;
        _trophies = 0;
        _missionId = 0;
        _turretId = 0;
        _pendingTarget = null;
        Stacks.Clear();
        BaseScales.Clear();
        Minions.Clear();
        SummonSpots.Clear();
        EliteCache.Clear();
    }
}
