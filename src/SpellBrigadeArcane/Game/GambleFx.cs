namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// The slot machine's juice, all in the shop's UI:
/// - sparkle bursts and an expanding ring in the rarity colour when a reel lands up
/// - a grey puff when it lands down
/// - a coin shower and a short panel shake for a jackpot
/// - the landed card's punch (up) or wobble (down)
/// Particles are plain UI images on the panel, moved here each frame (unscaled time: the shop pauses the game).
/// </summary>
internal static class GambleFx
{
    private sealed class Particle
    {
        public RectTransform Rect = null!;
        public Image Image = null!;
        public Vector2 Pos, Vel;
        public float Gravity, Drag, Born, Life, Spin, Size0, Size1, Alpha0, Flip, FrameRate, FramePhase;
        public Sprite[]? Frames; // a pre-rendered spin (the Meshy coin), played instead of squashing the sprite
        public Color Color;
    }

    private sealed class Wobble
    {
        public Transform Target = null!;
        public Vector3 BaseScale, BasePos;
        public float Start, Length, Amount;
        public bool Punch; // true: scale punch, false: sideways shake
    }

    private static readonly List<Particle> Particles = new();
    private static readonly List<Wobble> Wobbles = new();
    private static Sprite? _star, _ring, _disc;
    private const int MaxParticles = 220;

    public static int Spawned { get; private set; }

    /// <summary>A reel landed one rarity up (or the Legendary ×1.5 win): ring + sparkles from the card's centre.</summary>
    public static void Win(Transform panel, Vector2 centre, Vector2 cardSize, Color colour, bool big)
    {
        Ring(panel, centre, cardSize.x * 0.5f, cardSize.x * (big ? 1.3f : 1.1f), colour, big ? 0.6f : 0.45f); // kept to about the card, not over its neighbours
        var n = big ? 56 : 12; // a plain step up is mostly the ring; the x1.5 gets the full burst
        for (var i = 0; i < n; i++)
        {
            var a = (float)(Rng.NextDouble() * Math.PI * 2);
            var speed = Lerp(380f, big ? 1250f : 900f, (float)Rng.NextDouble());
            var c = Color.Lerp(colour, Color.white, (float)Rng.NextDouble() * 0.45f);
            Spawn(panel, Star(), centre + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * cardSize.x * 0.12f,
                new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * speed, 900f, 2.2f, Lerp(0.6f, 1.1f, (float)Rng.NextDouble()),
                Lerp(60f, 120f, (float)Rng.NextDouble()), 10f, c, Lerp(-360f, 360f, (float)Rng.NextDouble()));
        }
    }

    /// <summary>A reel landed one rarity down (or a dud): a heavy grey puff sinking from the card's bottom half.</summary>
    public static void Loss(Transform panel, Vector2 centre, Vector2 cardSize, Color colour)
    {
        // the opposite of a win: a dull ring closing in on the card and a few cold embers dropping off its bottom edge
        // no ring: a halo reads as a win whatever its colour; a loss is the card draining to grey plus a few embers
        var dull = Color.Lerp(colour, new Color(0.35f, 0.38f, 0.48f), 0.55f);
        for (var i = 0; i < 8; i++)
        {
            var x = Lerp(-0.42f, 0.42f, (float)Rng.NextDouble()) * cardSize.x;
            Spawn(panel, Star(), centre + new Vector2(x, -cardSize.y * 0.42f), new Vector2(x * 0.15f, Lerp(-80f, 40f, (float)Rng.NextDouble())),
                700f, 0.6f, Lerp(0.6f, 1.0f, (float)Rng.NextDouble()), Lerp(26f, 44f, (float)Rng.NextDouble()), 10f,
                new Color(dull.r, dull.g, dull.b, 0.85f), 0f);
        }
    }

    /// <summary>A dud: a small grey dust puff that drifts up off the card and thins out (no ring, no colour).</summary>
    public static void Dust(Transform panel, Vector2 centre, Vector2 cardSize)
    {
        var dust = new Color(0.62f, 0.6f, 0.58f, 0.55f);
        for (var i = 0; i < 16; i++)
        {
            var x = Lerp(-0.32f, 0.32f, (float)Rng.NextDouble()) * cardSize.x;
            var y = Lerp(-0.25f, 0.05f, (float)Rng.NextDouble()) * cardSize.y;
            Spawn(panel, Puff(), centre + new Vector2(x, y), new Vector2(x * 0.35f, Lerp(30f, 110f, (float)Rng.NextDouble())),
                -40f, 2.2f, Lerp(0.7f, 1.1f, (float)Rng.NextDouble()), Lerp(40f, 70f, (float)Rng.NextDouble()),
                Lerp(110f, 170f, (float)Rng.NextDouble()), dust, 0f);
        }
    }

    /// <summary>A short sparkle on the lever ball when pulls are left, so the eye finds it.</summary>
    public static void Glint(Transform panel, Vector2 at, float size, Color colour)
    {
        Spawn(panel, Star(), at, Vector2.zero, 0f, 0f, 0.45f, size * 0.2f, size, colour, 160f);
    }

    /// <summary>Jackpot: gold coins rain over the cards and the shop gives a short shake.</summary>
    public static void Jackpot(Transform panel, float left, float right, float top, float bottom)
    {
        // shaded gold coins (rim, inner ring, lit face) in three sizes, bursting up over the whole row and gone within ~1.2 s;
        // most of them fly at the sides so the card text in the middle stays readable
        var height = Math.Max(200f, top - bottom);
        var width = Math.Max(200f, right - left);
        float[] sizes = { 42f, 58f, 80f };
        var spin = CoinSpin(); // Stefan's Meshy coin; the drawn coin if it's missing
        for (var i = 0; i < 64; i++)
        {
            var side = Rng.NextDouble() < 0.75;
            var u = side
                ? (Rng.NextDouble() < 0.5 ? Lerp(-0.05f, 0.22f, (float)Rng.NextDouble()) : Lerp(0.78f, 1.05f, (float)Rng.NextDouble()))
                : (float)Rng.NextDouble();
            var x = left + width * u;
            var y = Lerp(top - height * 0.2f, top + height * 0.05f, (float)Rng.NextDouble());
            var size = sizes[Rng.Next(sizes.Length)] * Lerp(0.9f, 1.1f, (float)Rng.NextDouble());
            if (spin != null) size *= 1.1f; // the rendered frames have a little margin
            var p = Spawn(panel, spin != null ? spin[0] : Coin(), new Vector2(x, y),
                new Vector2(Lerp(-220f, 220f, (float)Rng.NextDouble()), Lerp(300f, 1100f, (float)Rng.NextDouble())), 2800f, 0.2f,
                Lerp(0.75f, 1.0f, (float)Rng.NextDouble()), size, size, Color.white, Lerp(-90f, 90f, (float)Rng.NextDouble()));
            if (p == null) continue;
            if (spin != null)
            {
                p.Frames = spin;
                p.FrameRate = Lerp(20f, 36f, (float)Rng.NextDouble()); // 1.2 to 2.2 half turns a second
                p.FramePhase = Rng.Next(CoinFrames);
                p.Spin *= 0.4f; // the turn is in the frames; only a slight roll in the plane
            }
            else p.Flip = Lerp(7f, 14f, (float)Rng.NextDouble()); // coins turning over as they fly
        }

        Shake(panel, 0.4f, 10f);
    }

    /// <summary>
    /// A scale punch: the target starts <paramref name="amount"/> bigger and settles to its size with a small
    /// overshoot (up), or wobbles sideways by <paramref name="amount"/> px (not up).
    /// </summary>
    public static void Punch(Transform target, bool up, float amount = 0.08f)
    {
        if (target == null) return;
        var old = Wobbles.Find(w => w.Target == target);
        Wobbles.RemoveAll(w => w.Target == target);
        Wobbles.Add(new Wobble
        {
            Target = target, BaseScale = old?.BaseScale ?? target.localScale, BasePos = old?.BasePos ?? target.localPosition,
            Start = Time.unscaledTime, Length = up ? 0.3f : 0.4f, Amount = amount, Punch = up,
        });
    }

    public static void Shake(Transform target, float length, float amount)
    {
        if (target == null) return;
        var old = Wobbles.Find(w => w.Target == target);
        Wobbles.RemoveAll(w => w.Target == target);
        Wobbles.Add(new Wobble
        {
            Target = target, BaseScale = old?.BaseScale ?? target.localScale, BasePos = old?.BasePos ?? target.localPosition,
            Start = Time.unscaledTime, Length = length, Amount = amount, Punch = false,
        });
    }

    private static void Ring(Transform panel, Vector2 centre, float from, float to, Color colour, float life)
    {
        var p = Spawn(panel, RingSprite(), centre, Vector2.zero, 0f, 0f, life, from, to, new Color(colour.r, colour.g, colour.b, 0.9f), 0f);
    }

    public static void Update()
    {
        var now = Time.unscaledTime;
        var dt = Math.Min(Time.unscaledDeltaTime, 0.05f);
        for (var i = Particles.Count - 1; i >= 0; i--)
        {
            var p = Particles[i];
            var t = (now - p.Born) / p.Life;
            if (p.Rect == null || t >= 1f)
            {
                if (p.Rect != null) Object.Destroy(p.Rect.gameObject);
                Particles.RemoveAt(i);
                continue;
            }

            p.Vel *= (float)Math.Exp(-p.Drag * dt);
            p.Vel.y -= p.Gravity * dt;
            p.Pos += p.Vel * dt;
            p.Rect.anchoredPosition = p.Pos;
            var size = Lerp(p.Size0, p.Size1, EaseOut(t));
            if (p.Frames != null && p.Frames.Length > 0)
            {
                var frame = (int)((now - p.Born) * p.FrameRate + p.FramePhase) % p.Frames.Length;
                if (frame < 0) frame += p.Frames.Length;
                p.Image.sprite = p.Frames[frame];
            }

            var flip = p.Flip > 0f ? Math.Abs((float)Math.Cos((now - p.Born) * p.Flip)) * 0.85f + 0.15f : 1f;
            p.Rect.sizeDelta = new Vector2(size * flip, size);
            p.Rect.localRotation = Quaternion.Euler(0f, 0f, p.Spin * (now - p.Born));
            var fade = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
            p.Image.color = new Color(p.Color.r, p.Color.g, p.Color.b, p.Color.a * fade);
        }

        for (var i = Wobbles.Count - 1; i >= 0; i--)
        {
            var w = Wobbles[i];
            if (w.Target == null)
            {
                Wobbles.RemoveAt(i);
                continue;
            }

            var t = (now - w.Start) / w.Length;
            if (t >= 1f)
            {
                w.Target.localScale = w.BaseScale;
                w.Target.localPosition = w.BasePos;
                Wobbles.RemoveAt(i);
                continue;
            }

            var damp = (1f - t) * (1f - t);
            if (w.Punch)
            {
                // starts big and settles: 1 + a at t 0, a small dip below 1 around t 0.45, then rest
                var k = 1f + w.Amount * (float)Math.Cos(t * Math.PI * 1.6) * damp;
                w.Target.localScale = w.BaseScale * k;
            }
            else
            {
                var dx = w.Amount * (float)Math.Sin(t * Math.PI * 9) * damp;
                var dy = w.Amount * 0.35f * (float)Math.Sin(t * Math.PI * 7 + 1.3) * damp;
                w.Target.localPosition = w.BasePos + new Vector3(dx, dy, 0f);
            }
        }
    }

    public static void Clear()
    {
        foreach (var p in Particles)
            if (p.Rect != null) Object.Destroy(p.Rect.gameObject);
        Particles.Clear();
        foreach (var w in Wobbles)
        {
            if (w.Target == null) continue;
            w.Target.localScale = w.BaseScale;
            w.Target.localPosition = w.BasePos;
        }

        Wobbles.Clear();
    }

    private static Particle? Spawn(Transform panel, Sprite? sprite, Vector2 pos, Vector2 vel, float gravity, float drag, float life,
        float size0, float size1, Color color, float spin)
    {
        if (Particles.Count >= MaxParticles || sprite == null) return null; // no square blobs if a sprite failed
        var go = new GameObject("ARC_GambleFx");
        go.transform.SetParent(panel, false);
        var rect = go.AddComponent<RectTransform>(); // before the LayoutElement, which would add one itself
        go.AddComponent<LayoutElement>().ignoreLayout = true;
        var panelRect = panel.TryCast<RectTransform>();
        var anchor = panelRect != null ? panelRect.pivot : new Vector2(0.5f, 0.5f);
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.sizeDelta = new Vector2(size0, size0);
        rect.anchoredPosition = pos;
        var image = go.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        var p = new Particle
        {
            Rect = rect, Image = image, Pos = pos, Vel = vel, Gravity = gravity, Drag = drag, Born = Time.unscaledTime, Life = life,
            Size0 = size0, Size1 = size1, Color = color, Spin = spin,
        };
        Particles.Add(p);
        Spawned++;
        return p;
    }

    private static readonly System.Random Rng = new();

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float EaseOut(float t) => 1f - (1f - t) * (1f - t);

    // ---- sprites made once at runtime ----

    private static Sprite? Star() => _star ??= Make("ARC_Star", 64, (x, y) =>
    {
        // a four-point sparkle: two thin crossed glows and a soft core
        var ax = Math.Abs(x);
        var ay = Math.Abs(y);
        var cross = Math.Max(Math.Exp(-ax * 16) * Math.Exp(-ay * 2.6), Math.Exp(-ay * 16) * Math.Exp(-ax * 2.6));
        var core = Math.Exp(-(x * x + y * y) * 18);
        return (float)Math.Min(1.0, cross + core);
    });

    private static Sprite? RingSprite() => _ring ??= Make("ARC_Ring", 128, (x, y) =>
    {
        var d = Math.Sqrt(x * x + y * y);
        return (float)Math.Exp(-Math.Pow((d - 0.86) / 0.07, 2));
    });

    private static Sprite? _puff;

    /// <summary>A soft round cloud (alpha falls off smoothly to the edge) for dust.</summary>
    private static Sprite? Puff() => _puff ??= Make("ARC_Puff", 64, (x, y) =>
    {
        var d = Math.Sqrt(x * x + y * y);
        var k = Math.Clamp(1.0 - d, 0.0, 1.0);
        return (float)(k * k * (3 - 2 * k)) * 0.8f;
    });

    private static Sprite? Disc() => _disc ??= Make("ARC_Disc", 64, (x, y) =>
    {
        var d = Math.Sqrt(x * x + y * y);
        return (float)Math.Clamp((1.0 - d) * 6.0, 0.0, 1.0) * (float)(0.75 + 0.25 * Math.Clamp(1.0 - d, 0, 1));
    });

    private const int CoinFrames = 16;

    /// <summary>Self-test: how many coin spin frames were cut (16 when the Meshy coin is in use).</summary>
    public static int CoinSpinFrames => CoinSpin()?.Length ?? 0;
    private static Sprite[]? _coinSpin;
    private static bool _coinSpinTried;

    /// <summary>
    /// The jackpot coin's spin: 16 square frames in one strip (art/coin/coin_spin.png, rendered from Stefan's Meshy
    /// model by art/coin/render_coin.py). Null if it is missing or can't be decoded; the drawn coin is used then.
    /// </summary>
    private static Sprite[]? CoinSpin()
    {
        if (_coinSpinTried) return _coinSpin;
        _coinSpinTried = true;
        try
        {
            var tex = IconSprites.Named("coin_spin.png")?.texture;
            if (tex == null || tex.width < CoinFrames) return null;
            var w = tex.width / CoinFrames;
            var frames = new Sprite[CoinFrames];
            for (var i = 0; i < CoinFrames; i++)
            {
                var s = Sprite.Create(tex, new Rect(i * w, 0, w, tex.height), new Vector2(0.5f, 0.5f), 100f);
                s.name = "ARC_CoinSpin_" + i;
                s.hideFlags = HideFlags.HideAndDontSave;
                frames[i] = s;
            }

            _coinSpin = frames;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-coin-spin", $"GambleFx: can't cut the coin spin ({ex.Message}), using the drawn coin.");
        }

        return _coinSpin;
    }

    private static Sprite? _coin;

    /// <summary>A gold coin: darker rim, an inner ring, a face lit from the upper left and a small highlight.</summary>
    private static Sprite? Coin() => _coin ??= MakeShaded("ARC_Coin", 64, (x, y) =>
    {
        var d = Math.Sqrt(x * x + y * y);
        if (d > 1.0) return (0f, 0f);
        var edge = (float)Math.Clamp((1.0 - d) * 20.0, 0.0, 1.0);
        var light = (float)Math.Clamp(0.5 - 0.5 * (x - y) * 0.7, 0.0, 1.0); // upper left is brighter
        float v;
        if (d > 0.86) v = 0.55f + 0.2f * light;                     // rim
        else if (d > 0.7 && d < 0.76) v = 0.6f + 0.15f * light;     // inner ring
        else v = 0.78f + 0.22f * light;                              // face
        var spot = (float)Math.Exp(-(Math.Pow(x + 0.35, 2) + Math.Pow(y - 0.4, 2)) * 18);
        return (Math.Min(1.2f, v + spot * 0.5f), edge);
    }, new Color(1f, 0.78f, 0.22f));

    /// <summary>A coloured sprite: f(x, y) gives (brightness, alpha); brightness above 1 blends toward white.</summary>
    private static Sprite? MakeShaded(string name, int n, Func<double, double, (float V, float A)> f, Color colour)
    {
        try
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = name };
            for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var (v, a) = f((x + 0.5) / n * 2 - 1, (y + 0.5) / n * 2 - 1);
                var c = colour * Math.Min(v, 1f);
                if (v > 1f) c = Color.Lerp(c, Color.white, (v - 1f) / 0.2f * 0.7f);
                tex.SetPixel(x, y, new Color(c.r, c.g, c.b, Math.Clamp(a, 0f, 1f)));
            }

            tex.Apply();
            Object.DontDestroyOnLoad(tex);
            var sprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
            sprite.name = name;
            Object.DontDestroyOnLoad(sprite);
            return sprite;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-fx-sprite", $"GambleFx: can't make the {name} sprite ({ex.Message}).");
            return null;
        }
    }

    /// <summary>A white sprite whose alpha is <paramref name="alpha"/>(x, y) with x, y in -1..1.</summary>
    private static Sprite? Make(string name, int n, Func<double, double, float> alpha)
    {
        try
        {
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = name };
            for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var u = (x + 0.5) / n * 2 - 1;
                var v = (y + 0.5) / n * 2 - 1;
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, Math.Clamp(alpha(u, v), 0f, 1f)));
            }

            tex.Apply();
            Object.DontDestroyOnLoad(tex);
            var sprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
            sprite.name = name;
            Object.DontDestroyOnLoad(sprite);
            return sprite;
        }
        catch (Exception ex)
        {
            ModLog.WarnOnce("gamble-fx-sprite", $"GambleFx: can't make the {name} sprite ({ex.Message}).");
            return null;
        }
    }
}
