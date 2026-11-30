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
        public int[] Strip = Array.Empty<int>();
        public readonly Dictionary<int, RectTransform> Faces = new(); // StartFace, ResultFace, or a rarity 0-3
        public float CellHeight;
        public bool Landed;
    }

    private const int StartFace = -1;
    private const int ResultFace = -2;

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

        if (!_spinning) AnimateLever(99f);
        var canPull = !_spinning && Charges.Left > 0 && AnyGambleable(panel!);
        if (_leverButton != null) _leverButton.interactable = canPull;
        if (_leverLabel != null)
        {
            var text = Gamble.LeverText(Charges.Left, _keyName).Replace(" (", "\n(").Replace(") [", ")\n[");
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
            BuildReel(manager, reel, dud ? -1 : rarity);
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
        GambleCapture.StartPull();
        ModLog.Info($"GambleShop: pull! {Reels.Count} reel(s), {Charges.Left} pull(s) left.");
    }

    /// <summary>Moves the reels; a reel that reaches its stop time lands and its card is swapped.</summary>
    private static void Spin(StoreManager manager, StorePanel panel, float now)
    {
        var elapsed = now - _spinStart;
        AnimateLever(elapsed);
        var allLanded = true;
        foreach (var reel in Reels)
        {
            if (reel.Landed) continue;
            PlaceFaces(reel, Gamble.ReelPosition(elapsed, reel.StopAt, Gamble.ReelCells));

            if (elapsed < reel.StopAt + 0.15f)
            {
                allLanded = false;
                continue;
            }

            reel.Landed = true;
            GambleCapture.Shot("landed" + Reels.IndexOf(reel));
            if (reel.Overlay != null) Object.Destroy(reel.Overlay);
            reel.Overlay = null;
            if (panel.isOpen && !panel.HasChosenCard) Swap(manager, panel, reel.Old, reel.Next);
        }

        GambleCapture.During(elapsed);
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
    /// The reel over a card: a masked window the size of the card in which copies of the game's own card scroll down,
    /// one copy per face: the card as it was (first cell), the card at each rarity (the cells in between) and the card it
    /// lands on (last cell). Only the two cells in the window are shown, so a strip of any length needs at most 6 copies.
    /// </summary>
    private static void BuildReel(StoreManager manager, Reel reel, int startRarity)
    {
        ModLog.StepOnce("gamble-reel", "GambleShop: first reel");
        var cardRect = reel.Card.transform.TryCast<RectTransform>();
        var size = cardRect != null && cardRect.rect.height > 10f ? cardRect.rect.size : new Vector2(300f, 440f);

        var overlay = new GameObject("ARC_GambleReel");
        overlay.transform.SetParent(reel.Card.transform, false);
        var rect = overlay.AddComponent<RectTransform>();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(-6f, -6f);
        rect.offsetMax = new Vector2(6f, 6f);
        var back = overlay.AddComponent<Image>();
        back.color = new Color(0.06f, 0.03f, 0.1f, 1f);
        overlay.AddComponent<RectMask2D>();
        reel.Overlay = overlay;
        reel.CellHeight = size.y + 12f;
        reel.Strip = Gamble.ReelStrip(Math.Max(0, startRarity), reel.Outcome.Rarity, Gamble.ReelCells, Rng);

        var item = reel.Old.TryCast<ImprovementItem>()!;
        AddFace(reel, StartFace, reel.Old, size);
        AddFace(reel, ResultFace, reel.Next, size);
        for (var r = Gamble.Common; r <= Gamble.Legendary; r++)
        {
            var atRarity = FindRarity(manager, item, (RarityType)r);
            if (atRarity != null) AddFace(reel, r, atRarity, size);
        }

        PlaceFaces(reel, 0f);
    }

    /// <summary>
    /// A still copy of the card showing <paramref name="item"/>: the card is cloned while inactive (so none of its game
    /// code wakes up), set up through the game's own Setup with the original's services, then stripped of everything
    /// but its visuals.
    /// </summary>
    private static void AddFace(Reel reel, int key, StoreItem item, Vector2 size)
    {
        var holder = new GameObject("ARC_FaceHolder");
        holder.SetActive(false);
        holder.transform.SetParent(reel.Overlay!.transform, false);
        holder.AddComponent<RectTransform>();
        var copy = Object.Instantiate(reel.Card.gameObject, holder.transform);
        copy.name = "ARC_ReelFace";
        // The card already holds this reel (and its faces): drop that from the copy, or each face would copy the last.
        for (var i = copy.transform.childCount - 1; i >= 0; i--)
        {
            var child = copy.transform.GetChild(i);
            if (child.name.StartsWith("ARC_", StringComparison.Ordinal)) Object.DestroyImmediate(child.gameObject);
        }

        try
        {
            var card = copy.GetComponent<StoreCard>();
            if (card != null)
            {
                card.SpellInformationProvider = reel.Card.SpellInformationProvider;
                card.LocalPlayer = reel.Card.LocalPlayer;
                card.banManager = reel.Card.banManager;
                card.pinManager = reel.Card.pinManager;
                card.storeManager = reel.Card.storeManager;
                var spellCard = card.TryCast<SpellImprovementCard>();
                var spellOriginal = reel.Card.TryCast<SpellImprovementCard>();
                if (spellCard != null && spellOriginal != null) spellCard.gameplayPlayerManager = spellOriginal.gameplayPlayerManager;
                card.Setup(item, reel.Card.orderIndex, reel.Card.SpellInformationProvider);
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-face-setup", $"GambleShop: a reel card's Setup failed ({ex.GetType().Name}: {ex.Message}); it may show the old texts.");
        }

        StripToVisuals(copy);
        var rect = copy.transform.TryCast<RectTransform>()!;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        copy.transform.SetParent(reel.Overlay!.transform, false);
        Object.Destroy(holder);
        copy.SetActive(false);
        reel.Faces[key] = rect;
    }

    /// <summary>Removes the card's game code, buttons and animators from a copy; keeps images, texts and layout.</summary>
    private static void StripToVisuals(GameObject copy)
    {
        foreach (var view in copy.GetComponentsInChildren<BanView>(true))
            if (view.banButton != null) view.banButton.gameObject.SetActive(false);
        foreach (var view in copy.GetComponentsInChildren<PinView>(true))
            if (view.pinButton != null) view.pinButton.gameObject.SetActive(false);

        foreach (var behaviour in copy.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (behaviour == null) continue;
            if (behaviour.TryCast<Graphic>() != null) continue; // Image, TMP texts
            if (behaviour.TryCast<LayoutGroup>() != null || behaviour.TryCast<LayoutElement>() != null) continue;
            if (behaviour.TryCast<ContentSizeFitter>() != null || behaviour.TryCast<BaseMeshEffect>() != null) continue;
            if (behaviour.TryCast<Mask>() != null || behaviour.TryCast<RectMask2D>() != null) continue;
            if (behaviour.TryCast<UnityEngine.Localization.Components.LocalizeStringEvent>() != null) continue; // fills in the texts
            Object.DestroyImmediate(behaviour);
        }

        foreach (var animator in copy.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(animator);
        foreach (var group in copy.GetComponentsInChildren<CanvasGroup>(true))
        {
            group.alpha = 1f;
            group.interactable = false;
            group.blocksRaycasts = false;
        }

        foreach (var graphic in copy.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
    }

    /// <summary>Shows the two faces in the window at reel position <paramref name="pos"/> (in cells) and hides the rest.</summary>
    private static void PlaceFaces(Reel reel, float pos)
    {
        var top = (int)Math.Floor(pos);
        var shown = new HashSet<int>();
        for (var cell = top; cell <= top + 1 && cell < reel.Strip.Length; cell++)
        {
            var key = cell == 0 ? StartFace : cell == reel.Strip.Length - 1 ? ResultFace : reel.Strip[cell];
            if (!reel.Faces.TryGetValue(key, out var face) || face == null || shown.Contains(key)) continue;
            shown.Add(key);
            // Cell n sits n cells above the window and the reel scrolls down: offset = (n - pos) cells.
            face.anchoredPosition = new Vector2(0f, (cell - pos) * reel.CellHeight);
            if (!face.gameObject.activeSelf) face.gameObject.SetActive(true);
        }

        foreach (var pair in reel.Faces)
            if (!shown.Contains(pair.Key) && pair.Value != null && pair.Value.gameObject.activeSelf) pair.Value.gameObject.SetActive(false);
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

    /// <summary>
    /// The lever, right of the cards: a tall cabinet (the game's reroll-button art when it has one) with a slot for the
    /// arm, a chrome arm with a red ball that drops on a pull, and PULL / pulls left / key underneath. The whole cabinet
    /// is the button.
    /// </summary>
    private static void BuildLever(StorePanel panel)
    {
        ModLog.StepOnce("gamble-lever", "GambleShop: first lever");
        var root = new GameObject("ARC_GambleLever");
        root.transform.SetParent(panel.transform, false);
        var rect = root.AddComponent<RectTransform>();
        rect.anchorMin = new Vector2(1f, 0.5f);
        rect.anchorMax = new Vector2(1f, 0.5f);
        rect.pivot = new Vector2(1f, 0.5f);
        rect.anchoredPosition = new Vector2(-40f, -20f);
        rect.sizeDelta = new Vector2(LeverWidth, LeverHeight);

        var cabinet = root.AddComponent<Image>();
        var art = panel.rerollButton != null ? panel.rerollButton.GetComponentInChildren<Image>(true) : null;
        if (art != null && art.sprite != null)
        {
            cabinet.sprite = art.sprite;
            cabinet.type = art.type;
            cabinet.color = new Color(1f, 0.78f, 0.35f, 1f);
        }
        else
        {
            cabinet.color = new Color(0.55f, 0.1f, 0.14f, 1f);
            root.AddComponent<Outline>().effectColor = new Color(1f, 0.78f, 0.3f);
        }

        var button = root.AddComponent<Button>();
        button.targetGraphic = cabinet;
        var colors = button.colors;
        colors.disabledColor = new Color(0.5f, 0.45f, 0.45f, 0.85f);
        button.colors = colors;
        var handler = DelegateSupport.ConvertDelegate<UnityAction>(new Action(Pull))!;
        Handlers.Add(handler);
        button.onClick.AddListener(handler);

        // The arm's track, then the arm (a chrome bar hanging from the ball) and the ball.
        var track = Box(root.transform, "ARC_LeverTrack", new Color(0.08f, 0.04f, 0.06f, 1f), new Vector2(26f, LeverTravel + 40f));
        track.anchoredPosition = new Vector2(0f, LeverTop - LeverTravel / 2f);
        var arm = Box(root.transform, "ARC_LeverArm", new Color(0.82f, 0.84f, 0.88f, 1f), new Vector2(14f, 40f));
        var ball = Box(root.transform, "ARC_LeverBall", new Color(0.92f, 0.12f, 0.12f, 1f), new Vector2(LeverBall, LeverBall));
        var circle = Circle();
        if (circle != null) ball.GetComponent<Image>().sprite = circle;

        var label = Text(panel, root.transform, "PULL", 34f, new Color(1f, 0.88f, 0.45f));
        label.rectTransform.anchorMin = new Vector2(0f, 0f);
        label.rectTransform.anchorMax = new Vector2(1f, 0.34f);
        label.enableWordWrapping = true;
        label.outlineWidth = 0.25f;
        label.outlineColor = new Color32(40, 10, 10, 255);

        _lever = root;
        _leverButton = button;
        _leverLabel = label;
        _leverArm = arm;
        _leverBall = ball;
        AnimateLever(99f);
    }

    private const float LeverWidth = 200f;
    private const float LeverHeight = 470f;
    private const float LeverTop = 150f;
    private const float LeverTravel = 170f;
    private const float LeverBall = 74f;

    private static RectTransform? _leverArm;
    private static RectTransform? _leverBall;

    /// <summary>The ball drops in 0.25 s on a pull and springs back over the next 0.5 s.</summary>
    private static void AnimateLever(float sincePull)
    {
        if (_leverBall == null || _leverArm == null) return;
        var down = sincePull < 0.25f ? sincePull / 0.25f : sincePull < 0.75f ? 1f - (sincePull - 0.25f) / 0.5f : 0f;
        down = Math.Clamp(down, 0f, 1f);
        var y = LeverTop - LeverTravel * down;
        _leverBall.anchoredPosition = new Vector2(0f, y + 20f);
        var length = Math.Max(20f, y - (LeverTop - LeverTravel) + 30f);
        _leverArm.sizeDelta = new Vector2(14f, length);
        _leverArm.anchoredPosition = new Vector2(0f, y + 20f - length / 2f);
    }

    private static RectTransform Box(Transform parent, string name, Color color, Vector2 size)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var rect = go.AddComponent<RectTransform>();
        rect.sizeDelta = size;
        var image = go.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return rect;
    }

    private static Sprite? _circle;

    /// <summary>A soft white disc made once at runtime (the lever's ball).</summary>
    private static Sprite? Circle()
    {
        if (_circle != null) return _circle;
        try
        {
            const int n = 64;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "ARC_Circle" };
            for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var dx = x - n / 2f + 0.5f;
                var dy = y - n / 2f + 0.5f;
                var d = (float)Math.Sqrt(dx * dx + dy * dy) / (n / 2f);
                var a = Math.Clamp((1f - d) * 12f, 0f, 1f);
                var shade = Math.Clamp(1.15f - (float)Math.Sqrt((dx + 10) * (dx + 10) + (dy - 10) * (dy - 10)) / n, 0.55f, 1f);
                tex.SetPixel(x, y, new Color(shade, shade, shade, a));
            }

            tex.Apply();
            _circle = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
            _circle.name = "ARC_Circle";
            Object.DontDestroyOnLoad(tex);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-circle", $"GambleShop: can't make the lever ball ({ex.Message}); it stays square.");
        }

        return _circle;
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
        _leverArm = null;
        _leverBall = null;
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
