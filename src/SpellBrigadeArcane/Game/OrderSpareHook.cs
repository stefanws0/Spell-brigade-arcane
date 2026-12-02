using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SpellBrigadeArcane.Core;
using UnityEngine;

namespace SpellBrigadeArcane.Game;

/// <summary>
/// Taskmaster Order upgrade, spare mistake (Stefan 12-02): the first wrong pillar of each Order objective is forgiven.
/// Before every press (OrderObjective.OnInteract) the order determiner's progress is noted; when the game then calls
/// OnIncorrectInteraction and the spare is still there, the progress is put back and the reset is skipped. Host only.
/// </summary>
internal static class OrderSpareHook
{
    private static bool _installTried;
    private static bool _installed;

    // the determiner's progress before the current press
    private static int _seq = -1;
    private static readonly List<int> _order = new();
    private static int _badLuck;
    private static int _objective;
    private static readonly HashSet<int> Spent = new();

    /// <summary>Self-test: how many wrong presses were forgiven, and the last forgiven pillar.</summary>
    public static int Forgiven;
    public static int LastForgivenPillar = -1;
    public static float LastForgivenAt = -100f;
    public static int Wrongs;
    public static bool Installed => _installed;

    public static bool SpareLeft(OrderObjective order) => !Spent.Contains(order.GetInstanceID());

    public static void Clear()
    {
        Spent.Clear();
        _seq = -1;
    }

    public static void EnsureInstalled()
    {
        if (_installTried) return;
        _installTried = true;
        Patch(nameof(OrderObjective.OnInteract), nameof(BeforePress), new[] { typeof(OrderObjectiveInteractable) });
        _installed = Patch(nameof(OrderObjective.OnIncorrectInteraction), nameof(BeforeWrong), new[] { typeof(int) });
    }

    private static bool Patch(string name, string prefixName, Type[] args)
    {
        var label = $"OrderObjective.{name} [Taskmaster spare]";
        try
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var method = typeof(OrderObjective).GetMethod(name, flags, null, args, null);
            if (method == null)
            {
                ModLog.Warn($"Taskmaster: {label} not found; no spare mistake.");
                return false;
            }

            if (!NativeCode.CanPatch(method, label, out var why))
            {
                ModLog.Warn($"Taskmaster: not patching {label}: {why}; no spare mistake.");
                return false;
            }

            Plugin.Harmony.Patch(method, prefix: new HarmonyMethod(AccessTools.Method(typeof(OrderSpareHook), prefixName)));
            ModLog.Info($"Taskmaster: patched {label} ({why}).");
            return true;
        }
        catch (Exception ex)
        {
            ModLog.Warn($"Taskmaster: could not patch {label}: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    private static void BeforePress(OrderObjective __instance)
    {
        try
        {
            _seq = -1;
            if (__instance == null || !Taskmaster.IsHost || !Taskmaster.On(TaskUpgrade.Order)) return;
            var determiner = __instance.currentOrderDeterminer;
            if (determiner == null) return;
            _objective = __instance.GetInstanceID();
            _order.Clear();
            var simon = determiner.TryCast<SimonSaysOrderDeterminer>();
            if (simon != null)
            {
                _seq = simon.sequencePosition;
                Copy(simon.determinedOrder);
                return;
            }

            var random = determiner.TryCast<RandomOrderDeterminer>();
            if (random != null)
            {
                _seq = random.sequencePosition;
                _badLuck = random.badLuck;
                Copy(random.correctOrder);
            }
        }
        catch (Exception ex)
        {
            _seq = -1;
            ModLog.ErrorThrottled("taskmaster-order-press", ex, Time.unscaledTime);
        }
    }

    /// <summary>Returns false (skip the game's reset) when the spare mistake is used.</summary>
    private static bool BeforeWrong(OrderObjective __instance, int interactedIndex)
    {
        try
        {
            if (__instance == null || !Taskmaster.IsHost || !Taskmaster.On(TaskUpgrade.Order)) return true;
            Wrongs++;
            var id = __instance.GetInstanceID();
            if (_seq < 0 || id != _objective || Spent.Contains(id)) return true;
            var determiner = __instance.currentOrderDeterminer;
            if (determiner == null) return true;
            var simon = determiner.TryCast<SimonSaysOrderDeterminer>();
            var random = simon == null ? determiner.TryCast<RandomOrderDeterminer>() : null;
            if (simon == null && random == null) return true;
            if (simon != null)
            {
                simon.sequencePosition = _seq;
                Paste(simon.determinedOrder);
            }
            else
            {
                random!.sequencePosition = _seq;
                random.badLuck = _badLuck;
                Paste(random.correctOrder);
            }

            Spent.Add(id);
            Forgiven++;
            LastForgivenPillar = interactedIndex;
            LastForgivenAt = Time.unscaledTime;
            _seq = -1;
            Marker(__instance, interactedIndex);
            ModLog.Info($"Taskmaster: wrong pillar {interactedIndex} forgiven (spare mistake used), the order stays at step {(simon != null ? simon.sequencePosition : random!.sequencePosition)}.");
            return false;
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("taskmaster-order-wrong", ex, Time.unscaledTime);
            return true;
        }
    }

    private static void Marker(OrderObjective order, int index)
    {
        var pillars = order.interactableObjects;
        if (pillars == null || index < 0 || index >= pillars.Count || pillars[index] == null) return;
        var at = pillars[index].transform.position;
        TaskFx.Ring(at, 0.5f, 4f, 0.9f, TaskFx.Gold, 0.3f);
        TaskFx.Ring(at, 0.5f, 2.5f, 0.6f, TaskFx.Blood, 0.2f);
    }

    private static void Copy(Il2CppSystem.Collections.Generic.List<int>? list)
    {
        if (list == null) return;
        for (var i = 0; i < list.Count; i++) _order.Add(list[i]);
    }

    private static void Paste(Il2CppSystem.Collections.Generic.List<int>? list)
    {
        if (list == null) return;
        list.Clear();
        foreach (var v in _order) list.Add(v);
    }
}
