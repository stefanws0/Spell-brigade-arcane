namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using System.Linq;
using SpellBrigadeArcane.Core;

/// <summary>
/// Gives the local wizard the sixth tier's bonuses, once per mission (a new GameplayPlayerIdentity each level; revives keep
/// it). Character stats go through the game's own network message, like the game's enchantments; Speed and Range go on
/// each equipped spell (this PC only), also on spells added later; Prism tops up Elemental Damage when a new element
/// appears. Polls twice a second; no patches.
/// </summary>
internal static class MissionBonuses
{
    private const float Interval = 0.5f;
    private const float SettleSeconds = 1f;
    private const float VerifyDelay = 1.5f;

    private static readonly HashSet<(SpellType, StatType)> SpellsDone = new();
    private static readonly List<StatType> VerifyStats = new();
    private static float _next;
    private static GameplayPlayerIdentity? _identity;
    private static int _appliedId;
    private static float _readySince = -1f;
    private static float _verifyAt = -1f;
    private static IReadOnlyList<StatBonus> _spellBonuses = Array.Empty<StatBonus>();
    private static PrismTracker? _prism;

    /// <summary>The local wizard this mission's bonuses went to, or null (lobby, or not set up yet).</summary>
    public static GameplayPlayerIdentity? Identity =>
        _identity != null && _identity.IsOwner && _appliedId != 0 && _identity.GetInstanceID() == _appliedId ? _identity : null;

    /// <summary>Alchemy's Mastery is owned (or set by TestLevels) and not cursed off this mission.</summary>
    public static bool PotionBeltActive { get; private set; }

    /// <summary>Reach's Mastery is owned (or set by TestLevels) and not cursed off this mission.</summary>
    public static bool LongShotActive { get; private set; }

    /// <summary>At least one Collector level is owned (or set by TestLevels) and not cursed off this mission: the bird flies.</summary>
    public static bool CollectorActive { get; private set; }

    /// <summary>Orbs the bird carries per trip this mission.</summary>
    public static int CollectorCapacity { get; private set; }

    /// <summary>The Collector's level this mission (0-6), for the bird's look stage.</summary>
    public static int CollectorLevel { get; private set; }

    /// <summary>The Collector's Mastery (Magpie) is owned this mission, or the self-test forces it.</summary>
    public static bool CollectorMasteryActive
    {
        get => _collectorMastery || ForceCollectorMastery;
        private set => _collectorMastery = value;
    }

    private static bool _collectorMastery;

    /// <summary>Self-test: the Collector's Mastery runs without owning it.</summary>
    public static bool ForceCollectorMastery;

    /// <summary>The Collector's level bonus on orbs the bird brings, in percent (0 without levels).</summary>
    public static float CollectorOrbPercent { get; private set; }

    /// <summary>Minionmancer's level bonus on the local player's summon and turret hits, in percent (0 without levels).</summary>
    public static float MinionDamagePercent { get; private set; }

    /// <summary>Minionmancer's Mastery (Bloodthirst) is owned this mission.</summary>
    public static bool BloodthirstActive { get; private set; }

    /// <summary>Taskmaster's level bonus on objective progress, in percent (0 without levels).</summary>
    public static float TaskmasterProgressPercent { get; private set; }

    /// <summary>Taskmaster's Mastery (every objective upgrade) is owned this mission.</summary>
    public static bool TaskmasterMasteryActive { get; private set; }

    /// <summary>Gamble's gambles for this mission (0 without levels).</summary>
    public static int GambleCharges { get; private set; }

    /// <summary>Gamble's Mastery (Loaded Dice: better odds) is owned this mission.</summary>
    public static bool LoadedDiceActive { get; private set; }

    /// <summary>What a co-op host has to know about this mission's levels to make them count (see <see cref="CoopSync"/>).</summary>
    public static CoopBonuses ForCoop() => new(
        LongShotActive && ModConfig.LongShot.Value,
        MinionDamagePercent,
        TaskmasterMasteryActive,
        TaskmasterProgressPercent,
        _spellBonuses.Select(b => new CoopSpellBonus(b.Stat, b.Amount, b.IsPercent)).ToList());

    public static void Tick(float now)
    {
        if (now < _next) return;
        _next = now + Interval;

        if (_identity == null || !_identity.IsOwner)
        {
            PotionBeltActive = false;
            LongShotActive = false;
            CollectorActive = false;
            ModLog.StepOnce("bonus-find", "MissionBonuses: first FindObjectsOfType");
            _identity = PlayerAccess.LocalIdentity();
            if (_identity == null)
            {
                Forget();
                return;
            }
        }

        var identity = _identity;
        if (identity.GetInstanceID() != _appliedId)
        {
            if (!PlayerAccess.IsSetUp(identity))
            {
                _readySince = -1f;
                return;
            }

            if (_readySince < 0f) _readySince = now;
            if (now - _readySince < SettleSeconds) return;
            if (!Begin(identity, now)) return;
        }

        if (_verifyAt >= 0f && now >= _verifyAt) Verify(identity);
        AddToNewSpells(identity);
        UpdatePrism(identity);
    }

    /// <summary>Works out and sends this mission's bonuses. False to try again next tick (our levels aren't loaded yet).</summary>
    private static bool Begin(GameplayPlayerIdentity identity, float now)
    {
        if (!ArcaneState.EnsureLoaded() || ArcaneState.Current == null) return false;
        var cursed = PlayerAccess.NoEnchantmentsCurse(); // before anything is marked: a throw here just retries next tick
        Forget();
        _appliedId = identity.GetInstanceID(); // set before sending anything: never send twice in one mission
        ModLog.Step($"MissionBonuses: giving the sixth tier's bonuses (wizard {identity.GetInstanceID()})");


        if (cursed)
        {
            ModLog.Info("MissionBonuses: the no-Enchantments curse is on, so like the game's enchantments the sixth tier gives nothing this mission.");
            return true;
        }

        // a "coming soon" enchantment gives nothing, even with levels in the save or set by TestLevels: it is locked
        var rawLevelOf = LevelSource();
        Func<ArcaneId, int> levelOf = id => ArcaneState.Def(id).ComingSoon ? 0 : rawLevelOf(id);
        var bonuses = RunBonuses.ForLevels(ArcaneState.Defs, levelOf);
        _spellBonuses = bonuses.Where(b => b.Target == BonusTarget.EverySpell).ToList();
        _prism = ArcaneState.Def(ArcaneId.Attunement).HasMastery(levelOf(ArcaneId.Attunement)) ? new PrismTracker() : null;
        PotionBeltActive = ArcaneState.Def(ArcaneId.Alchemy).HasMastery(levelOf(ArcaneId.Alchemy));
        LongShotActive = ArcaneState.Def(ArcaneId.Reach).HasMastery(levelOf(ArcaneId.Reach));
        var collectorLevel = levelOf(ArcaneId.Collector);
        CollectorActive = collectorLevel > 0;
        CollectorCapacity = CollectorRules.Capacity(collectorLevel);
        CollectorLevel = collectorLevel;
        CollectorMasteryActive = ArcaneState.Def(ArcaneId.Collector).HasMastery(collectorLevel);
        CollectorOrbPercent = RunBonuses.ModStat(ArcaneState.Defs, levelOf, CollectorRules.OrbValueStat);
        MinionDamagePercent = RunBonuses.ModStat(ArcaneState.Defs, levelOf, TierSeven.MinionDamageStat);
        BloodthirstActive = ArcaneState.Def(ArcaneId.Minionmancer).HasMastery(levelOf(ArcaneId.Minionmancer));
        TaskmasterProgressPercent = RunBonuses.ModStat(ArcaneState.Defs, levelOf, TaskmasterRules.ProgressStat);
        TaskmasterMasteryActive = ArcaneState.Def(ArcaneId.Taskmaster).HasMastery(levelOf(ArcaneId.Taskmaster));
        GambleCharges = Gamble.Charges(RunBonuses.ModStat(ArcaneState.Defs, levelOf, Gamble.ChargesStat));
        LoadedDiceActive = ArcaneState.Def(ArcaneId.Gamble).HasMastery(levelOf(ArcaneId.Gamble));

        var stats = identity.stats;
        var modifiers = new List<(StatType, float)>();
        foreach (var bonus in bonuses.Where(b => b.Target == BonusTarget.Character))
        {
            if (!TryCharacterModifier(stats, bonus, out var type, out var value)) continue;
            modifiers.Add((type, value));
            VerifyStats.Add(type);
        }

        ModLog.Info($"MissionBonuses: levels {Describe(levelOf)}; {modifiers.Count} character bonus(es) to send, " +
                    $"{_spellBonuses.Count} per-spell bonus(es), Prism {(_prism != null ? "on" : "off")}, Potion Belt {(PotionBeltActive ? "on" : "off")}, Long Shot {(LongShotActive ? "on" : "off")}, " +
                    FormattableString.Invariant($"Collector {(CollectorActive ? "on" : "off")} (orb value +{CollectorOrbPercent:0.#}%, {CollectorCapacity} per trip), ") +
                    FormattableString.Invariant($"minion Damage +{MinionDamagePercent:0.#}% (Bloodthirst {(BloodthirstActive ? "on" : "off")}), Gamble {GambleCharges} (Loaded Dice {(LoadedDiceActive ? "on" : "off")}), ") +
                    FormattableString.Invariant($"Taskmaster objective progress +{TaskmasterProgressPercent:0.#}% (Mastery {(TaskmasterMasteryActive ? "on" : "off")})."));
        if (modifiers.Count > 0)
        {
            _verifyAt = now + VerifyDelay;
            PlayerAccess.SendCharacterModifiers(modifiers);
        }

        try
        {
            if (Taskmaster.ProgressPercent > 0f || Taskmaster.Mastery) GameVfx.Prewarm(); // perf: not mid-objective
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("vfx-prewarm", $"Taskmaster: effect prewarm failed ({ex.GetType().Name}); indexing on first use instead.");
        }

        return true;
    }

    /// <summary>The levels this mission uses: [Debug] TestLevels when set, else the bought ones.</summary>
    private static Func<ArcaneId, int> LevelSource()
    {
        var text = ModConfig.TestLevelOverride.Value;
        var test = TestLevels.Parse(text, Catalog.DefaultMaxLevel, out var problems);
        foreach (var problem in problems) ModLog.Warn("MissionBonuses: [Debug] TestLevels " + problem);
        if (test.Count > 0)
        {
            ModLog.Info($"MissionBonuses: using [Debug] TestLevels '{text}' instead of the bought levels (test aid).");
            return id => test.TryGetValue(id, out var level) ? level : 0;
        }

        return ArcaneState.Current!.Level;
    }

    private static string Describe(Func<ArcaneId, int> levelOf) =>
        string.Join(", ", ArcaneState.Defs.Select(d => d.Id).Select(id => $"{id} {levelOf(id)}"));

    /// <summary>The modifier for a character bonus, checked against the wizard's own stat. False (and a warning) if it can't be given.</summary>
    private static bool TryCharacterModifier(PlayerStats stats, StatBonus bonus, out StatType type, out float value)
    {
        value = 0f;
        if (!PlayerAccess.TryStatType(bonus.Stat, out type))
        {
            ModLog.Warn($"MissionBonuses: the game has no stat '{bonus.Stat}' ({bonus.Source}); skipped.");
            return false;
        }

        var stat = PlayerAccess.CharacterStat(stats, type);
        if (stat == null)
        {
            ModLog.Warn($"MissionBonuses: {bonus.Stat} is not a character stat ({bonus.Source}); skipped.");
            return false;
        }

        var calc = PlayerAccess.Calc(stat);
        var result = RunBonuses.ModifierValue(bonus, calc, stat.BaseValue);
        if (result == null)
        {
            ModLog.Warn(FormattableString.Invariant($"MissionBonuses: can't add {bonus.Amount:0.##}{(bonus.IsPercent ? "%" : "")} to {bonus.Stat} ({calc}, base {stat.BaseValue:0.###}); skipped."));
            return false;
        }

        value = result.Value;
        ModLog.Info(FormattableString.Invariant($"MissionBonuses: {bonus.Source}: {bonus.Stat} +{value:0.###} ({calc}); before: {PlayerAccess.CharacterValue(stats, type):0.###}"));
        return true;
    }

    /// <summary>Once, after the game's message had time to arrive: the character values now (they should have risen).</summary>
    private static void Verify(GameplayPlayerIdentity identity)
    {
        _verifyAt = -1f;
        var stats = identity.stats;
        if (stats == null) return;
        foreach (var type in VerifyStats.Distinct())
            ModLog.Info(FormattableString.Invariant($"MissionBonuses: after the game's message: {type} = {PlayerAccess.CharacterValue(stats, type):0.###}"));
    }

    /// <summary>Speed and Range on every equipped spell that hasn't had them yet this mission.</summary>
    private static void AddToNewSpells(GameplayPlayerIdentity identity)
    {
        if (_spellBonuses.Count == 0) return;
        var stats = identity.stats;
        if (stats == null) return;
        var spells = stats.GetEquippedSpells();
        if (spells == null) return;
        for (var i = 0; i < spells.Count; i++)
        {
            var spell = spells[i];
            foreach (var bonus in _spellBonuses)
            {
                if (!PlayerAccess.TryStatType(bonus.Stat, out var type))
                {
                    ModLog.WarnOnce("bonus-stat-" + bonus.Stat, $"MissionBonuses: the game has no stat '{bonus.Stat}'; {bonus.Source} skipped.");
                    continue;
                }

                if (!SpellsDone.Add((spell, type))) continue; // before the call: a throw never leads to a second add
                var before = PlayerAccess.SpellValue(stats, spell, type);
                var added = PlayerAccess.AddSpellBonus(stats, spell, type, bonus);
                if (added == null)
                    ModLog.Debug($"MissionBonuses: {spell} has no usable {bonus.Stat}; {bonus.Source} skipped for it.");
                else
                    ModLog.Info(FormattableString.Invariant($"MissionBonuses: {spell} {bonus.Stat} {before:0.###} -> {PlayerAccess.SpellValue(stats, spell, type):0.###} ({bonus.Source}, +{added.Value:0.###})"));
            }
        }
    }

    /// <summary>Prism: counts the different base elements on the equipped spells and sends the top-up when it grows.</summary>
    private static void UpdatePrism(GameplayPlayerIdentity identity)
    {
        if (_prism == null) return;
        var stats = identity.stats;
        if (stats == null) return;
        var spells = stats.GetEquippedSpells();
        if (spells == null) return;
        var elements = new List<string>();
        for (var i = 0; i < spells.Count; i++) elements.Add(stats.GetElement(spells[i]).ToString());
        var count = Prism.DistinctBaseElements(elements);
        var add = _prism.Update(count);
        if (!(add > 0f)) return;

        ModLog.StepOnce("bonus-prism", "MissionBonuses: first Prism top-up");
        var bonus = new StatBonus("ElementStrengthMultiplier", add, true, BonusTarget.Character, $"Prism ({count} element(s))");
        if (!TryCharacterModifier(stats, bonus, out var type, out var value))
        {
            ModLog.Warn(FormattableString.Invariant($"MissionBonuses: this Prism step ({add:0.##}%) could not be given this mission."));
            return;
        }

        PlayerAccess.SendCharacterModifiers(new[] { (type, value) });
        ModLog.Info(FormattableString.Invariant($"MissionBonuses: Prism is now +{_prism.Applied:0}% Elemental Damage ({string.Join(", ", elements)})."));
    }

    /// <summary>Drops the mission state (left the mission, or a new one starts).</summary>
    private static void Forget()
    {
        if (_appliedId != 0) ModLog.Info("MissionBonuses: mission over.");
        _appliedId = 0;
        _readySince = -1f;
        _verifyAt = -1f;
        _spellBonuses = Array.Empty<StatBonus>();
        _prism = null;
        PotionBeltActive = false;
        LongShotActive = false;
        CollectorActive = false;
        CollectorCapacity = 0;
        CollectorLevel = 0;
        CollectorMasteryActive = false;
        CollectorOrbPercent = 0f;
        MinionDamagePercent = 0f;
        BloodthirstActive = false;
        GambleCharges = 0;
        LoadedDiceActive = false;
        TaskmasterProgressPercent = 0f;
        TaskmasterMasteryActive = false;
        SpellsDone.Clear();
        VerifyStats.Clear();
    }
}
