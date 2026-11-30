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
    private const float ToastSeconds = 3f;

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
        public Vector2 FaceHome;
        public Vector2 ContentCentre; // the card's drawn centre relative to a face's pivot
        public float ContentHeight; // the card's drawn height (the window without its soft edges)
        public float ContentWidth;
        public RectTransform? Window;
        public readonly List<(CanvasGroup Group, float Alpha, bool Added)> Hidden = new();
        public readonly List<Graphic> HiddenGraphics = new();
        public bool Landed;
        public int LastCell = -1;
        public bool Latched; // the stop sound played (the reel then dips and settles before it counts as landed)
        public bool Teased; // the last reel held longer after all the others won
        public float Pan; // left / centre / right card
        public readonly Dictionary<RectTransform, List<(Graphic G, Color C)>> FaceColours = new();
    }

    /// <summary>Landed reels' result faces, kept over the new card until it has finished flying in (or 1.5 s).</summary>
    private static readonly List<(GameObject Overlay, IntPtr Item, float Since)> Lingering = new();

    /// <summary>
    /// The new cards' parts switched off while their result face still covers them: the game's fly-in (a big badge,
    /// a second row of level dots) would otherwise show around the face for a few frames.
    /// </summary>
    private static readonly Dictionary<IntPtr, List<Graphic>> FlyingIn = new();

    private static void UpdateLingering(StorePanel panel, float now)
    {
        for (var i = Lingering.Count - 1; i >= 0; i--)
        {
            var (overlay, item, since) = Lingering[i];
            var done = overlay == null || now - since > 1.5f;
            if (!done && now - since > 0.1f)
            {
                var cards = panel.activeImprovementCards;
                for (var c = 0; cards != null && c < cards.Count; c++)
                    if (cards[c] != null && cards[c].storeItem != null && cards[c].storeItem.Pointer == item && cards[c].HasSpawnAnimationFinished)
                        done = true;
            }

            if (!done) continue;
            if (overlay != null) Object.Destroy(overlay);
            Lingering.RemoveAt(i);
            ShowFlyingIn(item);
            if (Duds.Contains(item)) DudTag(panel, item);
        }
    }

    /// <summary>LateUpdate: the lingering cards' own parts stay off until their face goes (the card re-enables some).</summary>
    private static void HideFlyingIn()
    {
        if (Lingering.Count == 0) return;
        var cards = NetworkSingleton<StoreManager>.Instance?.storePanel?.activeImprovementCards;
        if (cards == null) return;
        foreach (var (overlay, item, _) in Lingering)
        {
            if (overlay == null) continue;
            for (var c = 0; c < cards.Count; c++)
            {
                var card = cards[c];
                if (card == null || card.storeItem == null || card.storeItem.Pointer != item) continue;
                if (!FlyingIn.TryGetValue(item, out var off)) FlyingIn[item] = off = new List<Graphic>();
                foreach (var graphic in card.GetComponentsInChildren<Graphic>(false))
                {
                    if (graphic == null || !graphic.enabled || UnderReel(graphic.transform, card.transform)) continue;
                    graphic.enabled = false;
                    off.Add(graphic);
                }
            }
        }
    }

    /// <summary>
    /// A dud card says so on its face ("DUD: NO BONUS" in grey under its description), so "+0%" doesn't look like a
    /// bug. The tag lives on the card and goes with it; a reel built on the card removes it first.
    /// </summary>
    private static void DudTag(StorePanel panel, IntPtr item)
    {
        try
        {
            var cards = panel.activeImprovementCards;
            for (var c = 0; cards != null && c < cards.Count; c++)
            {
                var card = cards[c];
                if (card == null || card.storeItem == null || card.storeItem.Pointer != item) continue;
                if (card.transform.Find("ARC_DudTag") != null) return;
                var b = CardBox(card, ReferenceCardSize(panel));
                var rect = card.transform.TryCast<RectTransform>();
                var pivot = rect != null ? rect.pivot : new Vector2(0.5f, 0.5f);
                var label = Text(FontSource(panel), card.transform, "DUD: NO BONUS", Math.Max(28f, b.Height * 0.045f), new Color(0.72f, 0.7f, 0.68f));
                label.gameObject.name = "ARC_DudTag";
                foreach (var t in card.GetComponentsInChildren<TMP_Text>(false))
                {
                    // the "+0%" line is struck through and dimmed: it's what the dud gives, not a broken number
                    if (t == null || t == label || UnderReel(t.transform, card.transform) || t.text == null) continue;
                    if (!System.Text.RegularExpressions.Regex.IsMatch(t.text, "(?<![\\d.,])0(?![\\d.,])")) continue;
                    t.fontStyle |= FontStyles.Strikethrough;
                    t.alpha = 0.55f;
                }
                label.outlineWidth = 0.2f;
                label.outlineColor = new Color32(18, 12, 20, 255);
                var r = label.rectTransform;
                r.anchorMin = pivot;
                r.anchorMax = pivot;
                r.sizeDelta = new Vector2(b.Width, b.Height * 0.08f);
                r.anchoredPosition = new Vector2(b.CentreX, b.CentreY - b.Height * 0.085f);
                ModLog.InfoOnce("gamble-dud-tag", "GambleShop: first dud tag on a card.");
                return;
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-dud-tag", $"GambleShop: no dud tag ({ex.Message}).");
        }
    }

    private static void ShowFlyingIn(IntPtr item)
    {
        if (!FlyingIn.TryGetValue(item, out var off)) return;
        FlyingIn.Remove(item);
        foreach (var graphic in off)
            if (graphic != null) graphic.enabled = true;
    }

    private static void ClearLingering()
    {
        foreach (var (overlay, item, _) in Lingering)
        {
            if (overlay != null) Object.Destroy(overlay);
            ShowFlyingIn(item);
        }

        Lingering.Clear();
        foreach (var item in new List<IntPtr>(FlyingIn.Keys)) ShowFlyingIn(item);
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
            Charges.Reset(ChargesThisMission());
            if (Charges.Left > 0)
                ModLog.Info($"GambleShop: {Charges.Left} pull(s) this mission, Loaded Dice {(_loadedDice ? "on" : "off")}.");
        }

        if (ChargesThisMission() <= 0) return;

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

        if (_lever == null)
        {
            BuildLever(panel!);
            _shopShotAt = now + 3.5f; // [Debug] GambleCaptures: one look at the shop with the lever in place
        }
        PlaceLever(panel!);
        AnimatePops(now);
        AnimateDrains(now);
        AnimateLeverGlint(now);
        GambleFx.Update();
        AnimateToast(now);
        WatchToastCards(panel!);
        if (_spinning) Spin(manager!, panel!, now);
        UpdateLingering(panel!, now);

        if (!_spinning) AnimateLever(99f);
        var canPull = !_spinning && Charges.Left > 0 && AnyGambleable(panel!);
        if (_leverButton != null) _leverButton.interactable = canPull;
        if (_leverLabel != null)
        {
            var text = Gamble.LeverCaption(Charges.Left, _keyName);
            if (_leverLabel.text != text) _leverLabel.text = text;
        }

        var keyboard = Keyboard.current;
        if (keyboard != null && _key != Key.None && keyboard[_key].wasPressedThisFrame)
        {
            if (canPull) Pull();
            else ModLog.Info($"GambleShop: {_keyName} pressed but no pull: {WhyNot(panel!)}.");
        }

        if (_shopShotAt > 0f && now >= _shopShotAt)
        {
            _shopShotAt = 0f;
            GambleCapture.ShopShot();
        }

        if (_toast != null && _toast.gameObject.activeSelf && now > _toastUntil) _toast.gameObject.SetActive(false);
    }

    /// <summary>The card's rarity (0-3) when it can be gambled (a stat card), else null.</summary>
    internal static int? GambleRarity(StoreItem item)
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

    private static float _shopShotAt;

    /// <summary>Why a pull can't happen right now (for the log).</summary>
    private static string WhyNot(StorePanel panel)
    {
        if (_spinning) return "the reels are still spinning";
        if (Charges.Left <= 0) return "no pulls left this mission";
        var cards = panel.activeImprovementCards;
        if (cards == null || cards.Count == 0) return "the shop has no cards yet";
        var parts = new List<string>();
        for (var i = 0; i < cards.Count; i++)
        {
            var c = cards[i];
            if (c == null || c.storeItem == null) parts.Add("empty");
            else if (!c.HasSpawnAnimationFinished) parts.Add("still flying in");
            else if (c.IsBanned) parts.Add("banned");
            else if (c.IsPinned) parts.Add("pinned");
            else if (GambleRarity(c.storeItem) == null) parts.Add("not a stat card");
            else parts.Add("ok");
        }

        return "cards: " + string.Join(", ", parts);
    }

    /// <summary>The mission's pulls; a hands-free self-test (Test Kit) gets at least 3 so its steps can pull.</summary>
    private static int ChargesThisMission() =>
        KitSelfTest.Active ? Math.Max(MissionBonuses.GambleCharges, 5) : MissionBonuses.GambleCharges;

    // ---- for the self-test steps (KitSelfTest) ----

    /// <summary>One card of the last pull: the shop item it showed, the one it landed on, and the roll.</summary>
    internal readonly record struct PulledCard(IntPtr Old, IntPtr Next, int OldRarity, bool WasDud, GambleOutcome Outcome);

    internal static readonly List<PulledCard> LastPull = new();
    internal static bool Spinning => _spinning || Lingering.Count > 0;
    internal static int PullsLeft => Charges.Left;

    /// <summary>In a mission where the local wizard has Gamble (see <see cref="GambleApi"/>).</summary>
    internal static bool CanGamble => _missionId != 0 && ChargesThisMission() > 0;

    /// <summary>One more pull this mission, e.g. from the Trinkets mod's Lucky Coin; false outside a Gamble mission.</summary>
    internal static bool AddPull(string source)
    {
        if (!CanGamble) return false;
        Charges.Refund();
        ModLog.Info($"GambleShop: +1 pull from {source}; {Charges.Left} pull(s) left.");
        return true;
    }
    internal static bool LeverReady => _lever != null && _leverPlaced && _lever.activeSelf;
    /// <summary>When each reel of the last pull stops (s after the pull, tease included); the self-test times its shots by them.</summary>
    internal static readonly List<float> StopTimes = new();

    /// <summary>Self-test only: every card of the next pulls rolls this (0 wins, 0.999 loses) so duds and jackpots get a look.</summary>
    internal static double? ForcedRoll;

    /// <summary>Dud tags on the shop's cards right now.</summary>
    internal static int DudTags()
    {
        var cards = NetworkSingleton<StoreManager>.Instance?.storePanel?.activeImprovementCards;
        var n = 0;
        for (var i = 0; cards != null && i < cards.Count; i++)
            if (cards[i] != null && cards[i].transform.Find("ARC_DudTag") != null) n++;
        return n;
    }

    /// <summary>Dud cards in the shop right now.</summary>
    internal static int DudCards()
    {
        var cards = NetworkSingleton<StoreManager>.Instance?.storePanel?.activeImprovementCards;
        var n = 0;
        for (var i = 0; cards != null && i < cards.Count; i++)
            if (cards[i] != null && cards[i].storeItem != null && Duds.Contains(cards[i].storeItem.Pointer)) n++;
        return n;
    }

    internal static RectTransform? LeverRect => _lever != null ? _lever.transform.TryCast<RectTransform>() : null;
    internal static string? LastToast => _toast != null && _toast.gameObject.activeSelf ? _toast.text : null;

    /// <summary>Clicks the lever's button as a player would (false when it can't be clicked).</summary>
    internal static bool ClickLever()
    {
        if (_leverButton == null || !_leverButton.interactable || _lever == null || !_lever.activeInHierarchy) return false;
        _leverButton.onClick.Invoke();
        return true;
    }

    /// <summary>A pull could start now (not spinning, a pull left, a stat card that has finished flying in).</summary>
    internal static bool CanPull
    {
        get
        {
            var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
            return panel != null && !_spinning && Charges.Left > 0 && AnyGambleable(panel);
        }
    }

    /// <summary>What the key does (G by default) when pressed: a pull if one can happen.</summary>
    internal static bool PressKey()
    {
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        if (panel == null || _spinning || Charges.Left <= 0 || !AnyGambleable(panel)) return false;
        Pull();
        return true;
    }

    /// <summary>The cards' drawn box and the lever's box, both in the panel's space (for the placement check).</summary>
    /// <summary>
    /// The bottom of the cards at rest: the median of their bottoms (at most one card is hovered/selected and grown).
    /// The summary line goes under this; null when no card is measurable.
    /// </summary>
    internal static float? SettledBottom()
    {
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        if (panel == null) return null;
        var reference = ReferenceCardSize(panel);
        var list = panel.activeImprovementCards;
        var bottoms = new List<float>();
        for (var i = 0; list != null && i < list.Count; i++)
        {
            if (list[i] == null || !list[i].gameObject.activeInHierarchy) continue;
            var b = CardBoxIn(panel.transform, list[i], reference);
            if (b.Height >= 50f) bottoms.Add(b.MinY);
        }

        if (bottoms.Count == 0) return null;
        bottoms.Sort();
        return bottoms[bottoms.Count / 2];
    }

    internal static bool LeverAndCards(out UiBox cards, out UiBox lever)
    {
        cards = default;
        lever = default;
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        var rect = LeverRect;
        if (panel == null || rect == null) return false;
        var reference = ReferenceCardSize(panel);
        var list = panel.activeImprovementCards;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (var i = 0; list != null && i < list.Count; i++)
        {
            if (list[i] == null || !list[i].gameObject.activeInHierarchy) continue;
            var b = CardBoxIn(panel.transform, list[i], reference);
            if (b.Height < 50f) continue;
            minX = Math.Min(minX, b.MinX);
            minY = Math.Min(minY, b.MinY);
            maxX = Math.Max(maxX, b.MaxX);
            maxY = Math.Max(maxY, b.MaxY);
        }

        if (maxX < minX) return false;
        cards = new UiBox(minX, minY, maxX, maxY);
        lever = RectIn(panel.transform, rect);
        return true;
    }

    /// <summary>
    /// What a player could wrongly see mid-spin: drawn parts of the real cards under spinning reels (should be 0), reel
    /// face parts reaching outside their window that are not clipped by it (should be 0), and nested Canvases on the
    /// faces (they escape the clipping; should be 0).
    /// </summary>
    internal static (int CardShowing, int Unclipped, int Canvases, string Example) SpinAudit()
    {
        int showing = 0, unclipped = 0, canvases = 0;
        var example = "";
        foreach (var reel in Reels)
        {
            if (reel.Landed || reel.Card == null || reel.Window == null) continue;
            var cardT = reel.Card.transform;
            foreach (var g in reel.Card.GetComponentsInChildren<Graphic>(false))
            {
                // strict: any switched-on part with colour counts, whatever its CanvasGroup fade (fades let texts through before)
                if (g == null || !g.enabled || UnderReel(g.transform, cardT) || g.color.a < 0.02f) continue;
                showing++;
                if (example.Split(';').Length <= 3 && !example.Contains(g.name))
                    example += $"card part on: {g.name} (alpha {g.color.a * EffectiveAlpha(g.transform):0.00}); ";
            }

            var window = RectIn(reel.Window.transform, reel.Window);
            // a little room for the card's own glow, which the real card spreads past its frame as well
            var padX = window.Width * 0.06f;
            var padY = window.Height * 0.06f;
            foreach (var face in reel.Faces.Values)
            {
                if (face == null || !face.gameObject.activeInHierarchy) continue;
                canvases += face.GetComponentsInChildren<Canvas>(true).Length;
                foreach (var g in face.GetComponentsInChildren<Graphic>(false))
                {
                    if (g == null || !g.enabled || g.color.a < 0.02f) continue;
                    var b = RectIn(reel.Window.transform, g.rectTransform);
                    var outside = b.MinX < window.MinX - padX || b.MaxX > window.MaxX + padX || b.MinY < window.MinY - padY || b.MaxY > window.MaxY + padY;
                    if (!outside) continue; // (clipping can't be trusted: the card shaders ignore it, so only position counts)
                    unclipped++;
                    if (example.Length == 0) example = FormattableString.Invariant($"face part outside the card: {g.name} y {b.MinY:0}..{b.MaxY:0} vs {window.MinY:0}..{window.MaxY:0}");
                }
            }
        }

        return (showing, unclipped, canvases, example);
    }

    private static float EffectiveAlpha(Transform t)
    {
        var a = 1f;
        for (var p = t; p != null; p = p.parent)
        {
            var group = p.GetComponent<CanvasGroup>();
            if (group == null) continue;
            a *= group.alpha;
            if (group.ignoreParentGroups) break;
        }

        return a;
    }

    /// <summary>Texts on the lever itself (should be none; the caption hangs under it).</summary>
    internal static int TextsOnLever()
    {
        if (_lever == null) return 0;
        var n = 0;
        foreach (var t in _lever.GetComponentsInChildren<TMP_Text>(false))
            if (t != null && t.name != "ARC_LeverCaption" && t != _toast && t.text.Length > 0) n++;
        return n;
    }

    /// <summary>Reel overlays or hidden card parts still left over (should be none once every reel has landed).</summary>
    internal static int Leftovers()
    {
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        if (panel == null) return 0;
        var count = 0;
        foreach (var t in panel.GetComponentsInChildren<Transform>(true))
            if (t != null && (t.name == "ARC_GambleReel" || t.name == "ARC_ReelFace")) count++;
        foreach (var reel in Reels) count += reel.Hidden.Count;
        count += Lingering.Count + FlyingIn.Count;
        return count;
    }

    private static void Pull()
    {
        ModLog.InfoOnce("gamble-first-pull-call", "GambleShop: first pull (lever click or key).");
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

        HideToast(); // last pull's summary goes as the next one starts
        Reels.Clear();
        Outcomes.Clear();
        LastPull.Clear();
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
            var outcome = Gamble.Resolve(rarity, dud, ForcedRoll ?? Rng.NextDouble(), _loadedDice);
            var next = Outcome(manager, item, outcome);
            if (next == null && !dud && outcome.Rarity != rarity)
            {
                // no card at that rarity (no Legendary Movement Speed in the game): this rarity is the card's top or bottom
                ModLog.InfoOnce("gamble-edge-" + item.Stat + "-" + outcome.Rarity,
                    $"GambleShop: no {(RarityType)outcome.Rarity} '{old.TitleEntry}' in the game; {(RarityType)rarity} is its {(outcome.Won ? "top (a win is x1.5)" : "bottom (a loss is a dud)")}.");
                outcome = Gamble.AtEdge(rarity, outcome);
                next = Outcome(manager, item, outcome);
            }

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
            LastPull.Add(new PulledCard(old.Pointer, next.Pointer, rarity, dud, outcome));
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

        if (Gamble.Tease(Outcomes))
        {
            // every reel before the last one won: the last keeps spinning a little longer (a near jackpot)
            var last = Reels[Reels.Count - 1];
            last.StopAt += Gamble.TeaseSeconds;
            last.Teased = true;
        }

        StopTimes.Clear();
        foreach (var r in Reels) StopTimes.Add(r.StopAt);
        for (var i = 0; i < Reels.Count; i++)
            Reels[i].Pan = Reels.Count < 2 ? 0f : -0.4f + 0.8f * i / (Reels.Count - 1);

        _spinning = true;
        _spinStart = Time.unscaledTime;
        GambleSound.Play("lever", 1f);
        GambleSound.GameReroll(); // the game's own sampled reroll under the synthesised lever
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
            HideTooltips(reel.Card);
            foreach (var hidden in reel.Hidden)
                if (hidden.Group != null && hidden.Group.alpha != 0f) hidden.Group.alpha = 0f; // the card's own animations may fade it back in
            foreach (var graphic in reel.HiddenGraphics)
                if (graphic != null && graphic.enabled) graphic.enabled = false;
            var pos = Gamble.ReelPosition(elapsed, reel.StopAt, Gamble.ReelCells);
            PlaceFaces(reel, pos);
            Tick(reel, pos, now);
            if (elapsed >= reel.StopAt)
            {
                if (!reel.Latched)
                {
                    reel.Latched = true;
                    GambleSound.Play("stop", 0.9f, 1f + 0.03f * Reels.IndexOf(reel), reel.Pan);
                    if (_lever != null) GambleFx.Shake(_lever.transform, 0.18f, 3f); // the cabinet feels the reel latch
                }

                Dip(reel, (elapsed - reel.StopAt) / LandDelay);
            }

            if (elapsed < reel.StopAt + LandDelay)
            {
                allLanded = false;
                continue;
            }

            reel.Landed = true;
            GambleCapture.Shot("landed" + Reels.IndexOf(reel));
            PlaceFaces(reel, reel.Strip.Length - 1); // exactly on the result
            var swap = panel.isOpen && !panel.HasChosenCard;
            if (swap && reel.Overlay != null)
            {
                // The new card plays the game's fly-in when it is added; the result face stays over its place (on
                // the panel, since the old card goes) until the new card has landed, so the card never blinks out.
                reel.Overlay.transform.SetParent(panel.transform, true);
                if (reel.Overlay.GetComponent<LayoutElement>() == null) reel.Overlay.AddComponent<LayoutElement>().ignoreLayout = true;
                reel.Overlay.transform.SetAsLastSibling();
                Lingering.Add((reel.Overlay, reel.Next.Pointer, now));
                reel.Overlay = null;
            }

            Landed(panel, reel); // sound, sparkles, punch: before the text, so the text draws over them
            LandingPop(panel, reel); // after the overlay moved to the panel, so the text draws over the face
            ShowCard(reel);
            if (reel.Overlay != null) Object.Destroy(reel.Overlay);
            reel.Overlay = null;
            if (swap) Swap(manager, panel, reel.Old, reel.Next);
        }

        GambleCapture.During(elapsed);
        if (!allLanded) return;
        _spinning = false;
        var summary = Gamble.Summary(Outcomes);
        var jackpotPull = summary.StartsWith("JACKPOT", StringComparison.Ordinal);
        var ups = Outcomes.FindAll(o => o.Won).Count;
        var downs = Outcomes.Count - ups;
        var good = jackpotPull || ups >= downs;
        Toast(summary, jackpotPull || ups > downs ? 1 : ups == downs ? 0 : -1);
        // one closing stinger for the whole pull (the per-reel ones are short), loudest for a jackpot
        if (jackpotPull) GambleSound.Play("jackpot", 1f);
        else if (good) GambleSound.Play("win", 0.9f);
        else GambleSound.Play("lose", 0.85f);
        if (jackpotPull)
        {
            if (Row(out var row)) GambleFx.Jackpot(panel.transform, row.MinX, row.MaxX, row.MaxY, row.MinY);
            var all = panel.activeImprovementCards;
            for (var i = 0; all != null && i < all.Count; i++)
                if (all[i] != null) GambleFx.Punch(all[i].transform, true, 0.1f); // the whole row pulses together once
            if (_toast != null) GambleFx.Punch(_toast.transform, true, 0.35f);
        }
        ModLog.Info($"GambleShop: {summary}; {Charges.Left} pull(s) left.");
        Reels.Clear();
    }

    private static float _lastTick;

    /// <summary>Time between a reel latching (stop sound) and counting as landed: it dips and settles in this time.</summary>
    private const float LandDelay = 0.15f;

    /// <summary>The latched reel overshoots a little and springs back (u 0..1 over <see cref="LandDelay"/>).</summary>
    private static void Dip(Reel reel, float u)
    {
        u = Math.Clamp(u, 0f, 1f);
        var dip = -reel.ContentHeight * 0.022f * (float)Math.Sin(u * Math.PI) * (1f - 0.5f * u);
        foreach (var pair in reel.Faces)
        {
            var face = pair.Value;
            if (face == null || !face.gameObject.activeSelf) continue;
            face.anchoredPosition = new Vector2(face.anchoredPosition.x, face.anchoredPosition.y + dip);
        }
    }

    private sealed class Drained
    {
        public List<(Graphic G, Color C)> Parts = new();
        public float Start, Amount;
    }

    private static readonly List<Drained> Drains = new();

    /// <summary>A lost card's colour drains to grey for a moment and comes back (it's still a card you can take).</summary>
    private static void Drain(Reel reel, float amount)
    {
        if (!reel.Faces.TryGetValue(ResultFace, out var face) || face == null) return;
        var d = new Drained { Start = Time.unscaledTime, Amount = amount };
        foreach (var g in face.GetComponentsInChildren<Graphic>(true))
            if (g != null) d.Parts.Add((g, g.color));
        Drains.Add(d);
    }

    private static void AnimateDrains(float now)
    {
        for (var i = Drains.Count - 1; i >= 0; i--)
        {
            var d = Drains[i];
            var t = (now - d.Start) / 0.9f;
            var k = t < 0.15f ? t / 0.15f : t < 0.55f ? 1f : 1f - (t - 0.55f) / 0.45f;
            k = Math.Clamp(k, 0f, 1f) * d.Amount;
            foreach (var (g, c) in d.Parts)
            {
                if (g == null) continue;
                var grey = (c.r * 0.3f + c.g * 0.59f + c.b * 0.11f) * 0.8f;
                g.color = new Color(c.r + (grey - c.r) * k, c.g + (grey - c.g) * k, c.b + (grey - c.b) * k, c.a);
            }

            if (t >= 1f) Drains.RemoveAt(i);
        }
    }

    /// <summary>A detent click each time a reel moves on to the next face (the clicks slow down with the reel).</summary>
    private static void Tick(Reel reel, float pos, float now)
    {
        var cell = (int)Math.Floor(pos);
        if (cell == reel.LastCell) return;
        var first = reel.LastCell < 0;
        reel.LastCell = cell;
        if (first || now - _lastTick < 0.035f) return; // several reels ticking together sound like one rattle
        _lastTick = now;
        var progress = cell / (float)Math.Max(1, Gamble.ReelCells - 1);
        // rising pitch as the reel slows ("it's about to land"), higher still on a held last reel; each tick a little
        // different (pitch +-4 %, volume +-10 %) so a run of them doesn't sound like one sample looping
        var pitch = 0.95f + 0.22f * progress + (reel.Teased ? 0.12f * progress : 0f);
        pitch *= 1f + (float)(Rng.NextDouble() * 0.08 - 0.04);
        var volume = (0.3f + 0.25f * progress) * (1f + (float)(Rng.NextDouble() * 0.2 - 0.1));
        GambleSound.Play("tick", volume, pitch, reel.Pan);
    }

    /// <summary>A reel has landed: the latch, the result stinger and the card's burst / puff and punch / wobble.</summary>
    private static void Landed(StorePanel panel, Reel reel)
    {
        try
        {
            var o = reel.Outcome;
            var jackpot = o.Won && o.ValueMultiplier > 1f;
            if (!reel.Latched) GambleSound.Play("stop", 0.9f, 1f, reel.Pan);
            // short per-reel stingers (the whole pull gets one closing stinger once every reel has landed)
            if (jackpot) GambleSound.Play("up", 1f, 1.19f, reel.Pan);
            else if (o.Won) GambleSound.Play("up", 0.9f, o.Rarity >= Gamble.Legendary ? 1.12f : o.Rarity >= 2 ? 1.06f : 1f, reel.Pan);
            else if (o.Dud) GambleSound.Play("dud", 0.9f, 1f, reel.Pan);
            else GambleSound.Play("down", 0.85f, 1f, reel.Pan);

            if (reel.Window == null) return;
            var b = RectIn(panel.transform, reel.Window);
            var centre = new Vector2(b.CentreX, b.CentreY);
            var size = new Vector2(b.Width, reel.ContentHeight > 0f ? b.Height * reel.ContentHeight / Math.Max(1f, reel.CellHeight) : b.Height);
            var colour = RarityColors[Math.Clamp(o.Rarity, 0, 3)];
            // each outcome looks different: up = the ring (and sparks for x1.5), down = the card drains of colour,
            // dud = a dust puff; every landing gets the same 1.08 -> 1 settle on the card
            if (o.Won) GambleFx.Win(panel.transform, centre, size, colour, jackpot);
            else if (o.Dud) GambleFx.Dust(panel.transform, centre, size);
            else GambleFx.Loss(panel.transform, centre, size, colour);
            GambleFx.Punch(reel.Window.transform, true, 0.08f);
            if (!o.Won) Drain(reel, o.Dud ? 0.85f : 0.6f);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-landed-fx", $"GambleShop: no landing effects ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    private static void HideTooltips(StoreCard card)
    {
        try
        {
            if (card != null && card.HasTooltips()) card.HideTooltips();
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-tooltips", $"GambleShop: can't hide a card's tooltips ({ex.Message}).");
        }
    }

    /// <summary>The card a gamble turns <paramref name="item"/> into, or null when the game has no such card.</summary>
    private static StoreItem? Outcome(StoreManager manager, ImprovementItem item, GambleOutcome outcome)
    {
        var source = Source(item);
        StoreItem? next;
        if (outcome.Dud) next = Copy(item, item.Rarity, 0f);
        else if (outcome.ValueMultiplier > 1f) next = Copy(item, item.Rarity, item.Value * outcome.ValueMultiplier);
        else return FindRarity(manager, source, (RarityType)outcome.Rarity);
        if (next != null) Sources[next.Pointer] = source;
        return next;
    }

    /// <summary>Our copies (duds, x1.5) and the game card each was made from.</summary>
    private static readonly Dictionary<IntPtr, ImprovementItem> Sources = new();

    /// <summary>
    /// The game's own card behind <paramref name="item"/>: the rarity lookup must start from it, since a copy with a 0
    /// bonus can match another card (a dud Quickstep Surge reel once showed Blazing Dash).
    /// </summary>
    private static ImprovementItem Source(ImprovementItem item) =>
        Sources.TryGetValue(item.Pointer, out var source) ? source : item;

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
    /// Each copy is a snapshot of the real card: the real card is set up with the face's item through the game's own
    /// Setup (the path the game itself uses), copied, and set back to its own item, all within this frame.
    /// </summary>
    private static void BuildReel(StoreManager manager, Reel reel, int startRarity)
    {
        ModLog.StepOnce("gamble-reel", "GambleShop: first reel");
        var cardRect = reel.Card.transform.TryCast<RectTransform>();
        var size = cardRect != null ? cardRect.rect.size : Vector2.zero;
        var pivot = cardRect != null ? cardRect.pivot : new Vector2(0.5f, 0.5f);
        // What the card shows (frame, the badge on top, ...) in its own space: a spell card's own rect can be empty, so
        // the window is the bounds of everything visible on it.
        var bounds = CardBox(reel.Card, ReferenceCardSize(manager.storePanel));
        var window = new Vector2(bounds.Width, bounds.Height);
        if (window.y < 50f) window = size.y > 50f ? size : new Vector2(300f, 440f);
        var centre = new Vector2(bounds.CentreX, bounds.CentreY);
        ModLog.InfoOnce("gamble-window-" + (reel.Card.TryCast<SpellImprovementCard>() != null ? "spell" : "other"), FormattableString.Invariant(
            $"GambleShop: reel window {window.x:0} x {window.y:0} at ({centre.x:0}, {centre.y:0}); card rect {size.x:0} x {size.y:0}."));

        var tag = reel.Card.transform.Find("ARC_DudTag");
        if (tag != null) Object.DestroyImmediate(tag.gameObject); // the reel shows the card's faces now

        var overlay = new GameObject("ARC_GambleReel");
        overlay.transform.SetParent(reel.Card.transform, false);
        var rect = overlay.AddComponent<RectTransform>();
        rect.anchorMin = pivot; // anchored at the card's pivot: anchoredPosition is then the card's own local space
        rect.anchorMax = pivot;
        rect.pivot = new Vector2(0.5f, 0.5f);
        // The soft edges sit in extra room above and below the card, so a card at rest in the window is never faded.
        var soft = Math.Max(12f, window.y * 0.08f);
        rect.sizeDelta = window + new Vector2(2f * ReelPad, 2f * soft);
        rect.anchoredPosition = centre;
        var back = overlay.AddComponent<Image>();
        back.color = new Color(0f, 0f, 0f, 0f); // invisible: only catches clicks so the spinning card can't be picked
        back.raycastTarget = true;
        var mask = overlay.AddComponent<RectMask2D>();
        try
        {
            mask.softness = new Vector2Int(0, (int)soft); // the cards fade in and out at the window's edges
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-softness", $"GambleShop: no soft reel edges ({ex.Message}).");
        }
        reel.Overlay = overlay;
        reel.CellHeight = window.y + 2f * soft;
        // A face is a copy of the card, so its own origin must sit where the card's is: the window's centre is at
        // `centre` in the card's space, so the card's origin is at -centre in the window's.
        reel.FaceHome = -centre;
        reel.ContentCentre = centre;
        reel.ContentHeight = window.y;
        reel.ContentWidth = window.x;
        reel.Window = rect;
        reel.Strip = Gamble.ReelStrip(Math.Max(0, startRarity), reel.Outcome.Rarity, Gamble.ReelCells, Rng);

        var item = reel.Old.TryCast<ImprovementItem>()!;
        try
        {
            AddFace(reel, StartFace, reel.Old, size, pivot);
            AddFace(reel, ResultFace, reel.Next, size, pivot);
            for (var r = Gamble.Common; r <= Gamble.Legendary; r++)
            {
                var atRarity = FindRarity(manager, Source(item), (RarityType)r);
                if (atRarity != null) AddFace(reel, r, atRarity, size, pivot);
            }
        }
        finally
        {
            SetUpCard(reel.Card, reel.Old); // the real card shows its own item again
        }

        HideCard(reel); // after the copies are made: the real card steps aside while they spin in its place

        PlaceFaces(reel, 0f);
    }

    private const float ReelPad = 6f;

    /// <summary>The size of a card in the shop whose own rect has one (character cards do; spell cards' are empty).</summary>
    private static Vector2 ReferenceCardSize(StorePanel? panel)
    {
        var cards = panel?.activeImprovementCards;
        for (var i = 0; cards != null && i < cards.Count; i++)
        {
            var rect = cards[i]?.transform.TryCast<RectTransform>();
            if (rect == null) continue;
            var r = rect.rect;
            if (r.height > 50f && r.width > 50f) return new Vector2(r.width, r.height);
        }

        return Vector2.zero;
    }

    /// <summary>
    /// The card as you see it, in its own space: what is drawn on it, kept within the card's frame (a card-sized box
    /// with room for the badge on top and the level dots below), so a big glow or hidden panel can't widen it.
    /// </summary>
    private static UiBox CardBox(StoreCard card, Vector2 reference)
    {
        var drawn = UiBounds.Of(card.transform, card.transform);
        var rect = card.transform.TryCast<RectTransform>();
        var own = Vector2.zero;
        var pivot = new Vector2(0.5f, 0.5f);
        if (rect != null)
        {
            var r = rect.rect;
            own = new Vector2(r.width, r.height);
            pivot = rect.pivot;
        }

        var frame = own.y > 50f ? own : reference;
        if (frame.y <= 50f) return drawn; // nothing to hold it to
        // the card's own rect centre in its space (its origin when the rect is empty)
        var cx = (0.5f - pivot.x) * own.x;
        var cy = (0.5f - pivot.y) * own.y;
        var minX = cx - frame.x * 0.56f;
        var maxX = cx + frame.x * 0.56f;
        var minY = cy - frame.y * 0.62f;
        var maxY = cy + frame.y * 0.68f;
        if (drawn.Height < 50f) return new UiBox(cx - frame.x / 2f, cy - frame.y / 2f, cx + frame.x / 2f, cy + frame.y / 2f);
        return new UiBox(Math.Max(drawn.MinX, minX), Math.Max(drawn.MinY, minY), Math.Min(drawn.MaxX, maxX), Math.Min(drawn.MaxY, maxY));
    }

    /// <summary>A RectTransform's own rect (width/height and pivot only) in another object's space.</summary>
    private static UiBox RectIn(Transform space, RectTransform rect)
    {
        var r = rect.rect;
        var p = rect.pivot;
        float x0 = -p.x * r.width, y0 = -p.y * r.height;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (var i = 0; i < 4; i++)
        {
            var q = space.InverseTransformPoint(rect.transform.TransformPoint(new Vector3(i % 2 == 0 ? x0 : x0 + r.width, i < 2 ? y0 : y0 + r.height, 0f)));
            minX = Math.Min(minX, q.x);
            minY = Math.Min(minY, q.y);
            maxX = Math.Max(maxX, q.x);
            maxY = Math.Max(maxY, q.y);
        }

        return new UiBox(minX, minY, maxX, maxY);
    }

    /// <summary><see cref="CardBox"/> moved into another object's space.</summary>
    private static UiBox CardBoxIn(Transform space, StoreCard card, Vector2 reference)
    {
        var b = CardBox(card, reference);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (var i = 0; i < 4; i++)
        {
            var p = space.InverseTransformPoint(card.transform.TransformPoint(new Vector3(i % 2 == 0 ? b.MinX : b.MaxX, i < 2 ? b.MinY : b.MaxY, 0f)));
            minX = Math.Min(minX, p.x);
            minY = Math.Min(minY, p.y);
            maxX = Math.Max(maxX, p.x);
            maxY = Math.Max(maxY, p.y);
        }

        return new UiBox(minX, minY, maxX, maxY);
    }

    /// <summary>Makes the real card invisible (each of its own children faded out), keeping the reel on it visible.</summary>
    private static void HideCard(Reel reel)
    {
        try
        {
            var t = reel.Card.transform;
            for (var i = 0; i < t.childCount; i++)
            {
                var child = t.GetChild(i);
                if (child.name.StartsWith("ARC_", StringComparison.Ordinal)) continue;
                var group = child.GetComponent<CanvasGroup>();
                var added = group == null;
                if (added) group = child.gameObject.AddComponent<CanvasGroup>();
                reel.Hidden.Add((group!, group!.alpha, added));
                group.alpha = 0f;
            }

            // Every image and text of the real card is switched off too: a CanvasGroup fade alone let card texts show
            // through the reel (texts the game re-fades, or under groups that ignore their parents).
            foreach (var graphic in reel.Card.GetComponentsInChildren<Graphic>(true))
            {
                if (graphic == null || !graphic.enabled || UnderReel(graphic.transform, t)) continue;
                graphic.enabled = false;
                reel.HiddenGraphics.Add(graphic);
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-hide", $"GambleShop: can't hide the card under its reel ({ex.Message}).");
        }
    }

    /// <summary>
    /// Run after the game's Update (the cards' own code switches some parts back on each frame): every part of a card
    /// under a spinning reel goes off again before the frame is drawn, including parts the card turned on since.
    /// </summary>
    internal static void KeepCardsHidden()
    {
        try
        {
            HideFlyingIn();
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-flying-in", $"GambleShop: can't hide a new card under its result face ({ex.Message}).");
        }

        if (!_spinning) return;
        try
        {
            HideAgain();
        }
        finally
        {
            if (KitSelfTest.Active) RecordAudit();
        }
    }

    /// <summary>The self-test's view of every spinning frame, taken after <see cref="KeepCardsHidden"/> (what is drawn).</summary>
    internal sealed class AuditStats
    {
        public int Frames, BadFrames, MaxShowing, MaxOutside, MaxCanvases;
        public string Example = "";
    }

    internal static AuditStats Audit = new();

    private static void RecordAudit()
    {
        var a = SpinAudit();
        Audit.Frames++;
        if (a.CardShowing > 0 || a.Unclipped > 0 || a.Canvases > 0)
        {
            Audit.BadFrames++;
            if (Audit.Example.Length == 0) Audit.Example = a.Example;
        }

        Audit.MaxShowing = Math.Max(Audit.MaxShowing, a.CardShowing);
        Audit.MaxOutside = Math.Max(Audit.MaxOutside, a.Unclipped);
        Audit.MaxCanvases = Math.Max(Audit.MaxCanvases, a.Canvases);
    }

    private static void HideAgain()
    {
        foreach (var reel in Reels)
        {
            if (reel.Landed || reel.Card == null) continue;
            var t = reel.Card.transform;
            foreach (var graphic in reel.Card.GetComponentsInChildren<Graphic>(false))
            {
                if (graphic == null || !graphic.enabled || UnderReel(graphic.transform, t)) continue;
                graphic.enabled = false;
                if (!reel.HiddenGraphics.Contains(graphic)) reel.HiddenGraphics.Add(graphic);
            }
        }
    }

    /// <summary>True when <paramref name="t"/> is one of our ARC_ objects (or under one) below <paramref name="card"/>.</summary>
    private static bool UnderReel(Transform t, Transform card)
    {
        for (var p = t; p != null && p != card; p = p.parent)
            if (p.name.StartsWith("ARC_", StringComparison.Ordinal)) return true;
        return false;
    }

    private static void ShowCard(Reel reel)
    {
        foreach (var (group, alpha, added) in reel.Hidden)
        {
            if (group == null) continue;
            if (added) Object.Destroy(group);
            else group.alpha = alpha;
        }

        reel.Hidden.Clear();
        foreach (var graphic in reel.HiddenGraphics)
            if (graphic != null) graphic.enabled = true;
        reel.HiddenGraphics.Clear();
        if (reel.Card != null && reel.Card.button != null) reel.Card.button.interactable = true;
    }

    /// <summary>The game's own Setup on a card in the shop; false (logged once) when it throws.</summary>
    private static bool SetUpCard(StoreCard card, StoreItem item)
    {
        try
        {
            card.Setup(item, card.orderIndex, card.SpellInformationProvider);
            return true;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-card-setup", $"GambleShop: the card's Setup failed ({ex.GetType().Name}: {ex.Message}); a reel may show the old card.");
            return false;
        }
    }

    /// <summary>A still copy of the card showing <paramref name="item"/> (see <see cref="BuildReel"/>).</summary>
    private static void AddFace(Reel reel, int key, StoreItem item, Vector2 size, Vector2 pivot)
    {
        SetUpCard(reel.Card, item);
        var holder = new GameObject("ARC_FaceHolder");
        holder.SetActive(false); // the copy is made inactive, so none of its game code wakes up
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

        StripToVisuals(copy);
        if (key != StartFace) FixValue(copy, reel.Old, item);
        if (key == StartFace && ModConfig.GambleCaptures.Value && _dumps < 3)
        {
            _dumps++; // [Debug] GambleCaptures: what a reel copy is made of (found the highlight layer behind the flat colour)
            DumpGraphics(copy, $"face copy of {reel.Card.name}");
        }
        var rect = copy.transform.TryCast<RectTransform>()!;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = pivot;
        rect.sizeDelta = size;
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        copy.transform.SetParent(reel.Overlay!.transform, false);
        rect.anchoredPosition = reel.FaceHome;
        Object.Destroy(holder);
        copy.SetActive(false);
        reel.Faces[key] = rect;
    }

    private static int _dumps;

    /// <summary>
    /// The card's value text updates a frame after its Setup, so a face copied in the same frame still shows the old
    /// card's number (the result face said "0%" until the real card landed): put the face's own number in.
    /// </summary>
    private static void FixValue(GameObject face, StoreItem oldItem, StoreItem faceItem)
    {
        try
        {
            var o = oldItem.TryCast<ImprovementItem>();
            var f = faceItem.TryCast<ImprovementItem>();
            if (o == null || f == null || Math.Abs(o.Value - f.Value) < 1e-6f) return;
            foreach (var text in face.GetComponentsInChildren<TMP_Text>(true))
            {
                if (text == null || string.IsNullOrEmpty(text.text)) continue;
                foreach (var scale in new[] { 1f, 100f })
                {
                    var from = Number(o.Value * scale);
                    var pattern = "(?<![\\d.,])" + System.Text.RegularExpressions.Regex.Escape(from) + "(?![\\d])";
                    if (!System.Text.RegularExpressions.Regex.IsMatch(text.text, pattern)) continue;
                    text.text = System.Text.RegularExpressions.Regex.Replace(text.text, pattern, Number(f.Value * scale));
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-face-value", $"GambleShop: can't put the right number on a reel face ({ex.Message}).");
        }
    }

    private static string Number(float v) => Math.Round(v, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>[diagnostic] Every drawn part of a card: why do some reel copies show a flat rarity colour?</summary>
    private static void DumpGraphics(GameObject root, string what)
    {
        try
        {
            var selected = UnityEngine.EventSystems.EventSystem.current?.currentSelectedGameObject;
            var lines = new List<string> { $"GambleShop dump: {what} (selected: {(selected != null ? selected.name : "none")}, scale {root.transform.localScale.x:0.00})" };
            foreach (var g in root.GetComponentsInChildren<Graphic>(true))
            {
                if (g == null) continue;
                var path = g.name;
                for (var p = g.transform.parent; p != null && p != root.transform; p = p.parent) path = p.name + "/" + path;
                var r = g.rectTransform.rect;
                var mat = g.material;
                lines.Add(FormattableString.Invariant(
                    $"  {path} [{g.GetIl2CppType().Name}] on={g.enabled}/{g.gameObject.activeInHierarchy} col=({g.color.r:0.00},{g.color.g:0.00},{g.color.b:0.00},{g.color.a:0.00}) grp={EffectiveAlpha(g.transform):0.00} size={r.width:0}x{r.height:0} mat={(mat != null ? mat.name : "-")} shader={(mat != null && mat.shader != null ? mat.shader.name : "-")}"));
            }

            ModLog.Info(string.Join("\n", lines));
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-dump", $"GambleShop: dump failed ({ex.Message}).");
        }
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
            Object.DestroyImmediate(behaviour); // incl. the localisation events: the copy keeps the texts it was made with
        }

        // The card's tooltips (stat explanations next to it) stay off on the copies.
        foreach (var tips in copy.GetComponentsInChildren<StoreCardTooltipsPanel>(true))
            if (tips != null) tips.gameObject.SetActive(false);
        foreach (var t in copy.GetComponentsInChildren<Transform>(true))
            if (t != null && t != copy.transform && t.name.IndexOf("tooltip", StringComparison.OrdinalIgnoreCase) >= 0) t.gameObject.SetActive(false);

        foreach (var animator in copy.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(animator);
        // A nested Canvas (the shop cards carry one for their hover sorting) is not clipped by the reel's RectMask2D:
        // the faces would show outside the window. Without it they draw in the shop's canvas and are clipped.
        var canvases = copy.GetComponentsInChildren<Canvas>(true);
        ModLog.InfoOnce("gamble-face-canvas", $"GambleShop: reel face copies had {canvases.Length} nested Canvas(es); removed.");
        foreach (var canvas in canvases) Object.DestroyImmediate(canvas);
        foreach (var group in copy.GetComponentsInChildren<CanvasGroup>(true))
        {
            // alpha stays as the real card had it: the cards keep hover/highlight layers faded out with groups, and
            // forcing them to 1 painted the copies in a flat rarity colour
            group.interactable = false;
            group.blocksRaycasts = false;
        }

        foreach (var graphic in copy.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
    }

    /// <summary>
    /// Shows the reel at position <paramref name="pos"/> (in cells) like a drum turning toward the player: the face
    /// leaving rolls down and flattens against the window's bottom edge while the next one unrolls from the top edge.
    /// Both always stay inside the card's own area, so nothing depends on clipping (the cards' art shaders ignore the
    /// UI clip rect, which let scrolled copies show above and below the card).
    /// </summary>
    private static void PlaceFaces(Reel reel, float pos)
    {
        var top = (int)Math.Floor(pos);
        var f = pos - top; // 0 = cell `top` fills the window, 1 = cell `top + 1` does
        var shown = new HashSet<int>();
        for (var cell = top; cell <= top + 1 && cell < reel.Strip.Length; cell++)
        {
            var key = cell == 0 ? StartFace : cell == reel.Strip.Length - 1 ? ResultFace : reel.Strip[cell];
            if (!reel.Faces.TryGetValue(key, out var face) || face == null || shown.Contains(key)) continue;
            var leaving = cell == top;
            var height = leaving ? 1f - f : f; // share of the window this face takes
            if (height < 0.08f) continue; // a nearly flat face only reads as a dark line under the card
            shown.Add(key);
            var h = reel.ContentHeight;
            // where the face's drawn centre goes: the leaving one sits on the bottom edge, the coming one on the top
            var target = leaving ? -h / 2f + height * h / 2f : h / 2f - height * h / 2f;
            face.localScale = new Vector3(1f, height, 1f);
            face.anchoredPosition = new Vector2(reel.FaceHome.x, target - height * reel.ContentCentre.y);
            // The flattened face is turned away, so it darkens: a black veil over it, not transparency (a see-through
            // face shows the selected card's full-size highlight layer under its panel as a flat colour slab).
            Tint(reel, face, 1f - 0.75f * (1f - height));
            if (!face.gameObject.activeSelf) face.gameObject.SetActive(true);
        }

        foreach (var pair in reel.Faces)
            if (!shown.Contains(pair.Key) && pair.Value != null && pair.Value.gameObject.activeSelf) pair.Value.gameObject.SetActive(false);
    }

    /// <summary>
    /// Darkens a face by its own parts' colours (alpha untouched): a veil image darkened the face's whole box, so a
    /// rectangle showed around the card, and transparency shows the highlight layer under the panel.
    /// </summary>
    private static void Tint(Reel reel, RectTransform face, float light)
    {
        if (!reel.FaceColours.TryGetValue(face, out var parts))
        {
            parts = new List<(Graphic, Color)>();
            foreach (var g in face.GetComponentsInChildren<Graphic>(true))
                if (g != null) parts.Add((g, g.color));
            reel.FaceColours[face] = parts;
        }

        foreach (var (g, c) in parts)
            if (g != null) g.color = new Color(c.r * light, c.g * light, c.b * light, c.a);
    }

    /// <summary>Where to take the font from: a card's (its title font), else the panel's.</summary>
    private static Component FontSource(StorePanel panel)
    {
        var cards = panel.activeImprovementCards;
        for (var i = 0; cards != null && i < cards.Count; i++)
            if (cards[i] != null && cards[i].GetComponentInChildren<TMP_Text>(true) != null) return cards[i];
        return panel;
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
    /// The lever, right of the cards: a painted cabinet (gold frame, wine panel, a slot for the arm) with a steel arm and
    /// a red ball that is pulled toward the player and down on a pull, and PULL / pulls left / key on its plaque. The
    /// whole cabinet is the button. Art: art/lever (built into the mod); plain boxes if it can't be loaded.
    /// </summary>
    private static void BuildLever(StorePanel panel)
    {
        ModLog.StepOnce("gamble-lever", "GambleShop: first lever");
        var root = new GameObject("ARC_GambleLever");
        root.transform.SetParent(panel.transform, false);
        var rect = root.AddComponent<RectTransform>();
        var panelRect = panel.transform.TryCast<RectTransform>();
        var origin = panelRect != null ? panelRect.pivot : new Vector2(0.5f, 0.5f);
        rect.anchorMin = origin; // anchored at the panel's pivot: anchoredPosition is the panel's own local space
        rect.anchorMax = origin;
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = new Vector2(600f, 0f); // until PlaceLever finds the cards
        rect.sizeDelta = new Vector2(LeverWidth, LeverHeight);

        LoadFrames();
        var baseArt = Frames.Count > 0 ? Frames[0] : IconSprites.Named("lever_base.png");
        var cabinet = root.AddComponent<Image>();
        _leverImage = cabinet;
        if (baseArt != null)
        {
            cabinet.sprite = baseArt;
            cabinet.preserveAspect = true;
        }
        else
        {
            cabinet.color = new Color(0.44f, 0.19f, 0.31f, 1f);
            root.AddComponent<Outline>().effectColor = new Color(0.94f, 0.82f, 0.31f);
        }

        var button = root.AddComponent<Button>();
        button.targetGraphic = cabinet;
        var colors = button.colors;
        colors.highlightedColor = new Color(1f, 0.95f, 0.85f, 1f);
        colors.disabledColor = new Color(0.55f, 0.5f, 0.55f, 1f);
        button.colors = colors;
        var handler = DelegateSupport.ConvertDelegate<UnityAction>(new Action(Pull))!;
        Handlers.Add(handler);
        button.onClick.AddListener(handler);

        // Nothing is written on the lever itself (Stefan, 30 Nov): pulls left and the key go in a caption under it.
        var label = Text(FontSource(panel), root.transform, "", 24f, new Color(0.95f, 0.95f, 0.97f));
        label.name = "ARC_LeverCaption";
        label.rectTransform.anchorMin = new Vector2(0.5f, 0f);
        label.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        label.rectTransform.pivot = new Vector2(0.5f, 1f);
        label.rectTransform.sizeDelta = new Vector2(420f, 44f);
        label.rectTransform.anchoredPosition = new Vector2(0f, -10f);
        label.enableWordWrapping = false;
        label.outlineWidth = 0.2f;
        label.outlineColor = new Color32(10, 10, 14, 255);
        _lever = root;
        _leverButton = button;
        _leverLabel = label;
        _leverPlaced = false;
        _row = null;
        _leverShownAt = 0f;
        root.SetActive(false); // until PlaceLever has put it beside the cards
        if (Frames.Count > 0)
        {
            // The 3D lever (Stefan's Meshy model, rendered as frames of the pull): the whole lever is the cabinet image.
            label.transform.SetAsLastSibling();
            AnimateLever(99f);
            return;
        }

        // Positions below are in the art's pixels (200 x 470, origin top left), turned into the cabinet's local space.
        var rod = ArtImage(root.transform, "ARC_LeverRod", IconSprites.Named("lever_rod.png"), new Vector2(40f, LeverRod),
            new Color(0.75f, 0.77f, 0.82f), new Vector2(0.5f, 0f));
        rod.anchoredPosition = Art(HubX, HubY);
        var hub = ArtImage(root.transform, "ARC_LeverHub", IconSprites.Named("lever_hub.png"), new Vector2(80f, 80f),
            new Color(0.94f, 0.82f, 0.31f), new Vector2(0.5f, 0.5f));
        hub.anchoredPosition = Art(HubX, HubY);
        var ball = ArtImage(root.transform, "ARC_LeverBall", IconSprites.Named("lever_ball.png") ?? Circle(), new Vector2(96f, 96f),
            new Color(0.8f, 0.15f, 0.15f), new Vector2(0.5f, 0.5f));

        label.transform.SetAsLastSibling();
        _leverArm = rod;
        _leverBall = ball;
        AnimateLever(99f);
    }

    private const float LeverWidth = 200f;
    private const float LeverHeight = 470f;
    private const float HubX = 98f;
    private const float HubY = 262f;
    private const float LeverRod = 220f;
    private const float LeverReach = 210f; // hub to ball centre with the arm up
    private const float LeverDown = -0.12f; // the arm's height when pulled all the way (below the hub)

    private static RectTransform? _leverArm;
    private static Image? _leverImage;
    private static readonly List<Sprite> Frames = new();
    private const int FrameCount = 9;

    /// <summary>The 3D lever's pull frames (art/lever3d), all or none.</summary>
    private static void LoadFrames()
    {
        if (Frames.Count > 0) return;
        var list = new List<Sprite>();
        for (var i = 0; i < FrameCount; i++)
        {
            var sprite = IconSprites.Named($"lever3d_{i:00}.png");
            if (sprite == null) return;
            list.Add(sprite);
        }

        Frames.AddRange(list);
    }
    private static RectTransform? _leverBall;

    /// <summary>A point of the 200 x 470 art in the cabinet's local space (centre pivot).</summary>
    private static Vector2 Art(float x, float y) => new(x - LeverWidth / 2f, LeverHeight / 2f - y);

    /// <summary>
    /// The arm tips toward the player and down in 0.25 s on a pull and springs back over the next 0.5 s: seen from the
    /// front the rod shortens past the hub to just below it, and the ball grows a little as it comes closest.
    /// </summary>
    private static void AnimateLever(float sincePull)
    {
        if (Frames.Count > 0 && _leverImage != null)
        {
            var k = LeverTravel(sincePull);
            var frame = Frames[Math.Clamp((int)Math.Round(Math.Clamp(k, 0f, 1f) * (Frames.Count - 1)), 0, Frames.Count - 1)];
            if (_leverImage.sprite != frame) _leverImage.sprite = frame;
            return;
        }

        if (_leverBall == null || _leverArm == null) return;
        var t = sincePull < 0.25f ? sincePull / 0.25f : sincePull < 0.75f ? 1f - (sincePull - 0.25f) / 0.5f : 0f;
        t = Math.Clamp(t, 0f, 1f);
        var eased = t * t * (3f - 2f * t);
        var height = 1f + (LeverDown - 1f) * eased; // 1 = up, LeverDown = pulled
        _leverArm.localScale = new Vector3(1f, Math.Abs(height) < 0.02f ? 0.02f : height, 1f);
        var hub = Art(HubX, HubY);
        _leverBall.anchoredPosition = hub + new Vector2(0f, height * LeverReach);
        var near = 1f + 0.22f * (1f - Math.Min(1f, Math.Abs(height)));
        _leverBall.localScale = new Vector3(near, near, 1f);
    }

    /// <summary>
    /// The handle's travel (0 up, 1 pulled) <paramref name="t"/> s after a pull, with follow-through: it slams down
    /// (ease-in, 0.2 s), bounces off the end stop, springs back up and overshoots a little past the top before it settles.
    /// </summary>
    private static float LeverTravel(float t)
    {
        if (t < 0f) return 0f;
        if (t < 0.2f) { var u = t / 0.2f; return u * u; }
        if (t < 0.32f) return 1f - 0.12f * (float)Math.Sin((t - 0.2f) / 0.12f * Math.PI); // bounce off the stop
        if (t < 0.7f) { var u = (t - 0.32f) / 0.38f; return 1f - (1f - (1f - u) * (1f - u)); } // spring back up
        if (t < 0.9f) return 0.07f * (float)Math.Sin((t - 0.7f) / 0.2f * Math.PI); // settles at the top
        return 0f;
    }

    private static float _nextGlint;

    /// <summary>While pulls are left and nothing spins, a glint runs over the lever ball every few seconds.</summary>
    private static void AnimateLeverGlint(float now)
    {
        // no pulls left: the cabinet dims; the last pull glints warmer and more often
        if (_leverImage != null)
        {
            var dim = Charges.Left <= 0 && !_spinning;
            var want = dim ? new Color(0.5f, 0.5f, 0.52f, 1f) : Color.white;
            if (_leverImage.color != want) _leverImage.color = want;
        }

        if (_spinning || !_leverPlaced || Charges.Left <= 0 || now < _nextGlint) return;
        var last = Charges.Left == 1;
        _nextGlint = now + (last ? 1.4f : 2.6f);
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        if (panel == null || !LeverAndCards(out _, out var lever) || lever.Height < 10f) return;
        var ball = new Vector2(lever.CentreX - lever.Width * 0.06f, lever.MaxY - lever.Height * 0.19f);
        GambleFx.Glint(panel.transform, ball, lever.Width * (last ? 0.42f : 0.32f), last ? new Color(1f, 0.62f, 0.25f, 0.95f) : new Color(1f, 0.96f, 0.8f, 0.95f));
    }

    private static RectTransform ArtImage(Transform parent, string name, Sprite? sprite, Vector2 size, Color fallback, Vector2 pivot)
    {
        var rect = Box(parent, name, sprite != null ? Color.white : fallback, size);
        rect.pivot = pivot;
        if (sprite != null) rect.GetComponent<Image>().sprite = sprite;
        return rect;
    }

    private sealed class Pop
    {
        public GameObject? Root;
        public RectTransform? Rect;
        public TMP_Text? Label;
        public TMP_Text? Glow;
        public float Start;
        public int Kind; // 0 up, 1 jackpot, 2 down, 3 dud
        public Color Colour;
        public Vector2 Home;
    }

    private static readonly List<Pop> Pops = new();
    private const float PopSeconds = 1.05f;

    /// <summary>
    /// The result word over a landed card ("UP", "x1.5", "DOWN", "DUD"): it slams in with an overshoot, a soft glow in
    /// the new rarity's colour behind it, then floats up (wins) or sinks and tilts (losses) as it fades. It lives on the
    /// panel, since the card itself is replaced right after.
    /// </summary>
    private static void LandingPop(StorePanel panel, Reel reel)
    {
        try
        {
            if (reel.Window == null) return;
            var panelRect = panel.transform.TryCast<RectTransform>();
            if (panelRect == null) return;
            var b = RectIn(panel.transform, reel.Window);
            var o = reel.Outcome;
            var kind = o.Won ? (o.ValueMultiplier > 1f ? 1 : 0) : o.Dud ? 3 : 2;
            var colour = kind == 1 ? new Color(1f, 0.82f, 0.3f) : RarityColors[Math.Clamp(o.Rarity, 0, 3)];
            var root = new GameObject("ARC_GamblePop");
            root.transform.SetParent(panel.transform, false);
            var rect = root.AddComponent<RectTransform>(); // before the LayoutElement, which would add one itself
            root.AddComponent<LayoutElement>().ignoreLayout = true;
            rect.anchorMin = panelRect.pivot;
            rect.anchorMax = panelRect.pivot;
            rect.sizeDelta = new Vector2(b.Width, b.Height);
            rect.anchoredPosition = new Vector2(b.CentreX, b.CentreY - b.Height * 0.15f); // the card's empty lower third, under the value line and above the rarity
            var text = Gamble.LandingText(o);
            var size = Math.Max(80f, b.Height * (kind == 1 ? 0.155f : 0.13f)); // fits the gap between description and rarity
            var font = FontSource(panel);

            // the glow: the same word, thick soft outline in the rarity colour, behind the main word
            var glow = Text(font, root.transform, text, size, new Color(colour.r, colour.g, colour.b, 0.5f));
            Place(glow.rectTransform, b);
            glow.outlineWidth = 0.45f;
            glow.outlineColor = new Color32((byte)(colour.r * 255), (byte)(colour.g * 255), (byte)(colour.b * 255), 110);
            glow.rectTransform.localScale = new Vector3(1.08f, 1.08f, 1f);

            var label = Text(font, root.transform, text, size, Color.white);
            Place(label.rectTransform, b);
            label.enableVertexGradient = true; // white at the top into the rarity colour: reads as lit, not flat
            var light = Color.Lerp(colour, Color.white, kind >= 2 ? 0.35f : 0.7f);
            label.colorGradient = new VertexGradient(light, light, colour, colour);
            label.outlineWidth = 0.22f;
            label.outlineColor = new Color32(18, 8, 24, 255);
            Pops.Add(new Pop { Root = root, Rect = rect, Label = label, Glow = glow, Start = Time.unscaledTime, Kind = kind, Colour = colour, Home = rect.anchoredPosition });
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-pop", $"GambleShop: no landing text ({ex.Message}).");
        }
    }

    private static void Place(RectTransform rect, UiBox window)
    {
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(window.Width * 1.5f, window.Height * 0.3f);
        rect.anchoredPosition = Vector2.zero;
    }

    private static void AnimatePops(float now)
    {
        for (var i = Pops.Count - 1; i >= 0; i--)
        {
            var pop = Pops[i];
            var t = (now - pop.Start) / PopSeconds;
            if (t >= 1f || pop.Root == null || pop.Rect == null)
            {
                if (pop.Root != null) Object.Destroy(pop.Root);
                Pops.RemoveAt(i);
                continue;
            }

            // a stamp: 1.6 -> 0.94 in 0.15 s, settles to 1 by 0.22 s, holds, and is gone by ~1 s so the card is
            // clean when the player reads it
            var sec = t * PopSeconds;
            var scale = sec < 0.15f ? 1.6f - 0.66f * EaseOutCubic(sec / 0.15f) : sec < 0.22f ? 0.94f + 0.06f * EaseOutCubic((sec - 0.15f) / 0.07f) : 1f;
            var win = pop.Kind <= 1;
            var drift = sec < 0.7f ? 0f : EaseInCubic((sec - 0.7f) / 0.35f);
            var y = win ? 30f * drift : -15f * drift;
            var x = pop.Kind == 3 ? 16f * (float)Math.Sin(t * 60f) * Math.Max(0f, 1f - t * 3f) : 0f; // a dud rattles
            var tilt = win ? 0f : -6f * EaseOutCubic(Math.Min(1f, sec / 0.2f)); // a loss lands askew
            if (pop.Kind == 1) scale *= 1f + 0.06f * (float)Math.Sin(t * 28f) * Math.Max(0f, 1f - t); // the jackpot throbs
            pop.Rect.localScale = new Vector3(scale, scale, 1f);
            pop.Rect.localRotation = Quaternion.Euler(0f, 0f, tilt);
            pop.Rect.anchoredPosition = pop.Home + new Vector2(x, y);
            var alpha = sec < 0.04f ? sec / 0.04f : sec < 0.75f ? 1f : Math.Max(0f, 1f - (sec - 0.75f) / 0.3f);
            if (pop.Label != null) pop.Label.alpha = alpha;
            if (pop.Glow != null)
            {
                var flare = t < 0.12f ? 1f : 0.55f + 0.15f * (float)Math.Sin(t * 18f);
                pop.Glow.alpha = alpha * flare;
            }
        }
    }

    private static float EaseOutCubic(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        var u = 1f - t;
        return 1f - u * u * u;
    }

    private static float EaseInCubic(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return t * t * t;
    }

    /// <summary>
    /// Puts the lever right next to the rightmost card, as tall as the cards, once per shop: after the cards' spawn
    /// animation (or 3 s), so it neither jumps nor grows when a card is hovered. Hidden until then.
    /// </summary>
    private static void PlaceLever(StorePanel panel)
    {
        try
        {
            PlaceLeverNow(panel);
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-lever-place", $"GambleShop: can't place the lever by the cards ({ex.GetType().Name}: {ex.Message}); it stays where it is.");
        }
    }

    private static bool _leverPlaced;
    private static float _leverShownAt;

    private static void PlaceLeverNow(StorePanel panel)
    {
        if (_lever == null || _leverPlaced) return;
        var cards = panel.activeImprovementCards;
        var now = Time.unscaledTime;
        if (_leverShownAt <= 0f) _leverShownAt = now + 3f; // placed by the cards as they are after 3 s if they never settle
        if (cards == null || cards.Count == 0) return;
        var settled = true;
        for (var i = 0; settled && i < cards.Count; i++)
            if (cards[i] == null || !cards[i].HasSpawnAnimationFinished) settled = false;
        if (!settled && now < _leverShownAt) return;
        var reference = ReferenceCardSize(panel);
        var found = false;
        var right = float.MinValue;
        var top = float.MinValue;
        var bottom = float.MaxValue;
        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            if (card == null || !card.gameObject.activeInHierarchy) continue;
            var b = CardBoxIn(panel.transform, card, reference);
            if (b.Height < 50f) continue;
            found = true;
            right = Math.Max(right, b.MaxX);
            top = Math.Max(top, b.MaxY);
            bottom = Math.Min(bottom, b.MinY);
        }

        if (!found) return; // stays hidden rather than sitting over the cards; G still pulls

        var rect = _lever.transform.TryCast<RectTransform>();
        if (rect == null) return;
        var scale = Math.Clamp((top - bottom) * 0.8f / LeverHeight, 0.3f, 3f);
        rect.localScale = new Vector3(scale, scale, 1f);
        rect.anchoredPosition = new Vector2(right + LeverGap, (top + bottom) / 2f);
        _leverPlaced = true; // once per shop: the cards grow when hovered, the lever shouldn't follow
        var left = float.MaxValue;
        for (var i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            if (card == null || !card.gameObject.activeInHierarchy) continue;
            var b = CardBoxIn(panel.transform, card, reference);
            if (b.Height >= 50f) left = Math.Min(left, b.MinX);
        }

        // the bottom of a card at rest: the hovered/selected card grows ~33 lower, and which one that is varies
        _row = new UiBox(left, SettledBottom() ?? bottom, right, top);
        if (!_lever.activeSelf) _lever.SetActive(true);
        ModLog.InfoOnce("gamble-lever-placed", FormattableString.Invariant(
            $"GambleShop: lever placed at x {right + LeverGap:0}, y {(top + bottom) / 2f:0} (cards' right edge {right:0}, height {top - bottom:0}), scale {scale:0.00}."));
    }

    private const float LeverGap = 36f;

    /// <summary>
    /// The card row as it stood when the lever was placed (the cards had settled). Used for the summary line and the
    /// coins: measured at the end of a spin the row includes new cards still flying in from the lower left, which put
    /// the summary ~560 left and ~400 down, under the HUD.
    /// </summary>
    private static UiBox? _row;

    private static bool Row(out UiBox row)
    {
        if (_row != null && _row.Value.MaxX > _row.Value.MinX) { row = _row.Value; return true; }
        return LeverAndCards(out row, out _);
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
    private static void Toast(string message, bool good) => Toast(message, good ? 1 : -1);

    /// <summary>
    /// The pull's payoff line, centred under the cards in the cards' title font, about the size of a card name:
    /// gold for a net win (<paramref name="tone"/> 1), grey for even (0), red for a net loss (-1); pops in with a punch.
    /// </summary>
    private static void Toast(string message, int tone)
    {
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        if (panel == null) return;
        var panelRect = panel.transform.TryCast<RectTransform>();
        if (_toast == null)
        {
            // On the lever (our own object, placed reliably), not the shop panel: something in the panel moved the
            // line ~560 left and ~400 down every frame, even with ignoreLayout. It is put in place by world position.
            var text = Text(FontSource(panel), _lever != null ? _lever.transform : panel.transform, "", 78f, Color.white);
            text.gameObject.name = "ARC_GambleToast";
            text.alignment = TextAlignmentOptions.Top; // hug the top of the box: the HUD's spell icons are just below
            // the shop panel lays out its children when cards change: without this the line was pushed under the HUD
            text.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            text.enableWordWrapping = false;
            text.fontStyle = FontStyles.Bold;
            text.characterSpacing = 4f;
            text.outlineWidth = 0.24f;
            text.outlineColor = new Color32(16, 8, 24, 255);
            _toast = text;
        }

        var rect = _toast.rectTransform;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(1600f, 96f);
        _toastHome = Row(out var cards) ? new Vector2(cards.CentreX, cards.MinY) : new Vector2(0f, -300f); // under the level dots
        PlaceToast(1f);

        _toast.color = tone > 0 ? new Color(1f, 0.82f, 0.3f) : tone == 0 ? new Color(0.78f, 0.78f, 0.8f) : new Color(0.93f, 0.4f, 0.36f);
        _toast.text = message.ToUpperInvariant().Replace("X1.5", "x1.5");
        _toast.gameObject.SetActive(true);
        _toastCards = null;
        _toast.transform.SetAsLastSibling();
        _toastUntil = Time.unscaledTime + ToastSeconds;
        _toastShownAt = Time.unscaledTime;
        var top = Color.Lerp(_toast.color, Color.white, 0.55f);
        _toast.enableVertexGradient = true;
        _toast.colorGradient = new VertexGradient(top, top, _toast.color, _toast.color);
        AnimateToast(_toastShownAt);
    }

    private static float _toastShownAt;
    private static Vector2 _toastHome; // in the shop panel's space

    /// <summary>Puts the summary at <see cref="_toastHome"/> (panel space) at <paramref name="scale"/>, whatever its parent's scale.</summary>
    private static void PlaceToast(float scale)
    {
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        if (_toast == null || panel == null) return;
        var t = _toast.rectTransform;
        t.position = panel.transform.TransformPoint(new Vector3(_toastHome.x, _toastHome.y, 0f));
        var parentScale = t.parent != null ? t.parent.lossyScale.x : 1f;
        var panelScale = panel.transform.lossyScale.x;
        var k = parentScale > 1e-5f ? scale * panelScale / parentScale : scale; // sized as if it sat on the panel
        t.localScale = new Vector3(k, k, 1f);
    }

    /// <summary>The summary line's box in the panel's space (null when it isn't up); the self-test checks it.</summary>
    internal static UiBox? ToastBox()
    {
        var panel = NetworkSingleton<StoreManager>.Instance?.storePanel;
        if (_toast == null || panel == null || !_toast.gameObject.activeInHierarchy) return null;
        return RectIn(panel.transform, _toast.rectTransform);
    }
    private static HashSet<IntPtr>? _toastCards;

    private static void HideToast()
    {
        if (_toast != null) _toast.gameObject.SetActive(false);
        _toastCards = null;
    }

    /// <summary>The summary belongs to these cards: once the spin's own swaps are done, other cards (a new shop, a reroll) take it away.</summary>
    private static void WatchToastCards(StorePanel panel)
    {
        if (_toast == null || !_toast.gameObject.activeSelf || _spinning || Lingering.Count > 0) return;
        var now = new HashSet<IntPtr>();
        var cards = panel.activeImprovementCards;
        for (var i = 0; cards != null && i < cards.Count; i++)
            if (cards[i] != null && cards[i].storeItem != null) now.Add(cards[i].storeItem.Pointer);
        if (_toastCards == null) _toastCards = now;
        else if (!_toastCards.SetEquals(now)) HideToast();
    }

    /// <summary>The summary pops in with an overshoot and fades out at the end.</summary>
    private static void AnimateToast(float now)
    {
        if (_toast == null || !_toast.gameObject.activeSelf) return;
        var t = now - _toastShownAt;
        var scale = t < 0.1f ? 0.4f + 0.8f * EaseOutCubic(t / 0.1f) : t < 0.28f ? 1.2f - 0.2f * EaseOutCubic((t - 0.1f) / 0.18f) : 1f;
        PlaceToast(scale);
        var left = _toastUntil - now;
        _toast.alpha = left > 0.4f ? 1f : Math.Max(0f, left / 0.4f);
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
        {
            ShowCard(reel);
            if (reel.Overlay != null) Object.Destroy(reel.Overlay);
        }

        Reels.Clear();
        ClearLingering();
        _leverPlaced = false;
        _row = null;
        _leverShownAt = 0f;
        foreach (var pop in Pops)
            if (pop.Root != null) Object.Destroy(pop.Root);
        Pops.Clear();
        Drains.Clear();
        GambleFx.Clear();
        GambleSound.Reset();
        HideToast();
        if (_lever != null) Object.Destroy(_lever);
        _lever = null;
        _leverButton = null;
        _leverLabel = null;
        _leverArm = null;
        _leverBall = null;
        _leverImage = null;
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
