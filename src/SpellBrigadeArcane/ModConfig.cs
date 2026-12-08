namespace SpellBrigadeArcane;

using BepInEx.Configuration;

/// <summary>The mod's entries in BepInEx/config/com.stefanws0.spellbrigadearcane.cfg.</summary>
internal static class ModConfig
{
    public static ConfigEntry<bool> LongShot { get; private set; } = null!;

    public static ConfigEntry<bool> Scan { get; private set; } = null!;

    public static ConfigEntry<bool> UnlockRow { get; private set; } = null!;

    public static ConfigEntry<bool> DumpArt { get; private set; } = null!;

    public static ConfigEntry<string> TestLevelOverride { get; private set; } = null!;

    public static ConfigEntry<bool> TestHotkeys { get; private set; } = null!;
    public static ConfigEntry<bool> HeapTrace { get; private set; } = null!;

    public static ConfigEntry<float> BirdYaw { get; private set; } = null!;

    public static ConfigEntry<string> GambleKey { get; private set; } = null!;
    public static ConfigEntry<float> GambleVolume { get; private set; } = null!;
    public static ConfigEntry<float> CueVolume { get; private set; } = null!;

    public static ConfigEntry<bool> GambleCaptures { get; private set; } = null!;

    public static void Init(ConfigFile config)
    {
        LongShot = config.Bind("General", "LongShot", true,
            "Long Shot (Reach's Mastery) changes the game's damage code with one small patch. Turn this off if a game " +
            "update makes it misbehave; the rest of the mod keeps working.");

        Scan = config.Bind("Debug", "Scan", false,
            "Write BepInEx/SpellBrigadeArcane-scan.txt (the previous one is kept as ...-scan.prev.txt): the Enchantments screen " +
            "(scanned up to 3 times per session, each time it opens), the enchantments you hover, and your wizard's stats " +
            "(once per mission, max 5). Read-only development aid.");

        UnlockRow = config.Bind("Debug", "UnlockRow", false,
            "Open the sixth tier without the 12 Masteries it normally needs (for testing). Buying spends real gold; " +
            "middle-click a sixth-tier enchantment (or use the game's Refund All) to get it back.");

        DumpArt = config.Bind("Debug", "DumpArt", false,
            "Write the game's enchantment icons and how the Enchantments screen draws them to BepInEx/SpellBrigadeArcane-art/ " +
            "(each time the screen has been open 1.5 s, max 3 times per session). Read-only development aid.");

        TestLevelOverride = config.Bind("Debug", "TestLevels", "",
            "Test aid: missions use these levels instead of the ones you bought, e.g. \"Volley=6, Alchemy=6\" (6 = with " +
            "its Mastery). Costs no gold and changes no save. Leave empty to play normally.");

        TestHotkeys = config.Bind("Debug", "TestHotkeys", false,
            "Test aid: in a mission, Ctrl+8 infuses one of your Spells with the next element (Fire, Ice, Acid, Lightning, " +
            "Dark in turn), without the choice screen; Ctrl+9 drops a Health Potion next to you (host or solo).");

        HeapTrace = config.Bind("Debug", "HeapTrace", false,
            "Perf aid: logs every 30 s how much of the game's heap each part of this mod's frame update fills.");

        BirdYaw = config.Bind("General", "BirdYaw", 0f,
            "Turns the Collector's bird model by this many degrees, for a model in plugins/SpellBrigadeArcane/birds/ that " +
            "flies sideways or backwards (try 90, 180 or -90).");

        GambleKey = config.Bind("General", "GambleKey", "G",
            "Gamble (tier 7): this key pulls the slot machine lever on a level-up, besides clicking it. A key " +
            "name from Unity's Input System (G, H, F1, ...); leave empty for clicking only.");

        GambleVolume = config.Bind("General", "GambleVolume", 0.8f,
            "Gamble (tier 7): volume of the slot machine sounds (lever, reels, results), 0 to 1; 0 = silent.");

        CueVolume = config.Bind("General", "CueVolume", 0.8f,
            "Collector and Taskmaster (tier 7): volume of their sound cues (bird dive and mark, golden frenzy, crab kick, " +
            "circle pulse, altar lure, charmed mushroom), 0 to 1; 0 = silent. They are the game's own sounds.");

        GambleCaptures = config.Bind("Debug", "GambleCaptures", false,
            "Test aid: screenshots of the first 3 slot machine pulls each session (at the pull, mid-spin and as each reel " +
            "lands) in BepInEx/ArcaneCaptures/.");
    }
}
