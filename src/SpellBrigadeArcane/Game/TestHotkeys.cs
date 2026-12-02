namespace SpellBrigadeArcane.Game;

using System;
using System.Linq;
using SpellBrigadeArcane.Core;
using UnityEngine.InputSystem;

/// <summary>
/// Test hotkeys (config <c>Debug.TestHotkeys</c>), read every frame in a mission:
/// Ctrl+8 infuses one of the local wizard's spells with the next base element (Fire, Ice, Acid, Lightning, Dark in
/// turn) through the game's own <c>ImprovementsManager.AddSpellInfusion</c>, without the choice screen. For testing Prism.
/// Ctrl+9 drops a Health Potion 3 units in front of the wizard through the game's own <c>PickupSpawner.SpawnPickup</c>
/// (host or solo only). For testing Potion Belt.
/// </summary>
internal static class TestHotkeys
{
    private static readonly ElementType[] Elements =
        { ElementType.Fire, ElementType.Ice, ElementType.Acid, ElementType.Lightning, ElementType.Dark };

    private static bool _keyboardRead;
    private static int _next;

    public static void Update()
    {
        if (!ModConfig.TestHotkeys.Value) return;
        var first = !_keyboardRead;
        _keyboardRead = true; // before the read, so a throwing read can't write this breadcrumb every frame
        if (first) ModLog.Step("TestHotkeys: first Keyboard.current read");
        var keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed)
        {
            TaskmasterKeys(keyboard);
            return;
        }

        if (!keyboard.leftCtrlKey.isPressed && !keyboard.rightCtrlKey.isPressed) return;
        if (keyboard.digit8Key.wasPressedThisFrame) Infuse();
        else if (keyboard.digit9Key.wasPressedThisFrame) SpawnPotion();
        else if (keyboard.digit7Key.wasPressedThisFrame) HudDump.Write();
        else if (keyboard.digit6Key.wasPressedThisFrame) DumpSpells();
    }

    private static void Infuse()
    {
        var identity = MissionBonuses.Identity;
        var stats = identity == null ? null : identity.stats;
        if (stats == null)
        {
            ModLog.Info("TestHotkeys: Ctrl+8 only works in a mission, a moment after it starts.");
            return;
        }

        var element = Elements[_next % Elements.Length];
        var spells = stats.GetEquippedSpells();
        SpellType? target = null;
        // A spell takes at most two elements (None -> X -> X+Y); a third would throw inside the game.
        for (var i = 0; i < spells.Count && target == null; i++)
            if (stats.GetElement(spells[i]) == ElementType.None) target = spells[i];
        for (var i = 0; i < spells.Count && target == null; i++)
        {
            var current = stats.GetElement(spells[i]);
            if (current != element && Prism.BaseElements.Contains(current.ToString())) target = spells[i];
        }

        if (target == null)
        {
            ModLog.Info("TestHotkeys: no spell can take another infusion.");
            return;
        }

        ModLog.Step($"TestHotkeys: Ctrl+8 infusing {target.Value} with {element}");
        var manager = NetworkSingleton<ImprovementsManager>.Instance;
        if (manager == null) throw new InvalidOperationException("the game's ImprovementsManager is missing");
        manager.AddSpellInfusion(target.Value, element);
        _next++;
        ModLog.Info($"TestHotkeys: infused {target.Value} with {element}.");
    }

    private static void SpawnPotion()
    {
        var identity = MissionBonuses.Identity;
        var body = identity == null ? null : identity.currentGameplayPlayer;
        if (body == null)
        {
            ModLog.Info("TestHotkeys: Ctrl+9 only works in a mission, while your wizard is up.");
            return;
        }

        var spawner = NetworkSingleton<PickupSpawner>.Instance;
        if (spawner == null || !spawner.IsServer)
        {
            ModLog.Info("TestHotkeys: Ctrl+9 only works when you host (or play solo).");
            return;
        }

        var position = body.transform.position + new UnityEngine.Vector3(3f, 0f, 0f);
        ModLog.Step("TestHotkeys: Ctrl+9 spawning a Health Potion");
        spawner.SpawnPickup(position, UnityEngine.Quaternion.identity, spawner.HealthPickupPrefab);
        ModLog.Info("TestHotkeys: dropped a Health Potion next to you.");
    }

    /// <summary>Alt+1..Alt+0: switch one Taskmaster objective upgrade on/off for testing, and (host, no objective running) start its objective.</summary>
    private static void TaskmasterKeys(Keyboard keyboard)
    {
        foreach (var upgrade in TaskmasterRules.HotkeyOrder)
        {
            var digit = TaskmasterRules.HotkeyDigit(upgrade);
            var key = keyboard[(Key)((int)Key.Digit1 + (digit + 9) % 10)];
            if (key == null || !key.wasPressedThisFrame) continue;
            ModLog.Step($"TestHotkeys: Alt+{digit} Taskmaster {upgrade}");
            ModLog.Info("TestHotkeys: " + Taskmaster.ToggleAndStart(upgrade));
            return;
        }
    }

    /// <summary>Ctrl+6: every spell's base stats (from the game's spell configurations) to SpellBrigadeArcane-art/spells.txt.</summary>
    private static void DumpSpells()
    {
        ModLog.Step("TestHotkeys: Ctrl+6 dumping the spells' base stats");
        var configs = SpellConfigurationRepository.Get();
        var lines = new System.Collections.Generic.List<string>();
        for (var i = 0; i < configs.Count; i++)
        {
            var config = configs[i];
            if (config == null) continue;
            var parts = new System.Collections.Generic.List<string>();
            var stats = config.Stats;
            for (var j = 0; stats != null && j < stats.Count; j++)
            {
                var stat = stats[j];
                if (stat != null) parts.Add(FormattableString.Invariant($"{stat.Stat}={stat.Value:0.###}"));
            }

            lines.Add($"{config.SpellType}: {string.Join(" ", parts)}");
        }

        System.IO.Directory.CreateDirectory(ArtDump.Folder);
        var file = System.IO.Path.Combine(ArtDump.Folder, "spells.txt");
        System.IO.File.WriteAllLines(file, lines);
        ModLog.Info($"TestHotkeys: wrote {lines.Count} spell(s) to {file}");
    }
}
