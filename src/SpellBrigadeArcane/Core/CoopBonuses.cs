namespace SpellBrigadeArcane.Core;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>
/// What a co-op client tells the host about its Arcane Row levels this mission (unit-tested, no game types). The game
/// runs every player's spells on every PC and only the host's copy really damages enemies, so the host has to know a
/// joining player's Long Shot, Minionmancer, per-spell Speed/Range and Taskmaster to make them count.
/// Text form: "A1;L=1;M=12.5;T=1;P=25;S=Speed:30:1,Range:30:1" (invariant numbers).
/// </summary>
public sealed record CoopBonuses(bool LongShot, float MinionPercent, bool TaskmasterMastery, float TaskmasterPercent,
    IReadOnlyList<CoopSpellBonus> SpellBonuses)
{
    public const string Protocol = "A1";
    private const float MaxPercent = 500f;

    public static readonly CoopBonuses None = new(false, 0f, false, 0f, Array.Empty<CoopSpellBonus>());

    public bool HasTaskmaster => TaskmasterMastery || TaskmasterPercent > 0f;

    public bool Any => LongShot || MinionPercent > 0f || HasTaskmaster || SpellBonuses.Count > 0;

    public string Encode()
    {
        var spells = string.Join(",", SpellBonuses.Select(b =>
            string.Create(CultureInfo.InvariantCulture, $"{b.Stat}:{b.Amount:0.###}:{(b.IsPercent ? 1 : 0)}")));
        return string.Create(CultureInfo.InvariantCulture,
            $"{Protocol};L={(LongShot ? 1 : 0)};M={MinionPercent:0.###};T={(TaskmasterMastery ? 1 : 0)};P={TaskmasterPercent:0.###};S={spells}");
    }

    /// <summary>Null for anything that isn't this protocol or doesn't parse. Numbers are clamped: a message never makes a hit absurd.</summary>
    public static CoopBonuses? Decode(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > 512) return null;
        var parts = text.Split(';');
        if (parts.Length < 2 || parts[0] != Protocol) return null;
        bool longShot = false, mastery = false;
        float minion = 0f, progress = 0f;
        var spells = new List<CoopSpellBonus>();
        for (var i = 1; i < parts.Length; i++)
        {
            var eq = parts[i].IndexOf('=');
            if (eq <= 0) return null;
            var key = parts[i].Substring(0, eq);
            var value = parts[i].Substring(eq + 1);
            switch (key)
            {
                case "L": longShot = value == "1"; break;
                case "T": mastery = value == "1"; break;
                case "M":
                    if (!Number(value, out minion)) return null;
                    break;
                case "P":
                    if (!Number(value, out progress)) return null;
                    break;
                case "S":
                    foreach (var item in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var f = item.Split(':');
                        if (f.Length != 3 || f[0].Length == 0 || f[0].Length > 40 || !Number(f[1], out var amount)) return null;
                        if (spells.Count < 8) spells.Add(new CoopSpellBonus(f[0], amount, f[2] == "1"));
                    }

                    break;
            }
        }

        return new CoopBonuses(longShot, minion, mastery, progress, spells);
    }

    private static bool Number(string text, out float value)
    {
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || !float.IsFinite(value)) return false;
        value = Math.Clamp(value, 0f, MaxPercent);
        return true;
    }
}

/// <summary>One per-spell bonus (Speed or Range): the stat's game name, the amount, and whether it is a percentage.</summary>
public sealed record CoopSpellBonus(string Stat, float Amount, bool IsPercent);
