namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using SpellBrigadeArcane.Core;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Collector Mastery (Magpie, Stefan 12-02): the bird dives onto elites and bosses and marks them. While marked, every
/// hit from this PC's wizard on them is a critical hit (TierSevenHook raises the hit's crit chance for that one call).
/// The mark shows as the game's magic circle in gold under the enemy. As a co-op client only the popup changes, like
/// the other damage enchantments.
/// </summary>
internal static class BirdMark
{
    private sealed class Mark
    {
        public Enemy Enemy = null!;
        public EnemyHealthContainer Health = null!;
        public float Until;
        public GameObject? Circle;
        public float Size;
    }

    private static readonly Dictionary<IntPtr, Mark> Marks = new();
    private static readonly List<IntPtr> Gone = new();

    /// <summary>Self-test: marks made, crits forced.</summary>
    public static int Made, Crits;

    public static bool Any => Marks.Count > 0;

    public static bool IsMarked(EnemyHealthContainer health) => Marks.TryGetValue(health.Pointer, out var m) && m.Until > Time.time;

    public static void Add(Enemy enemy, EnemyHealthContainer health)
    {
        var until = Time.time + CollectorRules.MarkSeconds;
        if (Marks.TryGetValue(health.Pointer, out var old))
        {
            old.Until = until;
            return;
        }

        var size = Size(enemy);
        var mark = new Mark { Enemy = enemy, Health = health, Until = until, Size = size };
        var copy = GameVfx.Copy(GameVfx.MagicCircle, TaskFx.Gold, true);
        if (copy != null) mark.Circle = GameVfx.Show(copy, enemy.transform.position + Vector3.up * 0.05f, size, 0f, true);
        Marks[health.Pointer] = mark;
        Made++;
        var at = enemy.transform.position;
        CueSound.Play(CueSound.BirdMark, at);
        if (GameVfx.Play(GameVfx.LightningHit, at + Vector3.up * 0.5f, size * 1.2f, 1f, TaskFx.Gold, true) == null)
            TaskFx.Ring(at, 0.4f, size * 1.5f, 0.4f, TaskFx.Gold, 0.25f);
        GameVfx.Play(GameVfx.Burst, at + Vector3.up * 0.5f, size * 1.4f, 1.2f, TaskFx.Gold, true);
        if (Made <= 3) ModLog.Info(FormattableString.Invariant($"Collector: the bird marked {enemy.EnemyType} for {CollectorRules.MarkSeconds:0} s (every hit crits)."));
    }

    public static void Update()
    {
        if (Marks.Count == 0) return;
        var now = Time.time;
        Gone.Clear();
        foreach (var (key, m) in Marks)
        {
            var dead = m.Enemy == null || m.Enemy.WasCollected || m.Health == null || m.Health.WasCollected || !(m.Health.CurrentHealth > 0f);
            if (dead || now >= m.Until)
            {
                Gone.Add(key);
                continue;
            }

            if (m.Circle == null) continue;
            var p = m.Enemy.transform.position;
            m.Circle.transform.position = new Vector3(p.x, p.y + 0.05f, p.z);
            var left = m.Until - now;
            m.Circle.SetActive(left > 1f || Mathf.Repeat(left * 5f, 1f) > 0.35f); // blinks out in the last second
        }

        foreach (var key in Gone)
        {
            if (Marks[key].Circle != null) Object.Destroy(Marks[key].Circle);
            Marks.Remove(key);
        }
    }

    public static void Clear()
    {
        foreach (var m in Marks.Values)
            if (m.Circle != null) Object.Destroy(m.Circle);
        Marks.Clear();
    }

    /// <summary>The nearest living elite or boss within reach of a spot, or null.</summary>
    public static (Enemy Enemy, EnemyHealthContainer Health)? Nearest(Vector3 from, float reach)
    {
        (Enemy, EnemyHealthContainer)? best = null;
        var bestDistance = float.MaxValue;
        foreach (var (enemy, health, distance) in TaskUpgrades.EnemiesNear(from, reach))
        {
            if (!TaskUpgrades.Tough(enemy, health) || IsMarked(health) || distance >= bestDistance) continue;
            best = (enemy, health);
            bestDistance = distance;
        }

        return best;
    }

    /// <summary>The enemy's ground radius from its renderers, 1..6.</summary>
    private static float Size(Enemy enemy)
    {
        var radius = 1f;
        foreach (var r in enemy.GetComponentsInChildren<Renderer>())
        {
            if (r == null || !r.enabled || r.TryCast<ParticleSystemRenderer>() != null) continue;
            var e = r.bounds.extents;
            radius = Math.Max(radius, Math.Max(e.x, e.z));
        }

        return Math.Min(radius, 6f);
    }
}
