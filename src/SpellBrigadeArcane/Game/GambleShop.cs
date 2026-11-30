namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using SpellBrigadeArcane.Core;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// Gamble (tier 7) in the game's level-up shop. No patches: while an Improvement shop is open, every stat card
/// (SpellImprovementItem / CharacterImprovementItem) gets a small "Gamble 70% (3)" button above it, and the configured
/// key (default G) gambles the highlighted card.
///
/// A gamble swaps the card through the game's own shop code (StorePanel.RemoveOption + AddItemAtIndex, the calls the
/// game uses to replace a banned card): the new card is the game's own card one rarity up or down (found in the
/// StoreItemDatabase with IsEquivalentIgnoringRarity, so it has the game's value for that rarity), or a copy with ×1.5
/// bonus (Legendary win) or 0 bonus (a Common that lost: a dud). Picking it goes through the game's normal pick.
/// Each player rolls their own offers, so in co-op this is per player and only Arcane Row players see the button.
/// </summary>
internal static class GambleShop
{
    private const int MaxErrors = 5;
    private const float ToastSeconds = 2f;

    private static readonly GambleCharges Charges = new();
    private static readonly System.Random Rng = new();
    private static readonly Dictionary<IntPtr, (GameObject Root, TMP_Text Label, StoreCard Card)> Buttons = new();
    private static readonly HashSet<IntPtr> Duds = new();
    private static readonly List<Il2CppSystem.Object> KeepAlive = new();
    private static readonly List<UnityAction> Handlers = new();

    private static int _missionId;
    private static bool _loadedDice;
    private static int _errors;
    private static bool _wasOpen;
    private static TMP_Text? _toast;
    private static float _toastUntil;
    private static Key _key = Key.G;
    private static string _keyText = "";

    public static void Update(float now)
    {
        if (_errors >= MaxErrors) return;
        var identity = MissionBonuses.Identity;
        if (identity == null)
        {
            if (_missionId != 0) EndMission();
            return;
        }

        var id = identity.GetInstanceID();
        if (id != _missionId)
        {
            EndMission();
            _missionId = id;
            _loadedDice = MissionBonuses.LoadedDiceActive;
            Charges.Reset(MissionBonuses.GambleCharges);
            if (Charges.Left > 0)
                ModLog.Info($"GambleShop: {Charges.Left} gamble(s) this mission, Loaded Dice {(_loadedDice ? "on" : "off")}.");
        }

        if (MissionBonuses.GambleCharges <= 0) return;

        try
        {
            Tick(now);
        }
        catch (Exception ex)
        {
            Fail(ex, now);
        }
    }

    private static void Tick(float now)
    {
        var manager = NetworkSingleton<StoreManager>.Instance;
        var panel = manager != null ? manager.storePanel : null;
        var open = manager != null && panel != null && manager.IsShopPanelActive && panel.isOpen && !panel.HasChosenCard &&
                   manager.CurrentStoreType == StoreGenerationType.Improvement;
        if (!open)
        {
            if (_wasOpen) CloseShop();
            return;
        }

        if (!_wasOpen)
        {
            _wasOpen = true;
            ModLog.StepOnce("gamble-open", "GambleShop: first open Improvement shop");
            ReadKey();
        }

        var cards = panel!.activeImprovementCards;
        if (cards == null) return;
        var seen = new HashSet<IntPtr>();
        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            if (card == null || card.storeItem == null) continue;
            seen.Add(card.Pointer);
            var rarity = GambleRarity(card.storeItem);
            if (rarity == null || !card.HasSpawnAnimationFinished) continue;
            if (!Buttons.TryGetValue(card.Pointer, out var button) || button.Root == null) button = Attach(card);
            if (button.Root == null) continue;
            var usable = Charges.Left > 0 && !card.IsBanned && !card.IsPinned;
            button.Root.SetActive(usable || Charges.Left == 0);
            var text = Charges.Left > 0
                ? Gamble.ButtonText(rarity.Value, _loadedDice, Charges.Left) + _keyText
                : "No gambles left";
            if (button.Label != null && button.Label.text != text) button.Label.text = text;
        }

        // Drop buttons of cards that are gone (gambled, banned, rerolled).
        var gone = new List<IntPtr>();
        foreach (var key in Buttons.Keys)
            if (!seen.Contains(key)) gone.Add(key);
        foreach (var key in gone) Buttons.Remove(key);

        var keyboard = Keyboard.current;
        if (keyboard != null && _key != Key.None && keyboard[_key].wasPressedThisFrame && panel.highlightedCard != null)
            TryGamble(panel.highlightedCard);

        if (_toast != null && _toast.gameObject.activeSelf && now > _toastUntil) _toast.gameObject.SetActive(false);
    }

    /// <summary>The card's rarity (0-3) when it can be gambled (a stat card), else null.</summary>
    private static int? GambleRarity(StoreItem item)
    {
        if (item.TryCast<SpellImprovementItem>() == null && item.TryCast<CharacterImprovementItem>() == null) return null;
        var improvement = item.TryCast<ImprovementItem>();
        return improvement == null ? null : Math.Clamp((int)improvement.Rarity, Gamble.Common, Gamble.Legendary);
    }

    private static void TryGamble(StoreCard card)
    {
        try
        {
            Roll(card);
        }
        catch (Exception ex)
        {
            Fail(ex, Time.unscaledTime);
        }
    }

    private static void Roll(StoreCard card)
    {
        var manager = NetworkSingleton<StoreManager>.Instance;
        var panel = manager != null ? manager.storePanel : null;
        if (manager == null || panel == null || !panel.isOpen || panel.HasChosenCard) return;
        var old = card.storeItem;
        var rarity = old != null ? GambleRarity(old) : null;
        if (old == null || rarity == null) return;
        if (card.IsBanned || card.IsPinned)
        {
            Toast(card.IsPinned ? "Can't gamble a pinned card" : "Can't gamble a banned card");
            return;
        }

        if (!Charges.TryUse())
        {
            Toast("No gambles left this mission");
            return;
        }

        var item = old.TryCast<ImprovementItem>()!;
        var dud = Duds.Contains(old.Pointer);
        var outcome = Gamble.Resolve(rarity.Value, dud, Rng.NextDouble(), _loadedDice);
        var next = Outcome(manager, item, outcome);
        if (next == null)
        {
            Charges.Refund();
            ModLog.Warn($"GambleShop: no {(RarityType)outcome.Rarity} version of '{old.TitleEntry}' ({item.Stat}) found; gamble given back.");
            Toast("This card can't be gambled");
            return;
        }

        if (outcome.Dud) Duds.Add(next.Pointer);
        Swap(manager, panel, old, next);
        var nextItem = next.TryCast<ImprovementItem>()!;
        var what = outcome.Won
            ? (outcome.ValueMultiplier > 1f ? "Won! Legendary bonus x1.5" : $"Won! Now {(RarityType)outcome.Rarity}")
            : outcome.Dud ? "Lost! The card fizzled" : $"Lost! Now {(RarityType)outcome.Rarity}";
        Toast(what);
        ModLog.Info(FormattableString.Invariant(
            $"GambleShop: {(outcome.Won ? "won" : "lost")} on {item.Stat} {item.Rarity}{(dud ? " (dud)" : "")} {item.Value:0.###} -> {nextItem.Rarity} {nextItem.Value:0.###}; {Charges.Left} left."));
    }

    /// <summary>The card a gamble turns <paramref name="item"/> into, or null when the game has no such card.</summary>
    private static StoreItem? Outcome(StoreManager manager, ImprovementItem item, GambleOutcome outcome)
    {
        if (outcome.Dud) return Copy(item, item.Rarity, 0f);
        if (outcome.ValueMultiplier > 1f) return Copy(item, item.Rarity, item.Value * outcome.ValueMultiplier);
        return FindRarity(manager, item, (RarityType)outcome.Rarity);
    }

    /// <summary>The game's own card for the same stat (and spell) at <paramref name="rarity"/>.</summary>
    private static StoreItem? FindRarity(StoreManager manager, ImprovementItem item, RarityType rarity)
    {
        var factory = manager.storeInventoryGeneratorFactory?.TryCast<StoreInventoryGeneratorFactory>();
        var db = factory?.storeItemDatabase?.TryCast<StoreItemDatabase>();
        if (db == null)
        {
            ModLog.WarnOnce("gamble-db", "GambleShop: the game's StoreItemDatabase is missing.");
            return null;
        }

        var list = item.TryCast<SpellImprovementItem>() != null ? db.GetSpellImprovementItems() : db.GetCharacterImprovementItems();
        if (list == null) return null;
        for (var i = 0; i < list.Count; i++)
        {
            var candidate = list[i]?.TryCast<ImprovementItem>();
            if (candidate == null || candidate.Rarity != rarity) continue;
            if (candidate.IsEquivalentIgnoringRarity(item)) return candidate;
        }

        return null;
    }

    /// <summary>A copy of the card with another bonus (same stat, spell, texts and icon).</summary>
    private static StoreItem? Copy(ImprovementItem item, RarityType rarity, float value)
    {
        StoreItem? copy = null;
        var spell = item.TryCast<SpellImprovementItem>();
        if (spell != null)
            copy = new SpellImprovementItem(spell.TitleEntry, spell.DescriptionEntry, spell.Stat, value, rarity, spell.Configuration);
        var character = item.TryCast<CharacterImprovementItem>();
        if (character != null)
            copy = new CharacterImprovementItem(character.TitleEntry, character.DescriptionEntry, character.Stat, value, rarity, character.Icon, character.statLimitForOffer);
        if (copy != null) KeepAlive.Add(copy);
        return copy;
    }

    /// <summary>Puts <paramref name="next"/> where <paramref name="old"/> was, in the panel and in the manager's list.</summary>
    private static void Swap(StoreManager manager, StorePanel panel, StoreItem old, StoreItem next)
    {
        var index = IndexOf(panel.shopItems, old);
        if (index < 0) index = IndexOf(manager.itemsCurrentlyInStore, old);
        if (index < 0) index = 0;
        panel.RemoveOption(old);
        panel.AddItemAtIndex(index, next);
        FixList(panel.shopItems, old, next, index, "panel");
        FixList(manager.itemsCurrentlyInStore, old, next, index, "manager");
    }

    /// <summary>Makes sure a list holds <paramref name="next"/> instead of <paramref name="old"/> (the game's calls may or may not have done it).</summary>
    private static void FixList(Il2CppSystem.Collections.Generic.List<StoreItem>? list, StoreItem old, StoreItem next, int index, string which)
    {
        if (list == null) return;
        var oldAt = IndexOf(list, old);
        var hasNext = IndexOf(list, next) >= 0;
        if (oldAt >= 0 && !hasNext) list[oldAt] = next;
        else if (oldAt >= 0) list.RemoveAt(oldAt);
        else if (!hasNext) list.Insert(Math.Clamp(index, 0, list.Count), next);
        ModLog.InfoOnce("gamble-list-" + which, $"GambleShop: {which} list after the first swap: old {(oldAt >= 0 ? "was still there" : "gone")}, new {(hasNext ? "added by the game" : "added by us")}.");
    }

    private static int IndexOf(Il2CppSystem.Collections.Generic.List<StoreItem>? list, StoreItem item)
    {
        if (list == null) return -1;
        for (var i = 0; i < list.Count; i++)
            if (list[i] != null && list[i].Pointer == item.Pointer) return i;
        return -1;
    }

    /// <summary>A small button above the card, in the card's own font.</summary>
    private static (GameObject Root, TMP_Text Label, StoreCard Card) Attach(StoreCard card)
    {
        ModLog.StepOnce("gamble-attach", "GambleShop: first Gamble button");
        var root = new GameObject("ARC_GambleButton");
        root.transform.SetParent(card.transform, false);
        var rect = root.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 1f);
        rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = new Vector2(0f, 12f);
        rect.sizeDelta = new Vector2(260f, 46f);

        var image = root.AddComponent<Image>();
        image.color = new Color(0.16f, 0.09f, 0.24f, 0.92f);
        var button = root.AddComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.highlightedColor = new Color(1f, 0.85f, 0.4f, 1f);
        button.colors = colors;
        var ptr = card.Pointer;
        var handler = DelegateSupport.ConvertDelegate<UnityAction>(new Action(() =>
        {
            if (Buttons.TryGetValue(ptr, out var b) && b.Card != null) TryGamble(b.Card);
        }))!;
        Handlers.Add(handler);
        button.onClick.AddListener(handler);

        var textObject = new GameObject("ARC_GambleLabel");
        textObject.transform.SetParent(root.transform, false);
        var textRect = textObject.AddComponent<RectTransform>();
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;
        var label = textObject.AddComponent<TextMeshProUGUI>();
        CopyFont(card, label);
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 22f;
        label.color = new Color(1f, 0.84f, 0.35f, 1f);
        label.enableWordWrapping = false;
        label.raycastTarget = false;

        var entry = (root, (TMP_Text)label, card);
        Buttons[ptr] = entry;
        return entry;
    }

    private static void CopyFont(Component source, TMP_Text target)
    {
        var sample = source.GetComponentInChildren<TMP_Text>(true);
        if (sample == null || sample.font == null) return;
        target.font = sample.font;
        target.fontSharedMaterial = sample.fontSharedMaterial;
    }

    /// <summary>A short message at the top of the shop for a couple of seconds.</summary>
    private static void Toast(string message)
    {
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        if (panel == null) return;
        if (_toast == null)
        {
            var go = new GameObject("ARC_GambleToast");
            go.transform.SetParent(panel.transform, false);
            var rect = go.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.82f);
            rect.anchorMax = new Vector2(0.5f, 0.82f);
            rect.sizeDelta = new Vector2(900f, 70f);
            var text = go.AddComponent<TextMeshProUGUI>();
            CopyFont(panel, text);
            text.alignment = TextAlignmentOptions.Center;
            text.fontSize = 40f;
            text.enableWordWrapping = false;
            text.raycastTarget = false;
            _toast = text;
        }

        _toast.color = message.StartsWith("Won", StringComparison.Ordinal) ? new Color(1f, 0.84f, 0.35f) : new Color(0.95f, 0.45f, 0.45f);
        _toast.text = message;
        _toast.gameObject.SetActive(true);
        _toast.transform.SetAsLastSibling();
        _toastUntil = Time.unscaledTime + ToastSeconds;
    }

    private static void ReadKey()
    {
        var text = ModConfig.GambleKey.Value?.Trim() ?? "";
        if (text.Length == 0)
        {
            _key = Key.None;
            _keyText = "";
            return;
        }

        if (Enum.TryParse<Key>(text, true, out var key) && key != Key.None)
        {
            _key = key;
            _keyText = $" [{text.ToUpperInvariant()}]";
            return;
        }

        ModLog.WarnOnce("gamble-key", $"GambleShop: [General] GambleKey '{text}' is not a key name; using G.");
        _key = Key.G;
        _keyText = " [G]";
    }

    private static void CloseShop()
    {
        _wasOpen = false;
        Buttons.Clear();
        if (_toast != null) _toast.gameObject.SetActive(false);
    }

    private static void EndMission()
    {
        CloseShop();
        _missionId = 0;
        Duds.Clear();
        KeepAlive.Clear();
        Handlers.Clear();
        _toast = null;
    }

    private static void Fail(Exception ex, float now)
    {
        _errors++;
        ModLog.ErrorThrottled("gamble-shop", ex, now);
        if (_errors >= MaxErrors) ModLog.Warn("GambleShop: turned off for this session after repeated errors.");
    }
}
