namespace SpellBrigadeArcane.Game;

using System.Text;
using UnityEngine;
using UnityEngine.Profiling;

/// <summary>
/// Optional: how much of the game's own (il2cpp) heap each part of the frame update fills, logged every 30 s.
/// On with Debug.HeapTrace, or while test levels are forced (the test profile). A collection in between makes a
/// negative step, which is skipped, so the numbers are a floor.
/// </summary>
internal static class HeapTrace
{
    private static readonly string[] Names = { "shop","bonuses","coop","belt","longshot","collector","gamble","taskmaster","tier7","belthud","hotkeys", "(in taskmaster) taskfx", "(in taskmaster) frenzy", "(in taskmaster) objective", "(in collector) birdmark", "(in collector) orbs" };
    private static readonly long[] Bytes = new long[Names.Length];
    private static readonly int[] Slow = new int[Names.Length];
    private static readonly double[] Worst = new double[Names.Length];
    private static long _tick;
    private static float _since = -1f;
    private static bool _on, _checked, _broken;

    /// <summary>The heap now when tracing (else 0); reports and resets every 30 s.</summary>
    public static long Begin(float now)
    {
        if (!_checked)
        {
            _checked = true;
            _on = ModConfig.HeapTrace.Value || !string.IsNullOrWhiteSpace(ModConfig.TestLevelOverride.Value);
            if (_on) ModLog.Info("HeapTrace: on (game heap filled per part of the update, every 30 s).");
        }

        if (!_on || _broken) return 0;
        if (_since < 0f) _since = now;
        else if (now - _since >= 30f) Report(now);
        _tick = System.Diagnostics.Stopwatch.GetTimestamp();
        return Heap();
    }

    /// <summary>Adds what part <paramref name="part"/> filled since <paramref name="before"/>; returns the heap now.</summary>
    public static long Mark(int part, long before)
    {
        if (!_on || _broken) return 0;
        var now = Heap();
        if (now > before) Bytes[part] += now - before;
        if (part < 11) // the top-level parts are timed back to back; over 2 ms counts as slow
        {
            var tick = System.Diagnostics.Stopwatch.GetTimestamp();
            var ms = (tick - _tick) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            _tick = tick;
            if (ms > 2.0) Slow[part]++;
            if (ms > Worst[part]) Worst[part] = ms;
        }

        return Heap();
    }

    /// <summary>The heap now when tracing, else 0 (for a part inside another part).</summary>
    public static long Now() => _on && !_broken ? Heap() : 0;

    /// <summary>Adds a part inside another part (also counted in the outer part).</summary>
    public static void Add(int part, long before) => Mark(part, before);

    private static long Heap()
    {
        try
        {
            return Profiler.GetMonoUsedSizeLong();
        }
        catch
        {
            _broken = true;
            return 0;
        }
    }

    private static void Report(float now)
    {
        var seconds = now - _since;
        _since = now;
        var sb = new StringBuilder("HeapTrace (KB/s):");
        long total = 0;
        for (var i = 0; i < Names.Length; i++)
        {
            total += Bytes[i];
            sb.Append(' ').Append(Names[i]).Append('=').Append((Bytes[i] / 1024.0 / seconds).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            if (Slow[i] > 0) sb.Append(" (slow ").Append(Slow[i]).Append("x, worst ").Append(Worst[i].ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(" ms)");
            Bytes[i] = 0;
            Slow[i] = 0;
            Worst[i] = 0;
        }

        sb.Append(" | total ").Append((total / 1048576.0 / seconds).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).Append(" MB/s");
        ModLog.Info(sb.ToString());
    }
}
