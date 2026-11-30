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
/// Gamble (tier 7) in the game's level-up shop, as a slot machine (Stefan's pick B, 30 Nov): while an Improvement shop
/// is open a PULL lever sits right of the cards. A pull (click, or the configured key, default G) spends one gamble and
/// spins every offered stat card (SpellImprovementItem / CharacterImprovementItem) like a reel; the reels stop left to
/// right and each card lands on its own result: one rarity up or down. No patches.
///
/// A landed card is swapped through the game's own shop code (StorePanel.RemoveOption + AddItemAtIndex, the calls the
/// game uses to replace a banned card): the new card is the game's own card at the new rarity (found in the
/// StoreItemDatabase with IsEquivalentIgnoringRarity, so it has the game's value for that rarity), or a copy with ×1.5
/// bonus (Legendary win) or 0 bonus (a Common that lost: a dud). Picking it goes through the game's normal pick.
/// Results are rolled at the pull; the reels only show them. Cards can't be picked while their reel spins.
/// Each player rolls their own offers, so in co-op this is per player and only Arcane Row players see the lever.
/// </summary>
internal static class GambleShop
{
    private const int MaxErrors = 5;
    private const float ToastSeconds = 2.5f;

    private static readonly Color[] RarityColors =
    {
        new(0.67f, 0.67f, 0.69f), new(0.27f, 0.55f, 1f), new(0.69f, 0.33f, 0.92f), new(1f, 0.75f, 0.2f),
    };

    private static readonly string[] RarityNames = { "COMMON", "RARE", "EPIC", "LEGENDARY" };

    private static readonly GambleCharges Charges = new();
    private static readonly System.Random Rng = new();
    private static readonly HashSet<IntPtr> Duds = new();
    private static readonly List<Il2CppSystem.Object> KeepAlive = new();
    private static readonly List<UnityAction> Handlers = new();
    private static readonly List<Reel> Reels = new();
    private static readonly List<GambleOutcome> Outcomes = new();

    private static int _missionId;
    private static bool _loadedDice;
    private static int _errors;
    private static bool _wasOpen;
    private static bool _spinning;
    private static float _spinStart;
    private static GameObject? _lever;
    private static TMP_Text? _leverLabel;
    private static Button? _leverButton;
    private static TMP_Text? _toast;
    private static float _toastUntil;
    private static Key _key = Key.G;
    private static string _keyName = "";

    /// <summary>One card spinning: what it was, what it lands on, and its reel overlay.</summary>
    private sealed class Reel
    {
        public StoreCard Card = null!;
        public StoreItem Old = null!;
        public StoreItem Next = null!;
        public GambleOutcome Outcome;
        public float StopAt;
        public GameObject? Overlay;
        public RectTransform? Strip;
        public float CellHeight;
        public bool Landed;
    }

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
                ModLog.Info($"GambleShop: {Charges.Left} pull(s) this mission, Loaded Dice {(_loadedDice ? "on" : "off")}.");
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

        if (_lever == null) BuildLever(panel!);
        if (_spinning) Spin(manager!, panel!, now);

        var canPull = !_spinning && Charges.Left > 0 && AnyGambleable(panel!);
        if (_leverButton != null) _leverButton.interactable = canPull;
        if (_leverLabel != null)
        {
            var text = Gamble.LeverText(Charges.Left, _keyName);
            if (_leverLabel.text != text) _leverLabel.text = text;
        }

        var keyboard = Keyboard.current;
        if (canPull && keyboard != null && _key != Key.None && keyboard[_key].wasPressedThisFrame) Pull();

        if (_toast != null && _toast.gameObject.activeSelf && now > _toastUntil) _toast.gameObject.SetActive(false);
    }

    /// <summary>The card's rarity (0-3) when it can be gambled (a stat card), else null.</summary>
    private static int? GambleRarity(StoreItem item)
    {
        if (item.TryCast<SpellImprovementItem>() == null && item.TryCast<CharacterImprovementItem>() == null) return null;
        var improvement = item.TryCast<ImprovementItem>();
        return improvement == null ? null : Math.Clamp((int)improvement.Rarity, Gamble.Common, Gamble.Legendary);
    }

    private static bool Gambleable(StoreCard? card) =>
        card != null && card.storeItem != null && card.HasSpawnAnimationFinished && !card.IsBanned && !card.IsPinned &&
        GambleRarity(card.storeItem) != null;

    private static bool AnyGambleable(StorePanel panel)
    {
        var cards = panel.activeImprovementCards;
        if (cards == null) return false;
        for (var i = 0; i < cards.Count; i++)
            if (Gambleable(cards[i])) return true;
        return false;
    }

    private static void Pull()
    {
        try
        {
            StartSpin();
        }
        catch (Exception ex)
        {
            _spinning = false;
            Fail(ex, Time.unscaledTime);
        }
    }

    /// <summary>The pull: spends a gamble, rolls every stat card now and starts their reels.</summary>
    private static void StartSpin()
    {
        var manager = NetworkSingleton<StoreManager>.Instance;
        var panel = manager != null ? manager.storePanel : null;
        if (manager == null || panel == null || _spinning || !panel.isOpen || panel.HasChosenCard) return;
        if (!Charges.TryUse())
        {
            Toast("No pulls left this mission", false);
            return;
        }

        Reels.Clear();
        Outcomes.Clear();
        var cards = panel.activeImprovementCards;
        var order = 0;
        for (var i = 0; cards != null && i < cards.Count; i++)
        {
            var card = cards[i];
            if (!Gambleable(card)) continue;
            var old = card.storeItem;
            var item = old.TryCast<ImprovementItem>()!;
            var rarity = GambleRarity(old)!.Value;
            var dud = Duds.Contains(old.Pointer);
            var outcome = Gamble.Resolve(rarity, dud, Rng.NextDouble(), _loadedDice);
            var next = Outcome(manager, item, outcome);
            if (next == null)
            {
                ModLog.Warn($"GambleShop: no {(RarityType)outcome.Rarity} version of '{old.TitleEntry}' ({item.Stat}) found; this card sits out.");
                continue;
            }

            if (outcome.Dud) Duds.Add(next.Pointer);
            var reel = new Reel { Card = card, Old = old, Next = next, Outcome = outcome, StopAt = Gamble.StopTime(order++) };
            BuildReel(reel, dud ? -1 : rarity);
            if (card.button != null) card.button.interactable = false; // no picking a card mid-spin
            Reels.Add(reel);
            Outcomes.Add(outcome);
            var nextItem = next.TryCast<ImprovementItem>()!;
            ModLog.Info(FormattableString.Invariant(
                $"GambleShop: {item.Stat} {item.Rarity}{(dud ? " (dud)" : "")} {item.Value:0.###} -> {(outcome.Won ? "won" : "lost")}: {nextItem.Rarity} {nextItem.Value:0.###}."));
        }

        if (Reels.Count == 0)
        {
            Charges.Refund();
            Toast("Nothing here can be gambled", false);
            return;
        }

        _spinning = true;
        _spinStart = Time.unscaledTime;
        if (_lever != null) _lever.transform.localScale = new Vector3(1f, 0.9f, 1f);
        ModLog.Info($"GambleShop: pull! {Reels.Count} reel(s), {Charges.Left} pull(s) left.");
    }

    /// <summary>Moves the reels; a reel that reaches its stop time lands and its card is swapped.</summary>
    private static void Spin(StoreManager manager, StorePanel panel, float now)
    {
        var elapsed = now - _spinStart;
        if (_lever != null && elapsed > 0.25f) _lever.transform.localScale = Vector3.one;
        var allLanded = true;
        foreach (var reel in Reels)
        {
            if (reel.Landed) continue;
            if (reel.Strip != null)
            {
                var pos = Gamble.ReelPosition(elapsed, reel.StopAt, Gamble.ReelCells);
                reel.Strip.anchoredPosition = new Vector2(0f, -pos * reel.CellHeight);
            }

            if (elapsed < reel.StopAt + 0.15f)
            {
                allLanded = false;
                continue;
            }

            reel.Landed = true;
            if (reel.Overlay != null) Object.Destroy(reel.Overlay);
            reel.Overlay = null;
            if (panel.isOpen && !panel.HasChosenCard) Swap(manager, panel, reel.Old, reel.Next);
        }

        if (!allLanded) return;
        _spinning = false;
        var summary = Gamble.Summary(Outcomes);
        var good = Outcomes.TrueForAll(o => o.Won) || summary.StartsWith("JACKPOT", StringComparison.Ordinal);
        Toast(summary, good);
        ModLog.Info($"GambleShop: {summary}; {Charges.Left} pull(s) left.");
        Reels.Clear();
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

    /// <summary>
    /// The reel over a card: a masked window the size of the card with a strip of rarity cells scrolling down through
    /// it, landing on the result. <paramref name="startRarity"/> -1 = a dud (shown grey).
    /// </summary>
    private static void BuildReel(Reel reel, int startRarity)
    {
        ModLog.StepOnce("gamble-reel", "GambleShop: first reel");
        var cardRect = reel.Card.transform.TryCast<RectTransform>();
        var height = cardRect != null && cardRect.rect.height > 10f ? cardRect.rect.height : 400f;

        var overlay = new GameObject("ARC_GambleReel");
        overlay.transform.SetParent(reel.Card.transform, false);
        var rect = overlay.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        var back = overlay.AddComponent<Image>();
        back.color = new Color(0.08f, 0.05f, 0.12f, 1f);
        overlay.AddComponent<RectMask2D>();

        var stripObject = new GameObject("ARC_GambleStrip");
        stripObject.transform.SetParent(overlay.transform, false);
        var strip = stripObject.AddComponent<RectTransform>();
        strip.anchorMin = new Vector2(0f, 0f);
        strip.anchorMax = new Vector2(1f, 0f);
        strip.pivot = new Vector2(0.5f, 0f);
        strip.sizeDelta = new Vector2(0f, height * Gamble.ReelCells);
        strip.anchoredPosition = Vector2.zero;

        var rarities = Gamble.ReelStrip(Math.Max(0, startRarity), reel.Outcome.Rarity, Gamble.ReelCells, Rng);
        for (var i = 0; i < rarities.Length; i++)
        {
            var last = i == rarities.Length - 1;
            var grey = (i == 0 && startRarity < 0) || (last && reel.Outcome.Dud);
            AddCell(reel.Card, strip, i, height, rarities[i], grey, last ? Gamble.LandingText(reel.Outcome) : null);
        }

        // The strip runs upward (cell i sits i cells above the window) and scrolls down, like a real reel.
        reel.Overlay = overlay;
        reel.Strip = strip;
        reel.CellHeight = height;
    }

    private static void AddCell(StoreCard card, RectTransform strip, int index, float height, int rarity, bool grey, string? landing)
    {
        var color = grey ? new Color(0.4f, 0.4f, 0.4f) : RarityColors[Math.Clamp(rarity, 0, 3)];
        var cell = new GameObject("ARC_ReelCell");
        cell.transform.SetParent(strip, false);
        var rect = cell.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.sizeDelta = new Vector2(-16f, height - 16f);
        rect.anchoredPosition = new Vector2(0f, index * height + 8f);
        var image = cell.AddComponent<Image>();
        image.color = new Color(color.r * 0.35f, color.g * 0.35f, color.b * 0.35f, 1f);
        var outline = cell.AddComponent<Outline>();
        outline.effectColor = color;
        outline.effectDistance = new Vector2(5f, -5f);

        var label = Text(card, cell.transform, grey ? "DUD" : RarityNames[Math.Clamp(rarity, 0, 3)], 34f, color);
        var labelRect = label.rectTransform;
        labelRect.anchorMin = new Vector2(0f, 0.45f);
        labelRect.anchorMax = new Vector2(1f, 0.75f);
        if (landing == null) return;
        var sub = Text(card, cell.transform, landing, 46f, landing is "DOWN" or "DUD" ? new Color(0.95f, 0.4f, 0.4f) : new Color(0.5f, 1f, 0.55f));
        sub.rectTransform.anchorMin = new Vector2(0f, 0.2f);
        sub.rectTransform.anchorMax = new Vector2(1f, 0.45f);
    }

    private static TMP_Text Text(Component fontSource, Transform parent, string text, float size, Color color)
    {
        var go = new GameObject("ARC_Text");
        go.transform.SetParent(parent, false);
        var rect = go.AddComponent<RectTransform>();
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
        var label = go.AddComponent<TextMeshProUGUI>();
        CopyFont(fontSource, label);
        label.text = text;
        label.fontSize = size;
        label.color = color;
        label.alignment = TextAlignmentOptions.Center;
        label.enableWordWrapping = false;
        label.raycastTarget = false;
        return label;
    }

    /// <summary>The PULL lever, right of the cards: a tall gold-rimmed button with a red knob on top.</summary>
    private static void BuildLever(StorePanel panel)
    {
        ModLog.StepOnce("gamble-lever", "GambleShop: first lever");
        var root = new GameObject("ARC_GambleLever");
        root.transform.SetParent(panel.transform, false);
        var rect = root.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(1f, 0.5f);
        rect.anchorMax = new Vector2(1f, 0.5f);
        rect.pivot = new Vector2(1f, 0.5f);
        rect.anchoredPosition = new Vector2(-60f, 0f);
        rect.sizeDelta = new Vector2(150f, 230f);

        var rim = root.AddComponent<Image>();
        rim.color = new Color(1f, 0.78f, 0.3f, 1f);
        var button = root.AddComponent<Button>();
        button.targetGraphic = rim;
        var colors = button.colors;
        colors.disabledColor = new Color(0.45f, 0.4f, 0.4f, 0.8f);
        button.colors = colors;
        var handler = DelegateSupport.ConvertDelegate<UnityAction>(new Action(Pull))!;
        Handlers.Add(handler);
        button.onClick.AddListener(handler);

        var face = new GameObject("ARC_LeverFace");
        face.transform.SetParent(root.transform, false);
        var faceRect = face.AddComponent<RectTransform>();
        faceRect.anchorMin = Vector2.zero;
        faceRect.anchorMax = Vector2.one;
        faceRect.offsetMin = new Vector2(6f, 6f);
        faceRect.offsetMax = new Vector2(-6f, -6f);
        var faceImage = face.AddComponent<Image>();
        faceImage.color = new Color(0.55f, 0.1f, 0.14f, 1f);
        faceImage.raycastTarget = false;

        var knob = new GameObject("ARC_LeverKnob");
        knob.transform.SetParent(root.transform, false);
        var knobRect = knob.AddComponent<RectTransform>();
        knobRect.anchorMin = new Vector2(0.5f, 1f);
        knobRect.anchorMax = new Vector2(0.5f, 1f);
        knobRect.sizeDelta = new Vector2(44f, 44f);
        knobRect.anchoredPosition = new Vector2(0f, 10f);
        var knobImage = knob.AddComponent<Image>();
        knobImage.color = new Color(0.9f, 0.15f, 0.15f, 1f);
        knobImage.raycastTarget = false;

        var label = Text(panel, root.transform, "PULL", 30f, new Color(1f, 0.85f, 0.4f));
        label.rectTransform.anchorMin = Vector2.zero;
        label.rectTransform.anchorMax = Vector2.one;
        label.enableWordWrapping = true;

        _lever = root;
        _leverButton = button;
        _leverLabel = label;
    }

    private static void CopyFont(Component source, TMP_Text target)
    {
        var sample = source.GetComponentInChildren<TMP_Text>(true);
        if (sample == null || sample.font == null) return;
        target.font = sample.font;
        target.fontSharedMaterial = sample.fontSharedMaterial;
    }

    /// <summary>A short message at the top of the shop for a couple of seconds.</summary>
    private static void Toast(string message, bool good)
    {
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        if (panel == null) return;
        if (_toast == null)
        {
            var text = Text(panel, panel.transform, "", 44f, Color.white);
            var rect = text.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.84f);
            rect.anchorMax = new Vector2(0.5f, 0.84f);
            rect.sizeDelta = new Vector2(1000f, 80f);
            text.outlineWidth = 0.2f;
            text.outlineColor = new Color32(20, 10, 30, 255);
            _toast = text;
        }

        _toast.color = good ? new Color(1f, 0.84f, 0.35f) : new Color(0.95f, 0.55f, 0.45f);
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
            _keyName = "";
            return;
        }

        if (Enum.TryParse<Key>(text, true, out var key) && key != Key.None)
        {
            _key = key;
            _keyName = text.ToUpperInvariant();
            return;
        }

        ModLog.WarnOnce("gamble-key", $"GambleShop: [General] GambleKey '{text}' is not a key name; using G.");
        _key = Key.G;
        _keyName = "G";
    }

    private static void CloseShop()
    {
        if (_spinning)
        {
            var anyLanded = Reels.Exists(r => r.Landed);
            if (!anyLanded) Charges.Refund();
            ModLog.Info($"GambleShop: the shop closed mid-spin; the cards that hadn't landed keep their old rarity{(anyLanded ? "" : " and the pull is given back")}.");
        }

        _wasOpen = false;
        _spinning = false;
        foreach (var reel in Reels)
            if (reel.Overlay != null) Object.Destroy(reel.Overlay);
        Reels.Clear();
        if (_toast != null) _toast.gameObject.SetActive(false);
        if (_lever != null) Object.Destroy(_lever);
        _lever = null;
        _leverButton = null;
        _leverLabel = null;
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
