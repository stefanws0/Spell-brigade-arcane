using System;
using System.Collections.Generic;
using SpellBrigadeArcane.Core;
using UnityEngine;

namespace SpellBrigadeArcane.Game;

/// <summary>
/// Taskmaster Order upgrade, spare mistake (Stefan 12-02): the first wrong pillar of each Order event is forgiven.
/// Watched every frame on the host: while the order has progress, its state is noted (the determiner's step and
/// order, the progress bar, which pillars are lit, the lightning fence). When a wrong pillar drops the progress, the
/// game's own reset plays out and a moment later everything is put back. No game code is patched.
/// </summary>
internal static class OrderSpare
{
    private sealed class Snapshot
    {
        public int Seq;
        public readonly List<int> Order = new();
        public int BadLuck;
        public float Progress;
        public readonly List<int> Lit = new();
        public readonly List<int> Fence = new();
    }

    private static Snapshot? _last;
    private static Snapshot? _pending;
    private static float _restoreAt;
    private static readonly HashSet<int> Spent = new();
    private static int _objective;
    private static bool _incorrectSeen;
    private static float _lastWrongAt = -100f;

    /// <summary>Self-test: forgiven wrong pillars, wrong pillars seen (progress drops), when the last one was forgiven.</summary>
    public static int Forgiven;
    public static int Wrongs;
    public static float LastForgivenAt = -100f;

    public static void Clear()
    {
        _last = null;
        _incorrectSeen = false;
        _lastWrongAt = -100f;
        _pending = null;
        Spent.Clear();
    }

    public static void Watch(OrderObjective order, float now)
    {
        var id = order.GetInstanceID();
        if (id != _objective)
        {
            _objective = id;
            _last = null;
            _pending = null;
        }

        if (_pending != null)
        {
            if (now >= _restoreAt) Restore(order, _pending);
            return;
        }

        var tracker = order.completionTracker;
        if (tracker == null || order.currentOrderDeterminer == null) return;
        var progress = tracker.CurrentProgress;
        var incorrect = false;
        var pillars = order.interactableObjects;
        for (var i = 0; pillars != null && i < pillars.Count; i++)
            if (pillars[i] != null && pillars[i].state == OrderObjectiveInteractableState.Incorrect) incorrect = true;
        var newlyIncorrect = incorrect && !_incorrectSeen;
        _incorrectSeen = incorrect;
        var dropped = _last != null && progress < _last.Progress - 0.01f;
        if ((newlyIncorrect || dropped) && now - _lastWrongAt > 1.5f && !tracker.IsCompleted())
        {
            _lastWrongAt = now;
            Wrongs++;
            if (!Spent.Contains(id) && _last != null && (_last.Progress > 0f || _last.Seq > 0))
            {
                Spent.Add(id);
                _pending = _last;
                _restoreAt = now + TaskmasterRules.SpareRestoreDelay;
                LastForgivenAt = Time.unscaledTime;
                ModLog.Info(FormattableString.Invariant($"Taskmaster: wrong pillar at progress {_last.Progress:0.##} (step {_last.Seq}, {_last.Lit.Count} lit); the spare mistake puts it back in {TaskmasterRules.SpareRestoreDelay:0.#} s."));
                _last = null;
                return;
            }

            ModLog.Info("Taskmaster: wrong pillar, no spare mistake left (or nothing to lose); the order resets as usual.");
            _last = null;
        }

        if (now - _lastWrongAt < 1.5f) return; // let the game's reset settle before noting the order again
        var shot = Take(order, progress);
        // a press that drops the step without raising the progress is a wrong press still playing out: keep the old note
        if (shot != null && (_last == null || shot.Seq >= _last.Seq || shot.Progress > _last.Progress + 0.01f)) _last = shot;
    }

    private static Snapshot? Take(OrderObjective order, float progress)
    {
        var shot = new Snapshot { Progress = progress };
        var determiner = order.currentOrderDeterminer;
        var simon = determiner.TryCast<SimonSaysOrderDeterminer>();
        var random = simon == null ? determiner.TryCast<RandomOrderDeterminer>() : null;
        if (simon != null)
        {
            shot.Seq = simon.sequencePosition;
            Copy(simon.determinedOrder, shot.Order);
        }
        else if (random != null)
        {
            shot.Seq = random.sequencePosition;
            shot.BadLuck = random.badLuck;
            Copy(random.correctOrder, shot.Order);
        }
        else return null;

        var pillars = order.interactableObjects;
        for (var i = 0; pillars != null && i < pillars.Count; i++)
            if (pillars[i] != null && pillars[i].state == OrderObjectiveInteractableState.Correct) shot.Lit.Add(i);
        shot.Fence.AddRange(TaskUpgrades.FencePillars);
        return shot;
    }

    private static void Restore(OrderObjective order, Snapshot shot)
    {
        _pending = null;
        try
        {
            var determiner = order.currentOrderDeterminer;
            var simon = determiner?.TryCast<SimonSaysOrderDeterminer>();
            var random = simon == null ? determiner?.TryCast<RandomOrderDeterminer>() : null;
            if (simon != null)
            {
                simon.sequencePosition = shot.Seq;
                Paste(shot.Order, simon.determinedOrder);
            }
            else if (random != null)
            {
                random.sequencePosition = shot.Seq;
                random.badLuck = shot.BadLuck;
                Paste(shot.Order, random.correctOrder);
            }

            order.UpdateCompletionRpc((int)Math.Round(shot.Progress));
            var pillars = order.interactableObjects;
            for (var i = 0; pillars != null && i < pillars.Count; i++)
            {
                // the wrong pillar (and any reset one) goes back to idle so it can be pressed again
                if (pillars[i] == null || shot.Lit.Contains(i) || pillars[i].state == OrderObjectiveInteractableState.Idle) continue;
                pillars[i].SetStateRpc(OrderObjectiveInteractableState.Idle, false);
            }

            foreach (var i in shot.Lit)
            {
                if (pillars == null || i >= pillars.Count || pillars[i] == null) continue;
                pillars[i].SetStateRpc(OrderObjectiveInteractableState.Correct, false);
                var at = pillars[i].transform.position;
                // r18 review: the burst alone wasn't visible next to the pillar's own green glow
                GameVfx.Play(GameVfx.MagicCircle, at + Vector3.up * 0.05f, 2.2f, 1.6f, TaskFx.Gold, true);
                GameVfx.Play(GameVfx.Burst, at + Vector3.up * 0.5f, 3f, 1.5f, TaskFx.Gold, true);
                if (GameVfx.Play(GameVfx.Shockwave, at, 3.5f, 1.5f, TaskFx.Gold, true, GameVfx.ShockwaveDrops) == null)
                {
                    TaskFx.Ring(at, 0.5f, 4f, 0.9f, TaskFx.Gold, 0.3f);
                    TaskFx.Ring(at, 0.4f, 2.5f, 0.6f, Color.white, 0.2f);
                }
            }

            TaskUpgrades.RestoreFence(order, shot.Fence, shot.Lit);
            Forgiven++;
            var now = order.completionTracker == null ? -1f : order.completionTracker.CurrentProgress;
            ModLog.Info(FormattableString.Invariant($"Taskmaster: wrong pillar forgiven (spare mistake used): step {shot.Seq}, progress {now:0.##} (was {shot.Progress:0.##}), {shot.Lit.Count} pillar(s) lit again, fence {shot.Fence.Count} pillar(s)."));
            _last = Take(order, order.completionTracker == null ? shot.Progress : order.completionTracker.CurrentProgress);
            _lastWrongAt = -100f;
            _incorrectSeen = false;
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("taskmaster-order-spare", ex, Time.unscaledTime);
        }
    }

    private static void Copy(Il2CppSystem.Collections.Generic.List<int>? from, List<int> to)
    {
        if (from == null) return;
        for (var i = 0; i < from.Count; i++) to.Add(from[i]);
    }

    private static void Paste(List<int> from, Il2CppSystem.Collections.Generic.List<int>? to)
    {
        if (to == null) return;
        to.Clear();
        foreach (var v in from) to.Add(v);
    }
}
