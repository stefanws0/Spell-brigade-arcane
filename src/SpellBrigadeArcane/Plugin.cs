namespace SpellBrigadeArcane;

using BepInEx;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

/// <summary>BepInEx entry point: sets up logging and config and injects <see cref="ArcaneRunner"/>.</summary>
[BepInPlugin(Guid, Name, Version)]
[BepInDependency("com.stefanws0.spellbrigadetestkit", BepInDependency.DependencyFlags.SoftDependency)]
public class Plugin : BasePlugin
{
    public const string Guid = "com.stefanws0.spellbrigadearcane";
    public const string Name = "SpellBrigadeArcane";
    public const string Version = "0.7.5";

    /// <summary>For the mod's one patch (Long Shot). Nothing is patched at load.</summary>
    public static Harmony Harmony { get; private set; } = null!;

    public override void Load()
    {
        ModLog.Init(Log);
        Harmony = new Harmony(Guid);
        ModLog.Step("Load: config");
        ModConfig.Init(Config);
        ModLog.Step("Load: registering ArcaneRunner");
        ArcaneRunner.Instance = AddComponent<ArcaneRunner>();
        Game.KitSelfTest.Register(); // Gamble's steps for the Test Kit's hands-free self-test, when the kit is there
        Game.TaskmasterSelfTest.Register(); // Taskmaster objective upgrade steps (orders 900-985)
        Game.Spawned.Install(); // perf: live lists of summons, turret spells and potions instead of level searches
        ModLog.Step("Load: done");
        ModLog.Info($"{Name} {Version} loaded. Scan: {(ModConfig.Scan.Value ? "ON" : "off")}.");
    }
}
