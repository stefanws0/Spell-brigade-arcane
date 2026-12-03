namespace SpellBrigadeArcane;

using System;
using SpellBrigadeArcane.Game;
using UnityEngine;

/// <summary>
/// The only MonoBehaviour this mod injects. It forwards Unity's frame callback to plain C# code.
/// IL2CPP needs the (IntPtr) constructor: Unity creates the native object and the interop layer wraps it.
/// </summary>
public class ArcaneRunner : MonoBehaviour
{
    public ArcaneRunner(IntPtr ptr) : base(ptr)
    {
    }

    /// <summary>The injected runner (for coroutines).</summary>
    internal static ArcaneRunner? Instance { get; set; }

    /// <summary>After the game's own Update code: keeps the cards under spinning reels switched off.</summary>
    public void LateUpdate()
    {
        try
        {
            GambleShop.KeepCardsHidden();
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("gamble-late", ex, Time.unscaledTime);
        }
    }

    public void Update()
    {
        var now = Time.unscaledTime;
        var heap = HeapTrace.Begin(now);
        try
        {
            ArcaneShop.Tick(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("arcane-shop", ex, now);
        }
        heap = HeapTrace.Mark(0, heap);

        try
        {
            MissionBonuses.Tick(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("mission-bonuses", ex, now);
        }
        heap = HeapTrace.Mark(1, heap);

        try
        {
            CoopSync.Tick(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("coop-sync", ex, now);
        }
        heap = HeapTrace.Mark(2, heap);

        try
        {
            PotionBeltRunner.Tick(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("potion-belt", ex, now);
        }
        heap = HeapTrace.Mark(3, heap);

        try
        {
            LongShotHook.Update();
        }
        catch (Exception ex)
        {
            LongShotHook.Pause(); // never scale with a stale wizard position
            ModLog.ErrorThrottled("long-shot-update", ex, now);
        }
        heap = HeapTrace.Mark(4, heap);

        try
        {
            CollectorBird.Update(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("collector-bird", ex, now);
        }
        heap = HeapTrace.Mark(5, heap);

        try
        {
            GambleShop.Update(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("gamble-shop", ex, now);
        }
        heap = HeapTrace.Mark(6, heap);

        try
        {
            Taskmaster.Update(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("taskmaster-update", ex, now);
        }
        heap = HeapTrace.Mark(7, heap);

        try
        {
            TierSevenHook.Update(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("tier-seven-update", ex, now);
        }
        heap = HeapTrace.Mark(8, heap);

        try
        {
            BeltHud.Update(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("belt-hud", ex, now);
        }
        heap = HeapTrace.Mark(9, heap);

        try
        {
            TestHotkeys.Update();
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("test-hotkeys", ex, now);
        }
        heap = HeapTrace.Mark(10, heap);

        if (ModConfig.DumpArt.Value)
        {
            try
            {
                ArtDump.Tick(now);
            }
            catch (Exception ex)
            {
                ModLog.ErrorThrottled("art-dump", ex, now);
            }
        }

        if (!ModConfig.Scan.Value) return;
        try
        {
            EnchantmentScan.Tick(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("enchantment-scan", ex, now);
        }

        try
        {
            StatScan.Tick(now);
        }
        catch (Exception ex)
        {
            ModLog.ErrorThrottled("stat-scan", ex, now);
        }
    }

    /// <summary>Marks a normal quit in the log, so the next start can tell a crash from a clean exit.</summary>
    public void OnApplicationQuit() => ModLog.Step(ModLog.CleanExit);
}
