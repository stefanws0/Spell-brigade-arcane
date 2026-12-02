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
/// The seventh tier's damage enchantment (Minionmancer), on <c>EnemyHealthContainer.TakeDamage(float, DamageInfo, bool)</c> (the method
/// Long Shot and Hoarder Charm patch too):
/// <list type="bullet">
/// <item>Minionmancer levels: the local player's Summon and Turret hits deal more Damage.</item>
/// <item>Bloodthirst (Minionmancer's Mastery): a kill by a summon or turret gives it a stack: +10% size and Damage, up to
/// 5, until it expires. Hits carry no minion, so a Summon kill goes to the owner's summon nearest the enemy and a Turret
/// kill to the owner's current turret.</item>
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

    private static bool _installTried;
    private static bool _installed;
    private static bool _active;
    private static bool _bloodthirst;
    private static bool _taskmaster;
    private static float _minionPercent;
    private static ulong _localClientId;
    private static int _turretId;
    private static int _missionId;
    private static float _nextRefresh;
    private static int _errors;

    // Set by the prefix for the postfix of the same call (TakeDamage doesn't nest).
    private static EnemyHealthContainer? _pendingTarget;
    private static int _pendingMinion;

    private static int _scaledHits;
    private static int _kills;


    public static void Update(float now)
    {
        var identity = MissionBonuses.Identity;
        _minionPercent = MissionBonuses.MinionDamagePercent;
        _bloodthirst = MissionBonuses.BloodthirstActive;
        _taskmaster = Taskmaster.WantsHits;
        var wanted = identity != null && _errors < MaxErrors &&
                     (_minionPercent > 0f || _bloodthirst || _taskmaster || BirdMark.Any || CoopSync.AnyMinion || TaskUpgrades.StoneNow > 0);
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
                ModLog.Warn($"TierSeven: {label} not found in this game version; Minionmancer does nothing.");
                return;
            }

            if (!NativeCode.CanPatch(method, label, out var why))
            {
                ModLog.Warn($"TierSeven: not patching {label}: {why}. Minionmancer does nothing.");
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
            ModLog.Warn($"TierSeven: could not patch {label}: {ex.GetType().Name}: {ex.Message}. Minionmancer does nothing.");
        }
    }

    /// <summary>Before every enemy TakeDamage on this PC: scales the local player's hits and notes what the postfix needs. Never throws.</summary>
    private static void Prefix(EnemyHealthContainer __instance, ref float amount, DamageInfo damageInfo, ref bool hitIsCritical)
    {
        _pendingTarget = null;
        if (!_active || __instance == null || damageInfo == null || TaskUpgrades.OwnHit) return;
        try
        {
            var fromPlayer = damageInfo.TryCast<PlayerDamageInfo>();
            if (fromPlayer == null) return;
            if (fromPlayer.OwnerClientId != _localClientId)
            {
                RemoteHit(__instance, fromPlayer.OwnerClientId, damageInfo, ref amount);
                return;
            }
            if (!hitIsCritical && BirdMark.Any && BirdMark.IsMarked(__instance))
            {
                // Collector Mastery: a marked enemy takes a sure crit (the game rolls crits before TakeDamage, so a
                // non-crit hit gets the wizard's crit multiplier here and is flagged critical for the popup)
                var plain = amount;
                var multiplier = CollectorRules.CritMultiplier(fromPlayer.CriticalDamage);
                amount *= multiplier;
                hitIsCritical = true;
                if (BirdMark.Crits++ < LoggedEvents)
                    ModLog.Info(FormattableString.Invariant($"Collector: hit on a marked enemy made critical, {plain:0.#} -> {amount:0.#} (crit damage {fromPlayer.CriticalDamage:0.##} -> x{multiplier:0.##})."));
            }

            if (_taskmaster) TaskHit(__instance, ref amount);

            var spellHit = damageInfo.TryCast<PlayerSpellDamageInfo>();
            var spell = spellHit != null ? spellHit.Spell : default;
            var fromSummon = spellHit != null && spell == SpellType.Summon;
            var fromTurret = spellHit != null && spell == SpellType.Turret;
            var fromMinion = fromSummon || fromTurret;
            var minion = fromMinion && _bloodthirst ? CreditMinion(fromSummon, __instance.transform.position) : 0;

            var before = amount;
            amount = TierSeven.ScaleHit(amount, fromMinion, _minionPercent, Stacks.Get(minion));
            if (!amount.Equals(before))
            {
                if (_scaledHits < LoggedEvents)
                    ModLog.Info(FormattableString.Invariant($"TierSeven: {spell} hit: {before:0.#} -> {amount:0.#} ({Stacks.Get(minion)} stack(s))."));
                _scaledHits++;
            }

            var wantsKill = _bloodthirst && minion != 0;
            if (!wantsKill || !(__instance.CurrentHealth > 0f)) return;
            _pendingTarget = __instance;
            _pendingMinion = minion;
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    /// <summary>
    /// Co-op host: a joined player's hit (CoopSync). Their Taskmaster counts like the owner's (Hunt levels, Clean
    /// splashes) and their Minionmancer levels scale their Summon and Turret hits. Bloodthirst stacks and Magpie
    /// marks stay on their own PC for now.
    /// </summary>
    private static void RemoteHit(EnemyHealthContainer health, ulong owner, DamageInfo damageInfo, ref float amount)
    {
        if (!CoopSync.TryGet(owner, out var theirs)) return;
        if (_taskmaster && theirs.HasTaskmaster) TaskHit(health, ref amount);
        if (!(theirs.MinionPercent > 0f)) return;
        var spellHit = damageInfo.TryCast<PlayerSpellDamageInfo>();
        if (spellHit == null) return;
        var spell = spellHit.Spell;
        if (spell != SpellType.Summon && spell != SpellType.Turret) return;
        var before = amount;
        amount = TierSeven.ScaleHit(amount, true, theirs.MinionPercent, 0);
        if (!amount.Equals(before) && _remoteHits++ < LoggedEvents)
            ModLog.Info(FormattableString.Invariant($"TierSeven: joined player {owner}'s {spell} hit: {before:0.#} -> {amount:0.#}."));
    }

    private static int _remoteHits;

    /// <summary>After every enemy TakeDamage on this PC: on a kill, Bloodthirst's stack. Never throws.</summary>
    private static void Postfix(EnemyHealthContainer __instance)
    {
        // r24: a stoned enemy killed by this hit drops its stone skin now, not on the next frame after its death effect
        if (TaskUpgrades.StoneNow > 0)
        {
            try
            {
                if (__instance != null && __instance.IsHealthZero()) TaskUpgrades.ReleaseDeadStone();
            }
            catch
            {
                // never break the game's damage call
            }
        }

        var target = _pendingTarget;
        _pendingTarget = null;
        if (target == null || __instance == null || target.Pointer != __instance.Pointer) return;
        try
        {
            if (!__instance.IsHealthZero()) return; // not a kill (or Hoarder Charm turned it into a charm)
            _kills++;
            if (_pendingMinion != 0) Grow(_pendingMinion);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    /// <summary>Taskmaster on the owner's hit: Hunt levels scale hits on the target, Clean splashes.</summary>
    private static void TaskHit(EnemyHealthContainer health, ref float amount)
    {
        switch (Taskmaster.Kind)
        {
            case TaskUpgrade.Hunt:
                var hunt = TaskUpgrades.HuntHealth;
                if (hunt == null || hunt.Pointer != health.Pointer || !(Taskmaster.Factor > 1f)) return;
                amount *= Taskmaster.Factor;
                if (TaskUpgrades.ScaledHits++ < LoggedEvents)
                    ModLog.Info(FormattableString.Invariant($"Taskmaster: your hit on the hunt target x{Taskmaster.Factor:0.##} ({amount:0.#})."));
                return;
            case TaskUpgrade.Clean:
                TaskUpgrades.OwnerHitAt(health.transform.position);
                return;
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
        ModLog.StepOnce("tier7-find", "TierSeven: first read of the summon and turret lists");
        SummonSpots.Clear();
        Minions.Clear();
        _turretId = 0;
        foreach (var summon in Spawned.Summons.Live())
        {
            if (summon == null || summon.OwnerClientId != _localClientId) continue;
            var id = summon.GetInstanceID();
            var p = summon.transform.position;
            SummonSpots.Add((id, p.x, p.z));
            Minions[id] = summon.transform;
        }

        foreach (var spell in Spawned.TurretSpells.Live())
        {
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
        if (_scaledHits > 0 || _kills > 0)
            ModLog.Info($"TierSeven: this mission {_scaledHits} hit(s) scaled, {_kills} kill(s) seen.");
        _scaledHits = 0;
        _kills = 0;
        _missionId = 0;
        _turretId = 0;
        _pendingTarget = null;
        Stacks.Clear();
        BaseScales.Clear();
        Minions.Clear();
        SummonSpots.Clear();
    }
}
