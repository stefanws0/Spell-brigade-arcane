namespace SpellBrigadeArcane.Core;

using System.Collections.Generic;

/// <summary>What loading the mod's save decided.</summary>
public sealed class LoadResult
{
    public LoadResult(Progress progress, int excessGold, bool wasReset, long? stampToWrite, List<string> notes)
    {
        Progress = progress;
        ExcessGold = excessGold;
        WasReset = wasReset;
        StampToWrite = stampToWrite;
        Notes = notes;
    }

    public Progress Progress { get; }

    /// <summary>Gold to give back for levels above the max level (0 after a reset).</summary>
    public int ExcessGold { get; }

    /// <summary>The game's save was reset since ours was written; the levels were dropped.</summary>
    public bool WasReset { get; }

    /// <summary>The game-save stamp our file should carry; null if neither side knows one.</summary>
    public long? StampToWrite { get; }

    public List<string> Notes { get; }
}

public static class LoadRules
{
    /// <param name="currentStamp">The game's lastClearedSaveTimeStamp ticks; 0 or less means unknown (never a reset).</param>
    /// <param name="currentLevelsBought">
    /// Enchantment levels the game's save has bought now; negative means unknown. A changed stamp alone is not a reset:
    /// game updates re-stamp the save too (1.3.0 did). It only counts as one when the bought levels went down (or, for
    /// saves that didn't record them, are zero). Unknown keeps the old rule: any stamp change is a reset.
    /// </param>
    public static LoadResult Decide(IReadOnlyList<EnchantmentDef> defs, SaveData data, long currentStamp, int currentLevelsBought = -1)
    {
        var known = currentStamp > 0;
        var stampChanged = known && data.IsFromAnotherGameSave(currentStamp);
        var reset = stampChanged && LevelsWereTaken(data, currentLevelsBought);
        var progress = Progress.FromSave(defs, reset ? new SaveData() : data, out var excess, out var notes);
        if (stampChanged && !reset)
            notes.Add($"the game's save stamp changed but its {currentLevelsBought} bought enchantment level(s) are still there, so this is not a reset (a game update re-stamps the save); keeping the sixth tier.");
        return new LoadResult(progress, reset ? 0 : excess, reset, known ? currentStamp : data.GameSaveClearedTicks, notes);
    }

    private static bool LevelsWereTaken(SaveData data, int currentLevelsBought)
    {
        if (currentLevelsBought < 0) return true;
        return data.GameLevelsBought.HasValue ? currentLevelsBought < data.GameLevelsBought.Value : currentLevelsBought == 0;
    }
}
