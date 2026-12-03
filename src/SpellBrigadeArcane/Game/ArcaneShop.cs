namespace SpellBrigadeArcane.Game;

using System;
using System.Linq;
using Il2CppInterop.Runtime;
using SpellBrigadeArcane.Core;
using Object = UnityEngine.Object;

/// <summary>
/// Runs the sixth tier: finds the Enchantments screen, builds the column once per screen, keeps it up to date, and
/// handles hover (details panel), click (buy), middle-click (refund one level) and the game's Refund All.
/// Order of writes (spec): buying = our save → spend gold → game save; refunding = give gold → game save → our save.
/// A crash in between can at worst give something for free, never lose gold.
/// </summary>
internal static class ArcaneShop
{
    private const float Interval = 0.25f;
    private const float FindInterval = 2f;

    private static float _next;
    private static float _nextFind;
    private static UpgradeBuyerUI? _buyer;
    private static bool _wasOpen;
    private static int _lastGold = -1;
    private static int _lastTotal = -1;
    private static bool _broken;
    private static IntPtr _refundHookedOn;
    private static Il2CppSystem.Action? _refundHandler;

    public static void Tick(float now)
    {
        ArcaneState.FlushIfDirty(); // our file after the game's own save of a refund (a frame later)
        if (_broken || now < _next) return;
        _next = now + Interval;

        if (_buyer == null)
        {
            if (now < _nextFind) return;
            _nextFind = now + FindInterval;
            // perf: the Enchantments screen only exists in the hub; never search the level for it during a run
            var players = PlayerAccess.Identities();
            if (players != null && players.Count > 0) return;
            ModLog.StepOnce("shop-find", "ArcaneShop: first FindObjectsOfType");
            _buyer = FindReadyBuyer();
            if (_buyer == null) return;
        }

        var buyer = _buyer;
        // Waits until the game's save is loaded; reloads (and applies the reset rule) after CheckGameSave discarded it.
        if (!ArcaneState.EnsureLoaded()) return;
        if (!ArcaneColumn.IsBuilt(buyer))
        {
            try
            {
                ArcaneColumn.Build(buyer, OnHighlight, OnClick, OnMiddleClick);
                ShopFitter.Reset();
            }
            catch (Exception ex)
            {
                _broken = true;
                ModLog.Error($"ArcaneShop: could not build the sixth tier; it stays off this session: {ex}");
                return;
            }

            try
            {
                HookRefundAll();
            }
            catch (Exception ex)
            {
                ModLog.Warn($"ArcaneShop: Refund All won't refund the sixth tier this session; middle-click still does ({ex.GetType().Name}: {ex.Message})");
            }

            SafeRefresh(now);
        }

        var open = buyer.IsOpen;
        if (open && !_wasOpen)
        {
            ArcaneState.CheckGameSave();
            if (ArcaneState.Current == null)
            {
                _wasOpen = false; // reloaded next tick, then refreshed
                return;
            }
        }

        var gold = GameUpgrades.Gold;
        var total = GameUpgrades.TotalBought;
        if (open && !_wasOpen) LogOpened();
        if (open) ShopFitter.Tick(buyer, !_wasOpen, now);
        if (open && (!_wasOpen || gold != _lastGold || total != _lastTotal)) SafeRefresh(now);
        _wasOpen = open;
        _lastGold = gold;
        _lastTotal = total;
    }

    private static void SafeRefresh(float now)
    {
        try
        {
            Refresh();
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("arcane-refresh", ex, now);
        }
    }

    /// <summary>One line each time the screen opens, for the test log.</summary>
    private static void LogOpened()
    {
        try
        {
            var progress = ArcaneState.Current;
            if (progress == null) return;
            var masteries = GameUpgrades.Masteries();
            var prices = new System.Collections.Generic.List<string>();
            foreach (var id in ArcaneState.Defs.Select(d => d.Id))
                prices.Add($"{id} {GameUpgrades.Price(progress.Level(id), progress.TotalLevels, ArcaneState.Def(id).Tier)}");
            ModLog.Info($"ArcaneShop: screen opened: {masteries} Mastery/Masteries, tier 6 unlocked={ArcaneState.IsUnlocked(Catalog.SixthTier, masteries)}, tier 7 unlocked={ArcaneState.IsUnlocked(Catalog.SeventhTier, masteries)} ({ArcaneState.MasteriesFor(Catalog.SeventhTier, masteries)}/{Progress.UnlockMasteriesSeventh}), gold {GameUpgrades.Gold}, game levels bought {GameUpgrades.TotalBought}, next prices: {string.Join(", ", prices)}");
        }
        catch (Exception ex)
        {
            ModLog.Warn($"ArcaneShop: could not log the opened screen: {ex.Message}");
        }
    }

    /// <summary>Lets the game's own buttons update their affordable look after we changed the gold.</summary>
    private static void RefreshGameButtons()
    {
        try
        {
            _buyer?.RefreshButtons();
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("shop-refresh-buttons", $"ArcaneShop: RefreshButtons failed: {ex.Message}");
        }
    }

    internal static UpgradeBuyerUI? FindReadyBuyer()
    {
        foreach (var obj in Object.FindObjectsOfType(Il2CppType.Of<UpgradeBuyerUI>(), true))
        {
            var buyer = obj?.TryCast<UpgradeBuyerUI>();
            if (buyer == null) continue;
            var tiers = buyer.tiers;
            if (tiers == null || tiers.Count == 0) continue;
            if (buyer.upgradeButtons == null || buyer.upgradeButtons.Count == 0) continue; // the game's Awake ran
            var buttons = tiers[0].upgradeButtons;
            if (buttons == null || buttons.Count == 0 || buttons[0].configuration == null) continue;
            return buyer;
        }

        return null;
    }

    private static ButtonView View(ArcaneId id, Progress progress, int gameMasteries, int gold)
    {
        var def = ArcaneState.Def(id);
        var unlocked = ArcaneState.IsUnlocked(def.Tier, gameMasteries);
        return ButtonView.For(def, progress, unlocked, gold, GameUpgrades.Price(progress.Level(id), progress.TotalLevels, def.Tier));
    }

    private static void Refresh()
    {
        var progress = ArcaneState.Current;
        if (progress == null) return;
        ModLog.StepOnce("shop-refresh", "ArcaneShop: first refresh");
        var masteries = GameUpgrades.Masteries();
        var gold = GameUpgrades.Gold;
        foreach (var id in ArcaneState.Defs.Select(d => d.Id)) ArcaneColumn.Show(id, View(id, progress, masteries, gold));
    }

    private static void OnHighlight(ArcaneId id)
    {
        try
        {
            // The game's gamepad refund acts on its "currently highlighted" button, which it only sets for its own
            // buttons. Without this, a gamepad refund pressed on one of ours would refund the last game enchantment.
            var ours = ArcaneColumn.Button(id);
            if (_buyer != null && ours != null) _buyer.currentHighlightedUpgradeButton = ours;
            var progress = ArcaneState.Current;
            var details = _buyer?.upgradeDetailsUI;
            if (progress == null || details == null) return;
            var masteries = GameUpgrades.Masteries();
            var def = ArcaneState.Def(id);
            var view = View(id, progress, masteries, GameUpgrades.Gold);
            ArcaneDetails.Show(details, def, view, ArcaneState.MasteriesFor(def.Tier, masteries));
        }
        catch (Exception ex)
        {
            ModLog.Error($"ArcaneShop: showing {id} failed: {ex}");
        }
    }

    private static void OnClick(ArcaneId id)
    {
        try
        {
            Buy(id);
        }
        catch (Exception ex)
        {
            ModLog.Error($"ArcaneShop: buying {id} failed: {ex}");
            ArcaneState.Discard(); // reload the books from our file
        }
    }

    private static void OnMiddleClick(ArcaneId id)
    {
        try
        {
            RefundOne(id);
        }
        catch (Exception ex)
        {
            ModLog.Error($"ArcaneShop: refunding {id} failed: {ex}");
            ArcaneState.Discard(); // reload from our file (written last in a refund, so at worst something is free)
        }
    }

    private static void Buy(ArcaneId id)
    {
        ArcaneState.CheckGameSave();
        var progress = ArcaneState.Current;
        if (progress == null)
        {
            Fail(id, "the sixth tier's save isn't loaded");
            return;
        }

        if (!GameUpgrades.CanSaveGame)
        {
            Fail(id, "the game can't save right now");
            return;
        }

        var view = View(id, progress, GameUpgrades.Masteries(), GameUpgrades.Gold);
        if (view.Check != BuyResult.Ok)
        {
            Fail(id, view.Check.ToString());
            return;
        }

        ModLog.Step($"ArcaneShop: buying {id} level {view.Level + 1} for {view.Price}");
        var goldBefore = GameUpgrades.Gold;
        if (!progress.TryBuy(id, view.Price))
        {
            Fail(id, "already maxed");
            return;
        }

        if (!ArcaneState.Save())
        {
            progress.RefundLast(id);
            Fail(id, "our save could not be written");
            return;
        }

        GameUpgrades.Spend(view.Price);
        GameUpgrades.SaveGame();
        _buyer?.soundPlayer?.PlayUpgradeDoneSound(progress.IsMaxed(id));
        ModLog.Info($"ArcaneShop: bought {id} level {progress.Level(id)} for {view.Price} gold; gold {goldBefore} -> {GameUpgrades.Gold}, game levels bought {GameUpgrades.TotalBought}.");
        RefreshGameButtons();
        Refresh();
        OnHighlight(id);
    }

    private static void RefundOne(ArcaneId id)
    {
        ArcaneState.CheckGameSave();
        var progress = ArcaneState.Current;
        if (progress == null || progress.Level(id) == 0) return;
        if (!GameUpgrades.CanSaveGame)
        {
            ModLog.Warn($"ArcaneShop: not refunding {id}: the game can't save right now.");
            return;
        }

        ModLog.Step($"ArcaneShop: refunding one level of {id}");
        var goldBefore = GameUpgrades.Gold;
        var gold = progress.RefundLast(id);
        GameUpgrades.Give(gold);
        if (!GameUpgrades.SaveGame())
        {
            // The game can't be asked to save: take the gold back and restore the level.
            progress.TryBuy(id, gold);
            GameUpgrades.Spend(gold);
            ModLog.Warn($"ArcaneShop: refund of {id} undone, the game could not be asked to save.");
            return;
        }

        ArcaneState.MarkDirty(); // our file is written at least 2 frames and 0.5 s after the game was asked to save (a crash in between leaves the level in our file: at worst free)
        ArcaneColumn.PlayRefund(id);
        ModLog.Info($"ArcaneShop: refunded {id} to level {progress.Level(id)}, {gold} gold back; gold {goldBefore} -> {GameUpgrades.Gold}, game levels bought {GameUpgrades.TotalBought}.");
        RefreshGameButtons();
        Refresh();
        OnHighlight(id);
    }

    /// <summary>Adds our handler to the game's UpgradeManager.OnUpgradesRefunded (a plain Action field), once per manager.</summary>
    private static void HookRefundAll()
    {
        var manager = GameUpgrades.Manager;
        if (manager.Pointer == _refundHookedOn) return;
        ModLog.Step("ArcaneShop: hooking the game's Refund All");
        _refundHandler ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(new Action(OnGameRefundAll));
        manager.OnUpgradesRefunded = Il2CppSystem.Delegate.Combine(manager.OnUpgradesRefunded, _refundHandler).Cast<Il2CppSystem.Action>();
        _refundHookedOn = manager.Pointer;
    }

    private static void OnGameRefundAll()
    {
        try
        {
            var bought = GameUpgrades.TotalBought;
            if (bought != 0)
            {
                ModLog.Info($"ArcaneShop: Refund All event: game levels still {bought}, so only a partial refund; sixth tier left as it is.");
                return; // only a full Refund All empties the game's levels
            }

            ArcaneState.CheckGameSave();
            var progress = ArcaneState.Current;
            if (progress == null || progress.TotalLevels == 0)
            {
                ModLog.Info($"ArcaneShop: Refund All event: nothing to refund in the sixth tier ({(progress == null ? "save not loaded" : "no levels")}).");
                return;
            }

            if (!GameUpgrades.CanSaveGame)
            {
                ModLog.Warn("ArcaneShop: Refund All left the sixth tier as it is: the game can't save right now (middle-click to refund).");
                return;
            }

            ModLog.Step("ArcaneShop: Refund All");
            var levels = progress.TotalLevels;
            var goldBefore = GameUpgrades.Gold;
            var gold = progress.RefundAll();
            GameUpgrades.Give(gold);
            if (!GameUpgrades.SaveGame())
            {
                // The game can't be asked to save: take the gold back and reload our levels from the file.
                GameUpgrades.Spend(gold);
                ArcaneState.Discard();
                ArcaneState.EnsureLoaded();
                ModLog.Warn("ArcaneShop: Refund All of the sixth tier undone, the game could not be asked to save.");
                return;
            }

            ArcaneState.MarkDirty();
            ModLog.Info($"ArcaneShop: Refund All gave back {gold} gold for {levels} sixth-tier level(s); gold {goldBefore} -> {GameUpgrades.Gold}, game levels bought {GameUpgrades.TotalBought}.");
            Refresh();
        }
        catch (Exception ex)
        {
            ModLog.Error($"ArcaneShop: Refund All of the sixth tier failed: {ex}");
            ArcaneState.Discard();
        }
    }

    private static void Fail(ArcaneId id, string why)
    {
        ModLog.Info($"ArcaneShop: can't buy {id}: {why}");
        _buyer?.soundPlayer?.PlayUpgradeFailSound();
        ArcaneColumn.PlayFail(id);
    }
}
