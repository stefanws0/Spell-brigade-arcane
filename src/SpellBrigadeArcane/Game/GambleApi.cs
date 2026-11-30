namespace SpellBrigadeArcane;

using System;
using SpellBrigadeArcane.Game;

/// <summary>
/// Gamble's public API for other mods, called by reflection (the Trinkets mod's Lucky Coin gives an extra pull).
/// Keep the names and signatures stable.
/// </summary>
public static class GambleApi
{
    /// <summary>True while in a mission where the local wizard has Gamble (at least one pull per mission).</summary>
    public static bool CanGamble
    {
        get
        {
            try { return GambleShop.CanGamble; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>The local wizard's pulls left this mission (0 outside a Gamble mission).</summary>
    public static int PullsLeft
    {
        get
        {
            try { return CanGamble ? GambleShop.PullsLeft : 0; }
            catch (Exception) { return 0; }
        }
    }

    /// <summary>Gives the local wizard one more pull this mission; false (and nothing changes) when not <see cref="CanGamble"/>.</summary>
    public static bool AddPull(string source)
    {
        try { return GambleShop.AddPull(string.IsNullOrWhiteSpace(source) ? "another mod" : source); }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-api-addpull", $"GambleApi.AddPull failed: {ex.Message}");
            return false;
        }
    }
}
