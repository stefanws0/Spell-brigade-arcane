namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using SpellBrigadeArcane.Core;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Taskmaster Hunt, golden frenzy (Stefan 12-02): killing the golden hunt target gives the wizard faster attacks and
/// move speed for a while, shown as a gold circle under the wizard. Runs on every PC for its own wizard (the stats are
/// the game's character modifiers, added with <c>AddCharacterStatModifier</c> and taken off again, as the Elements
/// mod's Stoneskin does), so in co-op each player with the upgrade gets it from the same kill.
/// </summary>
internal static class Frenzy
{
    private static readonly List<StaticStatModifier> Applied = new();
    private static PlayerStats? _owner;
    private static float _until = -1f;
    private static GameObject? _aura;

    /// <summary>Self-test: frenzies started, and whether one runs now.</summary>
    public static int Started;
    public static bool Active => _until > 0f;
    public static float EndsAt => _until;

    public static void Start(float _)
    {
        var now = Time.time; // game time: a paused level-up shop doesn't eat the frenzy
        var stats = Stats();
        if (stats == null) return;
        Started++;
        var fresh = !Active;
        _until = now + TaskmasterRules.FrenzySeconds; // a second kill during a frenzy restarts the clock
        if (fresh) Apply(stats);
        var at = Taskmaster.PlayerPosition();
        if (at != null)
        {
            if (GameVfx.Play(GameVfx.Shockwave, at.Value, 6f, 1.5f, TaskFx.Gold, true, GameVfx.ShockwaveDrops) == null)
                TaskFx.Ring(at.Value, 0.5f, 6f, 0.6f, TaskFx.Gold, 0.4f);
            GameVfx.Play(GameVfx.Burst, at.Value + Vector3.up * 0.5f, 3f, 1.5f, TaskFx.Gold, true);
            CueSound.Play(CueSound.Frenzy, at.Value);
        }

        if (_aura == null)
        {
            var copy = GameVfx.Copy(GameVfx.MagicCircle, TaskFx.Gold, true);
            if (copy != null) _aura = GameVfx.Show(copy, (at ?? Vector3.zero) + Vector3.up * 0.05f, TaskmasterRules.FrenzyAuraRadius, 0f, true);
        }

        _auraScale = _aura != null ? _aura.transform.localScale : Vector3.one;
        _nextRipple = Time.time + 0.2f;
        FrenzyBuffIcon.Show(_until - now, TaskFx.Gold);
        ModLog.Info(FormattableString.Invariant($"Taskmaster: golden frenzy for {TaskmasterRules.FrenzySeconds:0} s (+{TaskmasterRules.FrenzyFireRatePercent:0}% fire rate, +{TaskmasterRules.FrenzyMovePercent:0}% move speed; {Applied.Count} modifier(s))."));
    }

    public static void Update(float _)
    {
        if (!Active) return;
        var now = Time.time;
        var stats = Stats();
        if (stats == null || now >= _until)
        {
            Stop(stats);
            return;
        }

        var left = _until - now;
        FrenzyBuffIcon.Tick(left);
        var at = Taskmaster.PlayerPosition();
        if (_aura != null)
        {
            // 12-03: the circle now turns and breathes, and gold ripples run out from under the wizard
            if (at != null) _aura.transform.position = at.Value + Vector3.up * 0.05f;
            _aura.transform.rotation = Quaternion.Euler(0f, now * TaskmasterRules.FrenzySpinDegrees % 360f, 0f);
            _aura.transform.localScale = _auraScale * (1f + TaskmasterRules.FrenzyBreath * Mathf.Sin(now * Mathf.PI * 2f * TaskmasterRules.FrenzyBreathHz));
            // the last 2 s it blinks, so the end doesn't come out of nowhere
            _aura.SetActive(left > 2f || Mathf.Repeat(left * 4f, 1f) > 0.35f);
        }

        if (at != null && now >= _nextRipple && left > 0.5f)
        {
            _nextRipple = now + TaskmasterRules.FrenzyRippleSeconds;
            Ripples++;
            TaskFx.Ring(at.Value + Vector3.up * 0.06f, TaskmasterRules.FrenzyAuraRadius * 0.35f, TaskmasterRules.FrenzyAuraRadius * 1.25f, 0.75f, TaskFx.Gold, 0.22f);
        }
    }

    private static Vector3 _auraScale = Vector3.one;
    private static float _nextRipple;

    /// <summary>Self-test: gold ripples sent out from under the wizard.</summary>
    public static int Ripples;

    /// <summary>Ends a frenzy now (its time ran out, the mission ended, or the self-test cleans up).</summary>
    public static void Stop(PlayerStats? stats = null)
    {
        _until = -1f;
        FrenzyBuffIcon.Hide();
        if (_aura != null) Object.Destroy(_aura);
        _aura = null;
        stats ??= Stats();
        try
        {
            if (stats != null && _owner != null && stats.Pointer == _owner.Pointer)
                foreach (var m in Applied) stats.RemoveCharacterStatModifier(m);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("frenzy-remove", $"Taskmaster: removing the frenzy bonus failed ({ex.GetType().Name}: {ex.Message}).");
        }

        if (Applied.Count > 0) ModLog.Info("Taskmaster: golden frenzy over.");
        Applied.Clear();
    }

    private static PlayerStats? Stats()
    {
        var identity = Taskmaster.Identity;
        var stats = identity == null ? null : identity.stats;
        if (stats == null || _owner == null || stats.Pointer != _owner.Pointer)
        {
            // new mission or no wizard: the old stats object (and our modifiers on it) is gone
            Applied.Clear();
            if (_owner != null && stats != null && stats.Pointer != _owner.Pointer) _until = -1f;
            _owner = stats;
        }

        return stats;
    }

    private static void Apply(PlayerStats stats)
    {
        Add(stats, StatType.FireRate, TaskmasterRules.FrenzyFireRatePercent);
        Add(stats, StatType.MovementSpeed, TaskmasterRules.FrenzyMovePercent);
    }

    private static void Add(PlayerStats stats, StatType type, float percent)
    {
        try
        {
            var stat = PlayerAccess.CharacterStat(stats, type);
            if (stat == null)
            {
                ModLog.WarnOnce("frenzy-" + type, $"Taskmaster: the wizard has no {type} stat; the frenzy skips it.");
                return;
            }

            var value = RunBonuses.ModifierValue(new StatBonus(type.ToString(), percent, true, default, "Golden frenzy"), PlayerAccess.Calc(stat), stat.BaseValue);
            if (value == null)
            {
                ModLog.WarnOnce("frenzy-calc-" + type, $"Taskmaster: {type} uses {stat.StatCalculationType}; the frenzy skips it.");
                return;
            }

            var before = PlayerAccess.CharacterValue(stats, type);
            var m = new StaticStatModifier();
            m.StatType = type;
            m.Value = value.Value;
            stats.AddCharacterStatModifier(m);
            Applied.Add(m);
            if (Started <= 2)
                ModLog.Info(FormattableString.Invariant($"Taskmaster: frenzy {type} {before:0.##} -> {PlayerAccess.CharacterValue(stats, type):0.##} (modifier {value.Value:0.##}, {stat.StatCalculationType})."));
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("frenzy-add-" + type, $"Taskmaster: adding the frenzy {type} bonus failed ({ex.GetType().Name}: {ex.Message}).");
        }
    }
}
