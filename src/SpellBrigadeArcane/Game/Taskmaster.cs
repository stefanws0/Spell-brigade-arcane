namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using SpellBrigadeArcane.Core;
using UnityEngine;

/// <summary>
/// Taskmaster (tier 7): its levels make side objectives progress faster, its Mastery gives every side objective its own
/// upgrade (spec "Taskmaster: objective upgrades", 29 Nov). Each frame it finds the running objective through the game's
/// <c>ObjectiveDirector</c> and hands it to that objective's upgrade (TaskUpgrades.cs).
///
/// Co-op: the objectives' logic and the enemies run on the host, so the upgrades run on the host's PC, for every
/// player who has Taskmaster: the host's own, and a joined player's, who tells the host through <see cref="CoopSync"/>
/// (their hits paint, petrify and get scaled like the owner's; "owner nearby" checks use their wizard). The upgrades'
/// extra visuals are drawn on the host's PC only; on their own PC a joined player gets the treasure sniffer.
/// </summary>
internal static class Taskmaster
{
    /// <summary>Test switches (Alt+digit, self-test): upgrades that run without the Mastery.</summary>
    public static readonly TaskSwitches Switches = new();

    /// <summary>Self-test aid: treat the owner as standing next to every circle and core.</summary>
    public static bool OwnerEverywhere { get; set; }

    /// <summary>Self-test aid: level bonus to use instead of the bought one (percent), or null.</summary>
    public static float? ProgressOverride { get; set; }

    private static IAmObjective? _objective;
    private static IntPtr _objectivePtr;
    private static TaskUpgrade? _kind;
    private static string _kindName = "";
    private static float _endedAt = -1f;

    /// <summary>The running objective's upgrade (null: none, the end boss, or not in a mission).</summary>
    public static TaskUpgrade? Kind => _objective == null ? null : _kind;

    public static IAmObjective? Objective => _objective;

    public static ulong LocalClientId { get; private set; }

    public static GameplayPlayerIdentity? Identity { get; private set; }

    public static bool IsHost { get; private set; }

    /// <summary>Objective progress bonus from the levels, in percent.</summary>
    public static float ProgressPercent => ProgressOverride ?? Math.Max(MissionBonuses.TaskmasterProgressPercent, CoopSync.MaxTaskmasterPercent);

    public static float Factor => TaskmasterRules.Factor(ProgressPercent);

    /// <summary>The Mastery is owned by this PC's wizard or, on a co-op host, by any joined player (CoopSync): objectives run on the host, so the host runs the upgrades for whoever has them.</summary>
    public static bool Mastery => MissionBonuses.TaskmasterMasteryActive || CoopSync.AnyTaskmasterMastery;

    /// <summary>This PC's wizard has Taskmaster itself (levels, Mastery or a test switch).</summary>
    public static bool LocalHasIt => ProgressOverride != null || MissionBonuses.TaskmasterProgressPercent > 0f || MissionBonuses.TaskmasterMasteryActive || Switches.Any;

    /// <summary>
    /// Where the Taskmaster's owner stands, for upgrades that need the owner nearby: this PC's wizard when it has
    /// Taskmaster, else (co-op host) the first joined player who has it.
    /// </summary>
    public static Vector3? OwnerPosition() => LocalHasIt ? PlayerPosition() : CoopSync.TaskmasterOwnerPosition() ?? PlayerPosition();

    /// <summary>This upgrade runs now (Mastery, or its test switch).</summary>
    public static bool On(TaskUpgrade upgrade) => !AllOff && Switches.IsOn(upgrade, Mastery);

    /// <summary>Self-test: every upgrade off, as if the Mastery weren't owned (vanilla objective).</summary>
    public static bool AllOff;

    /// <summary>The local wizard's position (or null between lives).</summary>
    public static Vector3? PlayerPosition()
    {
        var identity = Identity;
        var body = identity == null ? null : identity.currentGameplayPlayer;
        return body == null ? null : body.transform.position;
    }

    /// <summary>The TakeDamage hook is needed: Hunt levels, Clean splashes or Petrified statues on the owner's hits.</summary>
    public static bool WantsHits => Kind switch
    {
        TaskUpgrade.Hunt => IsHost && Factor > 1f,
        TaskUpgrade.Clean => IsHost && On(TaskUpgrade.Clean),
        TaskUpgrade.Petrified => IsHost && On(TaskUpgrade.Petrified),
        _ => false,
    };

    public static bool LlamaPenInstalled { get; private set; }

    private static bool _llamaPenChecked;

    public static void Update(float now)
    {
        var heap = HeapTrace.Now();
        TaskFx.Update();
        HeapTrace.Add(11, heap);
        heap = HeapTrace.Now();
        Frenzy.Update(now); // outlives the Hunt objective
        HeapTrace.Add(12, heap);
        StartPending();
        var identity = MissionBonuses.Identity;
        if (identity == null)
        {
            if (_objective != null) End("left the mission");
            Identity = null;
            return;
        }

        Identity = identity;
        LocalClientId = identity.OwnerClientId;
        var anything = ProgressPercent > 0f || Mastery || Switches.Any;
        if (!anything)
        {
            if (_objective != null) End("Taskmaster off");
            return;
        }

        if (!_llamaPenChecked)
        {
            _llamaPenChecked = true;
            LlamaPenInstalled = BepInEx.Unity.IL2CPP.IL2CPPChainloader.Instance.Plugins.ContainsKey("com.stefanws0.spellbrigadelamapen");
            if (LlamaPenInstalled)
                ModLog.Info("Taskmaster: the Llama Pen mod is installed, so it keeps doing the pen; Taskmaster's Herding upgrade only adds the faster following.");
        }

        var director = ObjectiveDirector.Instance;
        if (director == null)
        {
            if (_objective != null) End("no objective director");
            return;
        }

        IsHost = director.IsServer;
        var active = director.ActiveObjective;
        if (active == null)
        {
            if (_objective != null) End("objective over");
            TaskUpgrades.Linger(now); // effects that finish after the objective (statues, fences coming down)
            return;
        }

        if (active.Pointer != _objectivePtr) Begin(active, now);
        if (_kind == null) return;
        try
        {
            var before = HeapTrace.Now();
            TaskUpgrades.Tick(_kind.Value, active, now);
            HeapTrace.Add(13, before);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("taskmaster-" + _kindName, ex, now);
        }
    }

    private static void Begin(IAmObjective objective, float now)
    {
        if (_objective != null) End("next objective");
        _objective = objective;
        _objectivePtr = objective.Pointer;
        var config = objective.GetConfiguration();
        _kindName = config == null ? "unknown" : config.Objective.ToString();
        _kind = TaskmasterRules.ForObjective(_kindName);
        var on = _kind != null && On(_kind.Value);
        ModLog.Info(FormattableString.Invariant(
            $"Taskmaster: objective {_kindName} started ({(IsHost ? "host" : "co-op client")}); progress +{ProgressPercent:0.#}%, upgrade {(_kind == null ? "none (end boss)" : TaskmasterRules.Title(_kind.Value) + (on ? " ON" : " off"))}."));
        if (!IsHost && _kind != TaskUpgrade.Collect)
            ModLog.InfoOnce("taskmaster-client", "Taskmaster: you're a co-op client, so objective upgrades run on the host's PC (only the treasure sniffer shows on yours).");
        TaskUpgrades.Begin(now);
    }

    private static void End(string why)
    {
        if (_kind == TaskUpgrade.Hunt) TaskUpgrades.HuntEnded(Time.unscaledTime);
        ModLog.Info($"Taskmaster: objective {_kindName} ended ({why}). {TaskUpgrades.Summary()}");
        TaskUpgrades.End();
        _objective = null;
        _objectivePtr = IntPtr.Zero;
        _kind = null;
        _endedAt = Time.time;
    }

    private static TaskUpgrade? _pending;
    private static float _pendingUntil;

    /// <summary>
    /// Test hotkey (Alt+digit): spawn this objective now, with its upgrade on. A running objective is ended first (as a
    /// success) and the new one starts as soon as the game has cleared it away (within 15 s).
    /// </summary>
    public static string Spawn(TaskUpgrade upgrade)
    {
        Switches.Force(upgrade, true);
        if (upgrade == TaskUpgrade.Nest) return "the game has no Nest objective (only its name), so nothing to start.";
        var director = ObjectiveDirector.Instance;
        if (director == null) return "not in a run.";
        if (!director.IsServer) return "only the host can start objectives.";
        var active = director.ActiveObjective;
        if (active != null)
        {
            try
            {
                active.EndObjective(true);
            }
            catch (Exception ex)
            {
                return $"couldn't end the running objective ({ex.Message}).";
            }
        }

        _pending = upgrade;
        _pendingUntil = Time.time + 15f;
        return $"{TaskmasterRules.ObjectiveName(upgrade)} objective coming up{(active != null ? " (ended the running one)" : "")}.";
    }

    /// <summary>Starts a spawn the hotkey asked for, once no objective is running. Every frame.</summary>
    private static void StartPending()
    {
        if (_pending == null) return;
        if (Time.time > _pendingUntil)
        {
            ModLog.Info($"Taskmaster: gave up starting {_pending.Value}: the last objective didn't clear away in 15 s.");
            _pending = null;
            return;
        }

        var director = ObjectiveDirector.Instance;
        if (director == null || !director.IsServer || director.ActiveObjective != null) return;
        if (_endedAt >= 0f && Time.time - _endedAt < 2f) return;
        if (!Enum.TryParse<Objective>(TaskmasterRules.ObjectiveName(_pending.Value), out var type)) return;
        var upgrade = _pending.Value;
        _pending = null;
        try
        {
            var started = director.StartObjective(type);
            ModLog.Info(started == null ? $"Taskmaster: the game started no {type} objective." : $"Taskmaster: hotkey started a {type} objective ({TaskmasterRules.Title(upgrade)} on).");
        }
        catch (Exception ex)
        {
            ModLog.Warn($"Taskmaster: starting {type} failed ({ex.Message}).");
        }
    }

    /// <summary>Self-test: switch one upgrade on (or off) and, as host with no objective running, start its objective.</summary>
    public static string ToggleAndStart(TaskUpgrade upgrade, bool? on = null, bool start = true)
    {
        var state = on ?? !Switches.IsForced(upgrade);
        Switches.Force(upgrade, state);
        var text = $"{TaskmasterRules.Title(upgrade)} ({upgrade}) test switch {(state ? "ON" : "off")}";
        if (!state || !start) return text + ".";
        if (upgrade == TaskUpgrade.Nest) return text + "; the game has no Nest objective (only its name), so nothing to start.";
        var director = ObjectiveDirector.Instance;
        if (director == null) return text + "; not in a run.";
        if (!director.IsServer) return text + "; only the host can start objectives.";
        if (director.ActiveObjective != null) return text + "; an objective is already running.";
        if (!Enum.TryParse<Objective>(TaskmasterRules.ObjectiveName(upgrade), out var type)) return text + "; unknown objective.";
        if (_endedAt >= 0f && Time.time - _endedAt < 4f) return text + "; the last objective is still clearing away, try again in a few seconds.";
        var started = director.StartObjective(type);
        return text + (started == null ? $"; the game started no {type} objective." : $"; started a {type} objective.");
    }
}
