namespace SpellBrigadeArcane.Game;

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using SpellBrigadeArcane.Core;
using UnityEngine;

/// <summary>
/// Gamble's steps for the Test Kit's hands-free self-test (Test Kit 0.3.0+, found by reflection, no reference): with the
/// level-up shop held open (orders 600-694) it checks the lever sits beside the cards and stays put on hover, pulls with
/// the lever and with the key, and checks every card landed one rarity up or down and was swapped. Without the kit (or
/// outside an armed self-test) nothing here runs.
/// </summary>
internal static class KitSelfTest
{
    private const string Mod = "Gamble";
    private static Type? _api;
    private static PropertyInfo? _active;

    public static bool Active
    {
        get
        {
            try
            {
                return _active != null && (bool)_active.GetValue(null)!;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>Called once the kit has loaded (soft dependency); logs and carries on without it.</summary>
    public static void Register()
    {
        try
        {
            _api = Type.GetType("SpellBrigadeTestKit.SelfTestApi, SpellBrigadeTestKit");
            if (_api == null) return;
            _active = _api.GetProperty("Active");
            var add = _api.GetMethod("AddStep");
            if (add == null) return;
            add.Invoke(null, new object[] { Mod, "lever beside the cards", 600, (Func<IEnumerator>)LeverPlaced });
            add.Invoke(null, new object[] { Mod, "lever stays put on hover", 605, (Func<IEnumerator>)LeverStaysPut });
            add.Invoke(null, new object[] { Mod, "pull with the lever", 610, (Func<IEnumerator>)(() => PullAndCheck(true)) });
            add.Invoke(null, new object[] { Mod, "pull with the key", 640, (Func<IEnumerator>)(() => PullAndCheck(false)) });
            // two forced pulls so every outcome gets a still: everything loses (Commons turn into duds), then everything wins
            add.Invoke(null, new object[] { Mod, "losing pull (duds)", 660, (Func<IEnumerator>)(() => Forced(0.999, "lose")) });
            add.Invoke(null, new object[] { Mod, "winning pull (jackpot)", 680, (Func<IEnumerator>)(() => Forced(0.0, "jackpot")) });
            ModLog.Info("KitSelfTest: Gamble self-test steps registered with the Test Kit.");
        }
        catch (Exception ex)
        {
            ModLog.Warn($"KitSelfTest: can't register with the Test Kit ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    private static void Capture(string label) => _api?.GetMethod("Capture")?.Invoke(null, new object[] { Mod, label });

    private static bool Check(bool ok, string what) =>
        _api?.GetMethod("Check")?.Invoke(null, new object[] { Mod, ok, what }) is true;

    private static void Mark(string text) => _api?.GetMethod("Mark")?.Invoke(null, new object[] { Mod, text });

    private static readonly string[] Names = { "Common", "Rare", "Epic", "Legendary" };

    private static Vector2 _leverPos;
    private static Vector3 _leverScale;

    private static IEnumerator LeverPlaced()
    {
        yield return (Func<bool>)(() => GambleShop.LeverReady);
        yield return 0.5f;
        Capture("shop-with-lever");
        // tier 7 sells Collector, Gamble and (from 0.7.0) Taskmaster; Minionmancer is locked and gives nothing
        Check(ArcaneState.Def(ArcaneId.Minionmancer).ComingSoon && !ArcaneState.Def(ArcaneId.Taskmaster).ComingSoon,
            "Minionmancer is locked (coming soon), Taskmaster is for sale");
        Check(MissionBonuses.MinionDamagePercent == 0f && !MissionBonuses.BloodthirstActive,
            FormattableString.Invariant($"locked Minionmancer gives nothing (minion Damage +{MissionBonuses.MinionDamagePercent:0.#}%, Bloodthirst {MissionBonuses.BloodthirstActive})"));
        Check(MissionBonuses.CollectorActive && MissionBonuses.GambleCharges > 0, "Collector and Gamble still work");
        Check(IconSprites.Icon(ArcaneId.Collector) != null && IconSprites.Glow(ArcaneId.Collector) != null
              && IconSprites.Icon(ArcaneId.Gamble) != null && IconSprites.Glow(ArcaneId.Gamble) != null,
            "Collector and Gamble have their own emblems and Mastered glows");
        var pullsBefore = GambleApi.PullsLeft;
        Check(GambleApi.CanGamble && GambleApi.AddPull("self-test") && GambleApi.PullsLeft == pullsBefore + 1,
            $"GambleApi.AddPull gives one more pull ({pullsBefore} -> {GambleApi.PullsLeft})");
        if (!Check(GambleShop.LeverAndCards(out var cards, out var lever), "lever and cards found")) yield break;
        Mark(FormattableString.Invariant(
            $"cards x {cards.MinX:0}..{cards.MaxX:0}, y {cards.MinY:0}..{cards.MaxY:0}; lever x {lever.MinX:0}..{lever.MaxX:0}, y {lever.MinY:0}..{lever.MaxY:0}"));
        Check(lever.MinX >= cards.MaxX - 4f, "lever is right of the rightmost card, not over it");
        Check(lever.MinX - cards.MaxX < cards.Width * 0.15f, "lever is close to the rightmost card");
        Check(lever.CentreY > cards.MinY && lever.CentreY < cards.MaxY, "lever is level with the cards");
        Check(lever.Height > cards.Height * 0.5f && lever.Height < cards.Height * 1.05f, "lever is about as tall as the cards");
        var rect = GambleShop.LeverRect!;
        _leverPos = rect.anchoredPosition;
        _leverScale = rect.localScale;
    }

    private static IEnumerator LeverStaysPut()
    {
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        var rect = GambleShop.LeverRect;
        if (!Check(panel != null && rect != null && panel.activeImprovementCards.Count > 0, "shop and lever there")) yield break;
        var card = panel!.activeImprovementCards[panel.activeImprovementCards.Count - 1];
        var scale = card.transform.localScale;
        card.transform.localScale = scale * 1.15f; // what hovering does to a card
        yield return 0.4f;
        var moved = (rect!.anchoredPosition - _leverPos).magnitude;
        var grew = Math.Abs(rect.localScale.x - _leverScale.x);
        card.transform.localScale = scale;
        Check(moved < 1f && grew < 0.01f, FormattableString.Invariant($"lever didn't move ({moved:0.#}) or grow ({grew:0.###}) with a grown card"));
    }

    private static IEnumerator Forced(double roll, string tag)
    {
        GambleShop.ForcedRoll = roll;
        try
        {
            var inner = PullAndCheck(false, tag);
            while (inner.MoveNext()) yield return inner.Current;
        }
        finally
        {
            GambleShop.ForcedRoll = null;
        }

        var toast = GambleShop.LastToast ?? "";
        // r28: JACKPOT is for a clean sweep of at least three cards (or a x1.5 with no losses); a two-card shop that wins
        // both says "2 up", by design (Gamble.Summary)
        var cards = 0;
        var x15 = false;
        foreach (var pull in GambleShop.LastPull)
        {
            cards++;
            if (pull.Outcome.Won && pull.Outcome.ValueMultiplier > 1f) x15 = true;
        }

        var sweep = roll < 0.5 && (cards >= 3 || x15);
        if (roll < 0.5 && !sweep) Mark($"only {cards} card(s) won, no x1.5: no JACKPOT by the rule ({toast})");
        if (sweep) Check(toast.StartsWith("JACKPOT", StringComparison.Ordinal), $"a pull where every card wins says JACKPOT ({toast})");
        if (sweep) Check(GambleFx.CoinSpinFrames == 16, $"jackpot coins play the Meshy coin spin ({GambleFx.CoinSpinFrames} frames)");
        else Check(!toast.Contains("JACKPOT"), $"a pull that isn't a clean sweep doesn't say JACKPOT ({toast})");
    }

    private static IEnumerator PullAndCheck(bool lever, string? name = null)
    {
        // the cards must have finished flying in (a pull skips cards still animating)
        yield return (Func<bool>)(() => GambleShop.CanPull);
        yield return 0.5f;
        var before = GambleShop.PullsLeft;
        var soundsBefore = GambleSound.Played;
        var soundFailsBefore = GambleSound.Failed;
        var fxBefore = GambleFx.Spawned;
        var pulled = lever ? GambleShop.ClickLever() : GambleShop.PressKey();
        if (!Check(pulled, lever ? "lever click starts a pull" : "key press starts a pull")) yield break;
        yield return null;
        Check(GambleShop.Spinning, "reels spinning");
        Check(GambleShop.PullsLeft == before - 1, $"one pull spent ({before} -> {GambleShop.PullsLeft})");
        Check(GambleShop.LastToast == null, $"last pull's summary gone once the next pull starts ({GambleShop.LastToast ?? "none"})");
        var tag = name ?? (lever ? "lever" : "key");
        // Watch the whole spin every frame: the real card must stay invisible under its reel and every face part
        // outside the window must be clipped. Shots at 0.4 s, 1.0 s and 2.2 s (left reel landed, others spinning).
        var start = Time.unscaledTime;
        // reels latch at their stop time and land 0.15 s later: shots just after each landing (the stamp is up),
        // one mid-dip on the first, and the last reel's hold when it is teased
        var stops = GambleShop.StopTimes;
        var land = 0.15f;
        var list = new List<(float, string)> { (0.4f, "-spinning-early"), (1.0f, "-spinning-late") };
        if (stops.Count > 0) list.Add((stops[0] + 0.07f, "-first-latching"));
        if (stops.Count > 0) list.Add((stops[0] + land + 0.12f, "-first-landed"));
        if (stops.Count > 0) list.Add((stops[0] + land + 0.45f, "-first-landed-b"));
        if (stops.Count > 1) list.Add((stops[1] + land + 0.12f, "-second-landed"));
        if (stops.Count > 2) list.Add((stops[^1] - 0.3f, "-last-reel-spinning"));
        if (stops.Count > 2) list.Add((stops[^1] + land + 0.12f, "-third-landed"));
        if (stops.Count > 0) list.Add((stops[^1] + land + 0.6f, "-summary"));
        list.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        var shots = list.ToArray();
        Mark("reels stop at " + string.Join(", ", stops.ConvertAll(x => x.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture))) + " s");
        if (stops.Count >= 3)
            Check(stops[2] - stops[1] > stops[1] - stops[0], "the last reel spins longest (anticipation)");
        var next = 0;
        GambleShop.Audit = new GambleShop.AuditStats(); // filled every spinning frame after the game's own updates
        while (GambleShop.Spinning && Time.unscaledTime - start < 20f)
        {
            if (next < shots.Length && Time.unscaledTime - start >= shots[next].Item1)
            {
                Capture(tag + shots[next].Item2);
                next++;
            }

            yield return null;
        }

        var a = GambleShop.Audit;
        Mark($"spin watched over {a.Frames} frames; {a.BadFrames} with something wrong{(a.Example.Length > 0 ? " (first: " + a.Example + ")" : "")}");
        Check(a.Frames > 30, $"spin frames were watched ({a.Frames})");
        Check(a.MaxShowing == 0, $"real card hidden under its reel the whole spin (max {a.MaxShowing} card parts showing)");
        Check(a.MaxOutside == 0, $"reel faces stay inside the card the whole spin (max {a.MaxOutside} parts outside)");
        Check(a.MaxCanvases == 0, $"no nested Canvas on the reel faces (max {a.MaxCanvases})");
        var sounds = GambleSound.Played - soundsBefore;
        Mark($"sounds started this pull: {sounds}; failed: {GambleSound.Failed - soundFailsBefore}{(GambleSound.LastError.Length > 0 ? " (last error: " + GambleSound.LastError + ")" : "")}; effects: {GambleFx.Spawned - fxBefore} particles");
        Check(GambleSound.Failed == soundFailsBefore, "every slot sound played (no FMOD errors)");
        Check(sounds >= 3 + 2 * GambleShop.LastPull.Count, $"lever, ticks, stops, result and summary sounds played ({sounds})");
        Mark("slot sounds go to " + GambleSound.Route);
        Check(GambleFx.Spawned - fxBefore > 0, "landing effects spawned");
        Check(GambleShop.TextsOnLever() == 0, $"no text on the lever itself ({GambleShop.TextsOnLever()})");
        yield return 0.1f;
        Capture(tag + "-landed");
        Check(GambleShop.Leftovers() == 0, $"no reel pieces left and every card shown again ({GambleShop.Leftovers()} left)");
        Mark("toast: " + (GambleShop.LastToast ?? "(none)"));
        var box = GambleShop.ToastBox();
        if (Check(box != null && GambleShop.LeverAndCards(out var row, out _), "summary line is up after the pull") && box != null)
        {
            GambleShop.LeverAndCards(out var cardsRow, out _);
            var t = box.Value;
            var rest = GambleShop.SettledBottom() ?? cardsRow.MinY; // the hovered card hangs lower; judge against cards at rest
            Mark(System.FormattableString.Invariant($"summary box x {t.MinX:0}..{t.MaxX:0}, y {t.MinY:0}..{t.MaxY:0}; cards y {cardsRow.MinY:0}..{cardsRow.MaxY:0}, at rest bottom {rest:0}"));
            Check(Math.Abs(t.CentreX - cardsRow.CentreX) < cardsRow.Width * 0.1f, "summary line is centred under the cards");
            Check(t.MaxY <= rest + 4f && t.MaxY > rest - cardsRow.Height * 0.1f, "summary line sits right under the cards (not pushed down under the HUD)");
        }
        var duds = GambleShop.DudCards();
        if (duds > 0) Check(GambleShop.DudTags() == duds, $"every dud card says so on its face ({GambleShop.DudTags()} tags, {duds} duds)");
        CheckCards();
    }

    private static void CheckCards()
    {
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        if (!Check(panel != null && GambleShop.LastPull.Count > 0, $"{GambleShop.LastPull.Count} card(s) rolled")) return;
        var shown = new Dictionary<IntPtr, StoreCard>();
        var cards = panel!.activeImprovementCards;
        for (var i = 0; i < cards.Count; i++)
            if (cards[i] != null && cards[i].storeItem != null) shown[cards[i].storeItem.Pointer] = cards[i];

        var n = 0;
        foreach (var pull in GambleShop.LastPull)
        {
            n++;
            var o = pull.Outcome;
            var from = (pull.WasDud ? "dud " : "") + Names[Math.Clamp(pull.OldRarity, 0, 3)];
            Mark($"card {n}: {from} -> {Names[Math.Clamp(o.Rarity, 0, 3)]} ({Gamble.LandingText(o)}, x{o.ValueMultiplier})");
            Check(!shown.ContainsKey(pull.Old) || pull.Old == pull.Next, $"card {n}: old card gone");
            if (!Check(shown.TryGetValue(pull.Next, out var card), $"card {n}: result card in the shop")) continue;
            var rarity = GambleShop.GambleRarity(card.storeItem);
            Check(rarity == o.Rarity, $"card {n}: shows {Names[Math.Clamp(rarity ?? 0, 0, 3)]}, rolled {Names[Math.Clamp(o.Rarity, 0, 3)]}");
            bool fair;
            if (pull.WasDud) fair = o.Won ? o.Rarity == 1 : o.Rarity == 0 && o.Dud;
            else if (o.Won) fair = pull.OldRarity == 3 ? o.Rarity == 3 && o.ValueMultiplier > 1f : o.Rarity == pull.OldRarity + 1;
            else fair = pull.OldRarity == 0 ? o.Rarity == 0 && o.Dud : o.Rarity == pull.OldRarity - 1;
            // r28: a card with no version one step away (Gamble.AtEdge) stays: x1.5 on a win, a dud on a loss
            if (!fair && !pull.WasDud && o.Rarity == pull.OldRarity && (o.Won ? o.ValueMultiplier > 1f : o.Dud)) fair = true;
            Check(fair, $"card {n}: one rarity step (or the Legendary x1.5 / Common dud rule)");
        }
    }
}
