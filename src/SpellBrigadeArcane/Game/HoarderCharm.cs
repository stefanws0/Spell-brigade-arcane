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
    private static AltarLook? _altarLook;
    private static float _nextRenew;
    private static float _nextCashIn;
    private static bool _hostWarned;
    private static bool _usedThisStage;
    private static int _errors;
    private static float _lastDropped = -1f;
    private static Enemy? _charmedEnemy;
    private static float _savedContactDamage = -1f;
    private static Vector3 _goal;
    private static bool _hasGoal;
    private static bool _steerInstalled;
    private static ICanAttractExperience? _monkeyAttractor;
    private static readonly System.Collections.Generic.List<(ExperienceOrb Orb, float Xp)> Sent = new();
    private static float _expectedStash;
    private static float _nextCreditCheck;
    private static bool _deficitSeen;
    private static float _nextSteer;
    private static WorldLabel? _monkeyLabel;
    private static WorldLabel? _altarLabel;
    private static ExperienceOrb? _claimed; // the orb the monkey is running to (the bird leaves it alone)
    private static bool _delivering; // running its stash to the altar
    private static float _deliverSince;
    private const float DeliverReach = 1.8f;
    private const float DeliverGiveUp = 15f;
    private const float AltarHitRange = 1.6f; // enemies this close (on the flat) wear the altar down
    private static float _altarHealth = CollectorRules.AltarMaxHealth;
    private static bool _altarBroken;
    private static float _brokenLabelUntil;
    private static float _lastAltarTick = -1f;

    /// <summary>Whether the charmed monkey is going for this orb, so the Collector bird skips it.</summary>
    public static bool Claims(ExperienceOrb orb)
    {
        if (!_active || _charmed == null || orb == null) return false;
        return _claimed != null && _claimed.Pointer == orb.Pointer;
    }

    private const float OrbSearch = 14f; // how far from itself the monkey looks for orbs
    private const float OrbLeash = 25f; // ... and never farther than this from you
    private const float GatherReach = 2.2f;
    private const float FollowDistance = 3.5f;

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
        if (!_steerInstalled) InstallSteering();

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
            if (_altarLook != null || _monkeyLabel != null)
            {
                // The charmed Hoarder died: its stash dropped where it fell.
                RemoveAltar();
                _monkeyLabel?.Destroy();
                _altarLabel?.Destroy();
                _monkeyLabel = null;
                _altarLabel = null;
                _hasGoal = false;
                _claimed = null;
                _delivering = false;
            }

            return;
        }

        if (now >= _nextRenew)
        {
            _nextRenew = now + RenewSeconds;
            Corrupt(_charmedHealth, null);
        }

        var sack = _charmed.gatheredExperience != null ? _charmed.gatheredExperience.Value : 0f;
        _altarLook?.Animate(Time.time, sack / 300f);
        WearAltar(Time.time);

        if (!_charmed.IsServer)
        {
            if (!_hostWarned)
            {
                _hostWarned = true;
                ModLog.Info("HoarderCharm: you are not the host, so the charmed Hoarder fights for you but can't be steered or cashed in at the altar.");
            }

            return;
        }

        KeepHarmless();
        var body = identity.currentGameplayPlayer;
        var owner = body != null ? body.transform.position : _charmed.transform.position;
        PlanAndGather(_charmed, owner, now);
        CheckCredit(_charmed, now);
        var ownerAtAltar = !_altarBroken && body != null && Vector3.Distance(body.transform.position, _altar) <= AltarReach;
        var stashNow = _charmed.gatheredExperience != null ? _charmed.gatheredExperience.Value : 0f;
        if (!_delivering && ownerAtAltar && now >= _nextCashIn && stashNow > 0f)
        {
            _delivering = true; // the monkey runs its sack over; it drops it once it is there
            _deliverSince = now;
        }

        if (_delivering && _altarBroken) _delivering = false; // nothing to bring it to any more
        if (_delivering)
        {
            var flat = _charmed.transform.position - _altar;
            flat.y = 0f;
            if (flat.magnitude <= DeliverReach) CashIn(_charmed, now);
            else if (now - _deliverSince > DeliverGiveUp)
            {
                ModLog.WarnOnce("altar-unreachable", "HoarderCharm: the Hoarder couldn't reach the altar; it dropped its stash where it stands.");
                CashIn(_charmed, now);
            }
        }

        ShowLabels(_charmed, ownerAtAltar);
    }

    /// <summary>
    /// Enemies touching the altar wear it down (the charmed monkey and other charmed enemies don't). At 0 Health it breaks for
    /// the rest of the stage: no more cash-ins, and the monkey just keeps its sack.
    /// </summary>
    private static void WearAltar(float now)
    {
        var dt = _lastAltarTick < 0f ? 0f : Mathf.Min(0.25f, now - _lastAltarTick);
        _lastAltarTick = now;
        if (_altarBroken || _altarLook == null || dt <= 0f) return;
        var touching = 0;
        var all = Enemy.AllEnemies;
        for (var i = 0; all != null && i < all.Count; i++)
        {
            var enemy = all[i];
            if (enemy == null || (_charmedEnemy != null && enemy.Pointer == _charmedEnemy.Pointer)) continue;
            var flat = enemy.transform.position - _altar;
            flat.y = 0f;
            if (flat.sqrMagnitude > AltarHitRange * AltarHitRange || Mathf.Abs(enemy.transform.position.y - _altar.y) > 3f) continue;
            var health = enemy.GetComponent<EnemyHealthContainer>();
            if (health == null || !(health.CurrentHealth > 0f)) continue;
            var dark = health.darkEffectHandler;
            if (dark != null && dark.IsCorrupted()) continue; // charmed enemies are on your side
            touching++;
        }

        if (touching == 0) return;
        _altarHealth = CollectorRules.AltarHealthAfter(_altarHealth, touching, dt);
        _altarLook.Hit(now);
        if (_altarHealth > 0f) return;

        _altarBroken = true;
        _delivering = false;
        _brokenLabelUntil = now + 4f;
        _altarLook.Destroy();
        _altarLook = null;
        ModLog.Info("HoarderCharm: enemies broke the altar; no more cash-ins this stage.");
    }

    /// <summary>The charmed Hoarder no longer hurts players: its contact damage is off and its hit list stays empty.</summary>
    private static void KeepHarmless()
    {
        var enemy = _charmedEnemy;
        if (enemy == null) return;
        if (enemy.contactDamage != 0f)
        {
            if (_savedContactDamage < 0f) _savedContactDamage = enemy.contactDamage;
            enemy.contactDamage = 0f;
            enemy.SetDamageInfo();
        }

        var hits = enemy.hitboxesToDamage;
        if (hits != null && hits.Count > 0) hits.Clear();
    }

    /// <summary>
    /// Picks where the monkey goes (the steering patch sends its NavMeshAgent there): the nearest free orb near it and near
    /// you, else trotting after you. Orbs within reach are pulled into it with the game's own attraction, so its sack
    /// fills (and it grows) like a wild Hoarder's.
    /// </summary>
    private static void PlanAndGather(Hoarder hoarder, Vector3 owner, float now)
    {
        var monkey = hoarder.transform.position;
        _monkeyAttractor ??= new ICanAttractExperience(hoarder.Pointer);
        if (_delivering)
        {
            _claimed = null;
            _goal = _altar;
            _hasGoal = true;
            Steer(hoarder, now);
            return;
        }

        ExperienceOrb? best = null;
        var bestDistance = float.MaxValue;
        var all = ExperienceOrb.AllOrbs;
        for (var i = 0; all != null && i < all.Count; i++)
        {
            var orb = all[i];
            if (orb == null || !orb.IsReadyToBeAttracted || !orb.IsNotBeingAttracted) continue;
            var at = orb.GetPosition();
            var d = Vector3.Distance(at, monkey);
            if (d <= GatherReach)
            {
                orb.AttractTowards(_monkeyAttractor);
                Sent.Add((orb, orb.NumberOfExperience));
                continue;
            }

            if (d > OrbSearch || Vector3.Distance(at, owner) > OrbLeash) continue;
            if (d < bestDistance)
            {
                bestDistance = d;
                best = orb;
            }
        }

        _claimed = best;
        if (best != null) _goal = best.GetPosition();
        else
        {
            var away = monkey - owner;
            away.y = 0f;
            _goal = away.sqrMagnitude > FollowDistance * FollowDistance ? owner + away.normalized * FollowDistance : monkey;
        }

        _hasGoal = true;
        Steer(hoarder, now);
    }

    /// <summary>Also steers here, in case the game doesn't run the Hoarder's own navigation while it is charmed.</summary>
    private static void Steer(Hoarder hoarder, float now)
    {
        var navigator = hoarder.GetNavigator();
        var agent = navigator != null ? navigator.agent : null;
        if (agent != null && agent.isOnNavMesh && now >= _nextSteer)
        {
            _nextSteer = now + 0.25f;
            agent.isStopped = false;
            agent.SetDestination(_goal);
        }
    }

    /// <summary>
    /// Makes sure every orb pulled into the monkey ends up in its sack: if the game didn't count one (a charmed Hoarder
    /// may not collect), the mod adds its XP. Never counts an orb twice.
    /// </summary>
    private static void CheckCredit(Hoarder hoarder, float now)
    {
        var stash = hoarder.gatheredExperience;
        if (stash == null) return;
        for (var i = Sent.Count - 1; i >= 0; i--)
        {
            var (orb, xp) = Sent[i];
            if (orb != null && orb.gameObject.activeInHierarchy && ExperienceOrb.AllOrbs.Contains(orb)) continue; // still flying in
            _expectedStash += xp;
            Sent.RemoveAt(i);
        }

        if (now < _nextCreditCheck) return;
        _nextCreditCheck = now + 0.5f;
        if (stash.Value < _expectedStash - 0.01f && !_deficitSeen)
        {
            _deficitSeen = true; // the game may count it a moment later: check again before adding
        }
        else if (stash.Value < _expectedStash - 0.01f)
        {
            _deficitSeen = false;
            ModLog.InfoOnce("hoarder-credit", "HoarderCharm: the game didn't count orbs for the charmed Hoarder; the mod adds them to its sack.");
            stash.Value = _expectedStash;
        }
        else
        {
            _deficitSeen = false;
            _expectedStash = stash.Value;
        }
    }

    private static void ShowLabels(Hoarder hoarder, bool atAltar)
    {
        var xp = hoarder.gatheredExperience != null ? hoarder.gatheredExperience.Value : 0f;
        _monkeyLabel ??= WorldLabel.Create("ARC_HoarderLabel", new Color(0.85f, 0.6f, 1f));
        _altarLabel ??= WorldLabel.Create("ARC_AltarLabel", new Color(1f, 0.85f, 0.35f));
        _monkeyLabel?.Show(hoarder.transform.position + Vector3.up * 3.2f, FormattableString.Invariant($"Your Hoarder\n{xp:0} XP gathered"));
        var bonus = CollectorRules.OrbValue(xp, CollectorRules.AltarBonus * 100f);
        if (_altarBroken)
        {
            if (Time.time < _brokenLabelUntil) _altarLabel?.Show(_altar + Vector3.up * 2.5f, "The altar broke!");
            else _altarLabel?.Show(_altar + Vector3.down * 1000f, string.Empty);
            return;
        }

        var hp = Mathf.CeilToInt(_altarHealth / CollectorRules.AltarMaxHealth * 100f);
        var hurt = hp < 100 ? FormattableString.Invariant($"\n<color=#ff6060>Altar {hp}%</color>") : string.Empty;
        _altarLabel?.Show(_altar + Vector3.up * 3.6f, (_delivering
            ? FormattableString.Invariant($"Your Hoarder is bringing {bonus:0} XP...")
            : atAltar
            ? (xp > 0f ? FormattableString.Invariant($"Cashing in {bonus:0} XP!") : "Altar: nothing to cash in yet")
            : FormattableString.Invariant($"Altar\nStand here to cash in {bonus:0} XP (+20%)")) + hurt);
    }

    /// <summary>Steering patch target: instead of the Hoarder's own brain (run from players, attack enemies), go to the goal.</summary>
    private static bool NavigatePrefix(HoarderNavigator __instance)
    {
        try
        {
            if (!_active || _charmed == null || !_hasGoal) return true;
            var mine = _charmed.GetNavigator();
            if (mine == null || mine.Pointer != __instance.Pointer) return true;
            var agent = __instance.agent;
            if (agent == null || !agent.isOnNavMesh) return true;
            agent.isStopped = false;
            agent.SetDestination(_goal);
            return false;
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("hoarder-steer", ex, Time.unscaledTime);
            return true;
        }
    }

    private static void InstallSteering()
    {
        _steerInstalled = true;
        const string label = "HoarderNavigator.Navigate() [Hoarder Charm steering]";
        try
        {
            var method = typeof(HoarderNavigator).GetMethod(nameof(HoarderNavigator.Navigate), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            if (method == null || !NativeCode.CanPatch(method, label, out var why))
            {
                ModLog.Warn($"HoarderCharm: can't patch {label}; the charmed Hoarder keeps its own steering.");
                return;
            }

            ModLog.Step($"HoarderCharm: patching {label} ({why})");
            Plugin.Harmony.Patch(method, prefix: new HarmonyMethod(AccessTools.Method(typeof(HoarderCharm), nameof(NavigatePrefix))));
            ModLog.Info($"HoarderCharm: installed on {label}.");
        }
        catch (Exception ex)
        {
            ModLog.Warn($"HoarderCharm: could not patch {label}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>The Hoarder brings its stash to the altar and drops it there, with the altar bonus.</summary>
    private static void CashIn(Hoarder hoarder, float now)
    {
        var stash = hoarder.gatheredExperience;
        _nextCashIn = now + CashInCooldown;
        if (stash == null || !(stash.Value > 0f))
        {
            _delivering = false;
            return;
        }

        var before = stash.Value;
        if (_lastDropped > 0f && Math.Abs(before - _lastDropped) < 0.01f)
        {
            // The game didn't empty the stash after the last drop: never pay the same stash twice.
            ModLog.WarnOnce("altar-stash-kept", "HoarderCharm: the Hoarder kept its stash after dropping it; cash-in stopped to avoid double XP.");
            _delivering = false;
            return;
        }

        _delivering = false;
        stash.Value = CollectorRules.OrbValue(before, CollectorRules.AltarBonus * 100f);
        _lastDropped = stash.Value;
        hoarder.DropGatheredExperienceRpc();
        _expectedStash = 0f;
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
            _charmedEnemy = hoarder.GetComponent<Enemy>();
            _savedContactDamage = -1f;
            _expectedStash = hoarder.gatheredExperience != null ? hoarder.gatheredExperience.Value : 0f;
            Sent.Clear();
            _delivering = false;
            _claimed = null;
            _altarHealth = CollectorRules.AltarMaxHealth;
            _altarBroken = false;
            _lastAltarTick = -1f;
            KeepHarmless();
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

    /// <summary>The altar's pedestal and orbs where the Hoarder was charmed (this PC only).</summary>
    private static void MakeAltar()
    {
        RemoveAltar();
        var body = MissionBonuses.Identity != null ? MissionBonuses.Identity.currentGameplayPlayer : null;
        _altarLook = new AltarLook(_altar, body != null ? body.transform.position : _altar + Vector3.back, body);
    }

    private static void RemoveAltar()
    {
        _altarLook?.Destroy();
        _altarLook = null;
    }

    private static void Reset()
    {
        if (_charmedEnemy != null && _savedContactDamage >= 0f) _charmedEnemy.contactDamage = _savedContactDamage;
        _charmedEnemy = null;
        _savedContactDamage = -1f;
        _hasGoal = false;
        _monkeyAttractor = null;
        Sent.Clear();
        _delivering = false;
        _claimed = null;
        _altarHealth = CollectorRules.AltarMaxHealth;
        _altarBroken = false;
        _lastAltarTick = -1f;
        _expectedStash = 0f;
        _monkeyLabel?.Destroy();
        _altarLabel?.Destroy();
        _monkeyLabel = null;
        _altarLabel = null;
        _charmed = null;
        _charmedHealth = null;
        _hostWarned = false;
        _lastDropped = -1f;
        RemoveAltar();
    }
}
