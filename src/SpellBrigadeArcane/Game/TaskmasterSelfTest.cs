namespace SpellBrigadeArcane.Game;

using System;
using System.Collections;
using System.Collections.Generic;
using SpellBrigadeArcane.Core;
using UnityEngine;

/// <summary>
/// Taskmaster's steps for the Test Kit's hands-free self-test (orders 900-985, solo host): starts each side objective
/// with its test switch on and the level bonus at +25%, sets up a small scene (a few enemies, a close-up camera) and checks
/// what the upgrade did, with captures. Found by reflection like <see cref="KitSelfTest"/>; without the kit nothing runs.
/// </summary>
internal static class TaskmasterSelfTest
{
    private const string Mod = "Taskmaster";
    private static Type? _api;

    public static void Register()
    {
        try
        {
            _api = Type.GetType("SpellBrigadeTestKit.SelfTestApi, SpellBrigadeTestKit");
            var add = _api?.GetMethod("AddStep");
            if (add == null) return;
            void Step(string name, int order, Func<IEnumerator> body) => add.Invoke(null, new object[] { Mod, name, order, body });
            Step("setup", 900, Setup);
            Step("Capture: circle pulse", 905, () => Run(TaskUpgrade.Capture, CaptureBody));
            Step("Sacrifice: altar lure", 915, () => Run(TaskUpgrade.Sacrifice, SacrificeBody));
            Step("Herding: pen and faster llamas", 925, () => Run(TaskUpgrade.Herding, HerdingBody));
            Step("Push: crab kickers", 935, () => Run(TaskUpgrade.Push, PushBody));
            Step("Push without Taskmaster (error check)", 940, PlainPush);
            Step("Collect: treasure sniffer", 945, () => Run(TaskUpgrade.Collect, CollectBody));
            Step("Hunt: golden frenzy", 955, () => Run(TaskUpgrade.Hunt, HuntBody));
            Step("Petrified: stone wave", 965, () => Run(TaskUpgrade.Petrified, PetrifiedBody));
            Step("Clean: spell splashes", 970, () => Run(TaskUpgrade.Clean, CleanBody));
            Step("Order: lightning fence", 975, () => Run(TaskUpgrade.Order, OrderBody));
            Step("Collector Mastery: magpie and dive", 980, CollectorMastery);
            Step("game effects in use", 984, Survey);
            Step("cleanup", 985, Cleanup);
            // Test Kit 0.3.26+: on the main menu, before the run (older kits don't have it)
            var lobby = _api!.GetMethod("AddLobbyStep");
            if (lobby != null) lobby.Invoke(null, new object[] { Mod, "Enchantments grid fits at several resolutions", 100, (Func<IEnumerator>)GridFit });
            else ModLog.Info("TaskmasterSelfTest: this Test Kit has no lobby steps; the grid-fit check is skipped.");
            ModLog.Info("TaskmasterSelfTest: steps registered with the Test Kit.");
        }
        catch (Exception ex)
        {
            ModLog.Warn($"TaskmasterSelfTest: can't register with the Test Kit ({ex.GetType().Name}: {ex.Message}).");
        }
    }

    // ---------------------------------------------------------------------------------------------------- kit calls

    private static object? Call(string method, params object[] args)
    {
        try
        {
            return _api?.GetMethod(method)?.Invoke(null, args);
        }
        catch (Exception ex)
        {
            Mark($"{method} failed: {ex.InnerException?.Message ?? ex.Message}");
            return null;
        }
    }

    private static void Capture(string label) => Call("Capture", Mod, label);
    private static bool Check(bool ok, string what) => Call("Check", Mod, ok, what) is true;
    private static void Mark(string text) => Call("Mark", Mod, text);
    private static void CloseUp(Vector3 at, float distance) => Call("CloseUp", at, distance);
    private static void CloseUpFollow(Transform target, float distance) => Call("CloseUpFollow", target, distance);
    private static void CloseUpOff() => Call("CloseUpOff");
    private static void ClearEnemies() => Call("ClearEnemies");
    private static void Quiet(bool on) => Call("Quiet", on);

    private static string F(FormattableString s) => FormattableString.Invariant(s);

    // ---------------------------------------------------------------------------------------------------- frame

    private static IEnumerator Survey()
    {
        yield return null;
        foreach (var path in new[] { GameVfx.Shockwave, GameVfx.Burst, GameVfx.WindUp, GameVfx.MagicCircle, GameVfx.Lightning, GameVfx.LightningHit, GameVfx.StoneDust })
            Mark($"game effect {path}: {(GameVfx.Find(path) != null ? "found" : "NOT LOADED")}");
        Check(GameVfx.Spawned > 0, $"Taskmaster used the game's own effects ({GameVfx.Spawned} copies this round)");
        var cues = new[] { CueSound.Frenzy, CueSound.BirdDive, CueSound.BirdMark, CueSound.CrabKick, CueSound.CirclePulse, CueSound.AltarLure, CueSound.MushroomCharm };
        var heard = 0;
        foreach (var cue in cues)
        {
            Mark($"sound cue {cue}: played {CueSound.Played(cue)}x");
            if (CueSound.Played(cue) > 0) heard++;
        }
        Check(heard >= 4, $"the tier 7 sound cues played ({heard} of {cues.Length} kinds this round)");
    }

    private static IEnumerator Setup()
    {
        Call("HoldBoss", true);
        Call("HoldElites", true);
        var def = ArcaneState.Def(ArcaneId.Taskmaster);
        Check(!def.ComingSoon, "Taskmaster is for sale in the 7th row");
        Mark($"Llama Pen installed: {Taskmaster.LlamaPenInstalled}; objective configs: {ObjectiveList()}");
        Check(Taskmaster.ToggleAndStart(TaskUpgrade.Nest).Contains("no Nest objective"), "Alt+6 (Nest) says the game has no Nest objective");
        Taskmaster.Switches.Force(TaskUpgrade.Nest, false);
        Taskmaster.ProgressOverride = 25f;
        Check(Math.Abs(Taskmaster.Factor - 1.25f) < 0.001f, "level bonus +25% gives factor 1.25");
        yield return 0.5f;
    }

    private static string ObjectiveList()
    {
        var parts = new List<string>();
        foreach (Objective o in Enum.GetValues(typeof(Objective)))
        {
            ObjectiveConfiguration? config = null;
            try
            {
                config = ObjectiveConfigurationRepository.GetObjectiveConfiguration(o);
            }
            catch
            {
                // not every enum value has a configuration
            }

            parts.Add(config == null ? $"{o}=none" : $"{o}{(config.IsComingSoon ? "(soon)" : "")}");
        }

        return string.Join(", ", parts);
    }

    private static IEnumerator Cleanup()
    {
        EndObjective();
        Taskmaster.Switches.Clear();
        Taskmaster.ProgressOverride = null;
        Taskmaster.OwnerEverywhere = false;
        Taskmaster.AllOff = false;
        CloseUpOff();
        Quiet(false);
        Call("HoldBoss", false);
        Call("HoldElites", false);
        yield return 0.5f;
    }

    /// <summary>Ends whatever objective runs, switches this upgrade on, starts its objective, runs the body, cleans up.</summary>
    private static IEnumerator Run(TaskUpgrade upgrade, Func<IEnumerator> body)
    {
        if (EndObjective()) yield return 5f;
        Quiet(true);
        ClearEnemies();
        Taskmaster.Switches.Clear();
        var text = Taskmaster.ToggleAndStart(upgrade, true);
        var until = Time.realtimeSinceStartup + 25f;
        while (Taskmaster.Kind != upgrade && Time.realtimeSinceStartup < until)
        {
            if (text.Contains("clearing away") || text.Contains("already running"))
            {
                if (text.Contains("already running")) EndObjective();
                yield return 1f;
                text = Taskmaster.ToggleAndStart(upgrade, true);
                continue;
            }

            yield return null;
        }

        Mark(text);
        if (!Check(Taskmaster.Kind == upgrade, $"{upgrade} objective is running with its upgrade ({text})")) yield break;
        yield return 1.5f; // let it spawn its pieces
        var inner = body();
        while (true)
        {
            object? current;
            try
            {
                if (!inner.MoveNext()) break;
                current = inner.Current;
            }
            catch (Exception ex)
            {
                Check(false, $"{upgrade} step threw {ex.GetType().Name}: {ex.Message}");
                break;
            }

            yield return current;
        }

        Mark($"{upgrade}: {TaskUpgrades.Summary()}");
        CloseUpOff();
        Taskmaster.OwnerEverywhere = false;
        Taskmaster.Switches.Force(upgrade, false);
        EndObjective();
        yield return 3.5f; // let the game's end sequence finish (Push hides its cores) before clearing spawns
        ClearEnemies();
        yield return 1.5f;
    }

    private static bool EndObjective()
    {
        var director = ObjectiveDirector.Instance;
        var active = director == null ? null : director.ActiveObjective;
        if (active == null) return false;
        try
        {
            active.EndObjective(true);
        }
        catch (Exception ex)
        {
            Mark($"ending the objective threw {ex.GetType().Name}: {ex.Message}");
        }

        return true;
    }

    /// <summary>A wait the kit understands (it doesn't step nested iterators): true once done or after the real seconds.</summary>
    private static Func<bool> WaitFor(Func<bool> done, float seconds)
    {
        var until = Time.realtimeSinceStartup + seconds;
        return () => done() || Time.realtimeSinceStartup >= until;
    }

    private static T? Manager<T>() where T : Il2CppSystem.Object
    {
        var active = Taskmaster.Objective;
        return active == null ? null : active.TryCast<T>();
    }

    /// <summary>Spawns enemies of one type on a ring around a point (host), returns them.</summary>
    private static List<Enemy> Spawn(EnemyType type, Vector3 center, float radius, int count)
    {
        var made = new List<Enemy>();
        var spawner = EnemySpawner.Instance;
        var prefab = spawner == null || spawner.enemyPrefabRegistry == null ? null : spawner.enemyPrefabRegistry.GetPrefab(type);
        if (prefab == null)
        {
            Mark($"no {type} prefab to spawn");
            return made;
        }

        for (var i = 0; i < count; i++)
        {
            var a = i * Mathf.PI * 2f / count;
            var at = center + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius);
            var spawned = spawner!.SpawnEnemy(prefab, at, EnemySpawnRotation.Random);
            var enemy = spawned == null ? null : spawned.GetComponent<Enemy>();
            if (enemy != null) made.Add(enemy);
        }

        Mark($"spawned {made.Count} {type}");
        return made;
    }

    /// <summary>Collector Mastery (Magpie): the bird fetches a far potion, dives onto an elite and marks it; hits on it crit.</summary>
    private static IEnumerator CollectorMastery()
    {
        if (EndObjective()) yield return 5f;
        Quiet(true);
        ClearEnemies();
        if (!Check(MissionBonuses.CollectorActive, "the Collector bird is out (Collector level owned or forced)")) yield break;
        MissionBonuses.ForceCollectorMastery = true;
        try
        {
            var player = Taskmaster.PlayerPosition();
            var body = Taskmaster.Identity == null ? null : Taskmaster.Identity.currentGameplayPlayer;
            if (!Check(player != null && body != null, "wizard found")) yield break;

            // magpie: a potion 12 m away is brought to the wizard
            var spawner = PickupSpawner.Instance;
            var prefab = spawner == null ? null : spawner.HealthPickupPrefab;
            if (Check(prefab != null, "health potion prefab found"))
            {
                // r25: the bird was still busy with earlier pickups and never went for the test potion; start clean
                yield return WaitFor(() => CollectorBird.State == BirdState.Idle && CollectorBird.CarriedCount == 0, 10f);
                var fetched = CollectorBird.PotionsFetched;
                var delivered = CollectorBird.PotionsDelivered;
                // r22: OpenGround's spot gave no potion at all; back to r21's spot (which worked), counted for the log
                var potionAt = player!.Value + new Vector3(12f, 0f, 0f);
                var before = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<HealthPickup>()).Length;
                spawner!.SpawnPickup(potionAt, Quaternion.identity, prefab!);
                yield return 0.3f;
                var after = UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<HealthPickup>()).Length;
                Mark(F($"potion spawned at {potionAt}: health pickups {before} -> {after}, bird {CollectorBird.State}, carrying {CollectorBird.CarriedCount}"));
                var bird = CollectorBird.BirdTransform;
                if (bird != null) CloseUpFollow(bird, 11f); // r21: a fixed spot missed the grab; ride along with the bird
                else CloseUp(potionAt, 12f);
                yield return WaitFor(() => CollectorBird.BirdAt != null && Vector3.Distance(CollectorBird.BirdAt.Value, potionAt) < 4f, 10f);
                Capture("collector-potion-approach");
                yield return WaitFor(() => CollectorBird.PotionsFetched > fetched, 4f);
                yield return 0.15f;
                Capture("collector-potion");
                yield return 1.0f; // r23: at 0.4 s the bird was still on the ground with it
                Capture("collector-potion-carry");
                Check(CollectorBird.PotionsFetched > fetched, F($"the bird picked up the far potion ({CollectorBird.PotionsFetched - fetched})"));
                yield return WaitFor(() => CollectorBird.PotionsDelivered > delivered, 8f);
                Check(CollectorBird.PotionsDelivered > delivered, F($"the bird brought the potion to the wizard ({CollectorBird.PotionsDelivered - delivered})"));
            }

            // dive: an elite 10 m away gets dive-bombed and marked
            player = Taskmaster.PlayerPosition() ?? player;
            // r31: counted before the elite exists; the bird now also dives while fetching, so it may mark the elite on its
            // own while the step still waits, and a later mark on a marked enemy only extends it
            var made = BirdMark.Made;
            var dives = CollectorBird.Dives;
            List<Enemy> elites = new();
            foreach (var type in new[] { EnemyType.EliteBuffer, EnemyType.EliteExplodingTick, EnemyType.EliteTeethyWorm, EnemyType.Crablodon })
            {
                elites = Spawn(type, player!.Value + new Vector3(-10f, 0f, 0f), 0.1f, 1);
                if (elites.Count > 0) break;
            }

            if (!Check(elites.Count > 0, "an elite to dive at")) yield break;
            var elite = elites[0];
            var health = Health(elite);
            if (!Check(health != null, "the elite has health")) yield break;
            yield return WaitFor(() => (CollectorBird.State == BirdState.Idle || CollectorBird.State == BirdState.Fetching) && CollectorBird.CarriedCount == 0, 10f); // r30: a dive needs an empty-handed bird
            if (BirdMark.Made == made) CollectorBird.DiveNow();
            var diver = CollectorBird.BirdTransform;
            if (diver != null) CloseUpFollow(diver, 13f);
            else CloseUpFollow(elite.transform, 13f);
            yield return WaitFor(() => CollectorBird.Dives > dives, 6f);
            Check(CollectorBird.Dives > dives, "the bird dives at the elite");
            yield return WaitFor(() => CollectorBird.State == BirdState.Diving && CollectorBird.BirdAt != null && Vector3.Distance(CollectorBird.BirdAt.Value, elite.transform.position) < 5f, 4f);
            Capture("collector-dive");
            yield return WaitFor(() => BirdMark.Made > made, 8f);
            CloseUpFollow(elite.transform, 14f);
            yield return 0.25f;
            Capture("collector-mark");
            if (BirdMark.Made <= made)
                Mark(F($"no mark: bird {CollectorBird.State} at {CollectorBird.BirdAt}, elite at {elite.transform.position}, elite health {health!.CurrentHealth:0}"));
            Check(BirdMark.Made > made && BirdMark.IsMarked(health!), "the dive marked the elite (gold circle)");

            // a normal hit from the wizard on the marked elite turns critical
            var crits = BirdMark.Crits;
            var hp = health!.CurrentHealth;
            var hit = new PlayerSpellDamageInfo(Taskmaster.LocalClientId, SpellType.Orb);
            hit.Damage = 10f;
            health.TakeDamage(10f, hit, false);
            var lost = hp - health.CurrentHealth;
            Check(BirdMark.Crits > crits, F($"a hit on the marked elite became a crit (10 -> {lost:0.#} health)"));
            yield return CollectorRules.MarkSeconds + 0.5f;
            Check(!BirdMark.IsMarked(health), F($"the mark wears off after {CollectorRules.MarkSeconds:0} s"));
            crits = BirdMark.Crits;
            health.TakeDamage(10f, hit, false);
            Check(BirdMark.Crits == crits, "after the mark, hits are normal again");
        }
        finally
        {
            MissionBonuses.ForceCollectorMastery = false;
            CloseUpOff();
        }
    }

    private static readonly (int W, int H)[] FitSizes = { (1280, 1024), (1440, 900), (1600, 900), (1920, 1080) };

    /// <summary>0.7.1: Stefan's 7th column ran under the details text on a smaller screen. Opens the Enchantments screen at several window sizes and checks the grid ends left of the text.</summary>
    private static IEnumerator GridFit()
    {
        UpgradeBuyerUI? buyer = null;
        yield return WaitFor(() => (buyer = ArcaneShop.FindReadyBuyer()) != null && ArcaneColumn.IsBuilt(buyer), 15f);
        if (buyer == null || !ArcaneColumn.IsBuilt(buyer))
        {
            Mark("grid fit: no Enchantments screen on the main menu (or our columns aren't built); skipped");
            yield break;
        }

        var startW = Screen.width;
        var startH = Screen.height;
        var startMode = Screen.fullScreenMode;
        Mark($"grid fit: start {startW}x{startH} {startMode}, Enchantments active in hierarchy: {buyer.gameObject.activeInHierarchy}");
        // r24: Open() alone left the Missions tab showing (the grid parked off to the side); switch tabs like a player
        var switcher = PanelSwitcher.Instance;
        PanelSwitcher.ButtonPanelPair? before = null, enchantments = null;
        if (switcher != null && switcher.pairs != null)
        {
            before = switcher.currentPair;
            foreach (var pair in switcher.pairs)
                if (pair != null && pair.Panel != null && pair.Panel.Pointer == buyer.Pointer) enchantments = pair;
        }

        if (enchantments != null) switcher!.ShowPanel(enchantments);
        else buyer.Open();
        Mark($"grid fit: Enchantments tab {(enchantments != null ? "selected through the tab bar" : "not in the tab bar; opened directly")}");
        yield return 2f;
        foreach (var (w, h) in FitSizes)
        {
            Screen.SetResolution(w, h, FullScreenMode.Windowed);
            yield return 1.5f; // the fitter refits 0.4 s after the size changes, on its 0.25 s tick
            var probe = ShopFitter.Probe(buyer);
            Capture($"grid-fit-{w}x{h}");
            Check(probe != null && probe.Value.Right > 1f && probe.Value.Limit > 1f && probe.Value.Right <= probe.Value.Limit + 1f && probe.Value.Left >= -1f, // r23: 0 vs 0 passed; r24: left edge too
                probe == null
                    ? $"grid fit at {w}x{h}: could not measure"
                    : F($"grid fit at {w}x{h} (screen {Screen.width}x{Screen.height}): grid {probe.Value.Left:0}..{probe.Value.Right:0}, details text starts at {probe.Value.Limit:0}, scale {ShopFitter.LastScale:0.###}"));
        }

        Screen.SetResolution(startW, startH, startMode);
        yield return 1f;
        try
        {
            if (enchantments != null && before != null) switcher!.ShowPanel(before);
            else buyer.Close();
        }
        catch (Exception ex)
        {
            Mark($"grid fit: closing the screen failed ({ex.GetType().Name}: {ex.Message})");
        }

        yield return 1f;
        Mark($"grid fit: restored {Screen.width}x{Screen.height} {Screen.fullScreenMode}");
    }

    /// <summary>A spot on open, walkable ground about this far from a point (tries eight directions), for spawns the camera can see.</summary>
    private static Vector3 OpenGround(Vector3 from, float distance)
    {
        for (var i = 0; i < 8; i++)
        {
            var a = i * Mathf.PI / 4f;
            var want = from + new Vector3(Mathf.Cos(a) * distance, 0f, Mathf.Sin(a) * distance);
            if (UnityEngine.AI.NavMesh.SamplePosition(want, out var hit, 1.5f, UnityEngine.AI.NavMesh.AllAreas)) return hit.position;
        }

        return from + new Vector3(distance, 0f, 0f);
    }

    private static EnemyHealthContainer? Health(Enemy enemy)
    {
        var hitbox = enemy == null ? null : enemy.hitbox;
        return hitbox == null || hitbox.HealthContainer == null ? null : hitbox.HealthContainer.TryCast<EnemyHealthContainer>();
    }

    /// <summary>How far the last knocked enemies moved the way they were knocked (mean, ground plane).</summary>
    private static float KnockTravel()
    {
        var sum = 0f;
        var n = 0;
        foreach (var (enemy, from, dir) in TaskUpgrades.LastKnocks)
        {
            if (enemy == null) continue;
            var d = enemy.transform.position - from;
            sum += d.x * dir.x + d.z * dir.z;
            n++;
        }

        return n == 0 ? float.NaN : sum / n;
    }

    /// <param name="goneAt">null: skip dead or pooled enemies; else count them at this distance (sacrificed = at the altar).</param>
    private static float MeanDistance(List<Enemy> enemies, Vector3 to, float? goneAt = null)
    {
        var sum = 0f;
        var n = 0;
        foreach (var e in enemies)
        {
            var h = e == null || e.WasCollected ? null : Health(e);
            if (e == null || e.WasCollected || !e.gameObject.activeInHierarchy || h == null || h.CurrentHealth <= 0f)
            {
                // r18: a pooled enemy sits far away, which read as "pushed away from the altar"
                if (goneAt == null) continue;
                sum += goneAt.Value;
                n++;
                continue;
            }

            var p = e.transform.position;
            sum += TaskmasterRules.Distance(p.x, p.z, to.x, to.z);
            n++;
        }

        return n == 0 ? float.NaN : sum / n;
    }

    // ---------------------------------------------------------------------------------------------------- bodies

    private static IEnumerator CaptureBody()
    {
        var capture = Manager<CaptureObjectiveManager>();
        var points = capture == null ? null : capture.spawnedCapturePoints;
        if (!Check(points != null && points.Count > 0, "capture circles found")) yield break;
        var point = points![0];
        var center = point.transform.position;
        Mark(F($"circle radius {point.currentRadius:0.#}, capture time {point.captureTimeInSeconds:0.#} s"));

        // levels: put the wizard in the circle and compare the fill speed at +0% and +25%
        var body = Taskmaster.Identity == null ? null : Taskmaster.Identity.currentGameplayPlayer;
        if (body != null) body.transform.position = center;
        yield return 1f;
        var rate0 = 0f;
        var rate25 = 0f;
        Taskmaster.ProgressOverride = 0f;
        var t0 = point.captureTimer;
        yield return 2f;
        rate0 = (point.captureTimer - t0) / 2f;
        Taskmaster.ProgressOverride = 25f;
        t0 = point.captureTimer;
        yield return 2f;
        rate25 = (point.captureTimer - t0) / 2f;
        Mark(F($"fill speed in the circle: {rate0:0.###}/s at +0%, {rate25:0.###}/s at +25%"));
        if (rate0 > 0f) Check(Math.Abs(rate25 / rate0 - 1.25f) < 0.12f, F($"+25% fills the circle 1.25x as fast ({rate25 / rate0:0.##}x)"));
        else Mark("the wizard couldn't be moved into the circle, fill speed not measured");

        // pulse: wizard out of the circle (or it fills and the objective ends), fill it past half, enemies around it
        if (body != null) body.transform.position = center + new Vector3(point.currentRadius * 4f + 6f, 0f, 0f);
        Taskmaster.OwnerEverywhere = true;
        point.captureTimer = point.captureTimeInSeconds * 0.3f;
        var reach = point.currentRadius * TaskmasterRules.PulseRadiusFactor;
        var enemies = Spawn(EnemyType.FleshCrab, center, reach * 0.6f, 6);
        CloseUp(center, reach * 2.6f);
        // r25/r27: a small, fast circle filled past half during this wait and pulsed early (then NaN travel);
        // hold it under half until we measure
        for (var held = 0f; held < 1.5f; held += 0.1f)
        {
            point.captureTimer = point.captureTimeInSeconds * 0.3f;
            yield return 0.1f;
        }

        var before = MeanDistance(enemies, center);
        var pulses = TaskUpgrades.Pulses;
        TaskUpgrades.LastKnocks.Clear();
        point.captureTimer = point.captureTimeInSeconds * 0.6f;
        yield return WaitFor(() => TaskUpgrades.Pulses > pulses, TaskmasterRules.PulseInterval + 1.5f);
        yield return 0.2f;
        Capture("capture-pulse");
        Check(TaskUpgrades.Pulses > pulses, $"the circle pulsed ({TaskUpgrades.Pulses})");
        Check(TaskUpgrades.PulseHits > 0, $"the pulse hit enemies ({TaskUpgrades.PulseHits})");
        yield return 0.2f;
        var travel = KnockTravel();
        Check(travel > 1f, F($"the pulse knocked enemies away ({travel:0.#} units outward, mean distance {before:0.#} -> {MeanDistance(enemies, center):0.#})"));
    }

    private static IEnumerator SacrificeBody()
    {
        var sacrifice = Manager<SacrificeObjectiveManager>();
        var altar = sacrifice == null ? null : sacrifice.activeSacrificePoint;
        if (!Check(altar != null, "altar found")) yield break;
        var center = altar!.transform.position;
        var enemies = Spawn(EnemyType.FleshCrab, center, TaskmasterRules.LureRadius * 0.8f, 6);
        CloseUp(center, TaskmasterRules.LureRadius * 2.2f);
        yield return 0.5f;
        var before = MeanDistance(enemies, center);
        var lures = TaskUpgrades.Lures;
        TaskUpgrades.LastKnocks.Clear();
        yield return WaitFor(() => TaskUpgrades.Lures > lures && TaskUpgrades.LastKnocks.Count > 0, TaskmasterRules.LureInterval + 1.5f);
        yield return 0.2f; // r19: at 0.6 s the tethers had faded and the shot had none
        Capture("sacrifice-lure");
        yield return TaskmasterRules.LureSeconds;
        var travel = KnockTravel();
        int inside = 0, gone = 0;
        foreach (var e in enemies)
        {
            var h = e == null || e.WasCollected ? null : Health(e);
            if (e == null || e.WasCollected || !e.gameObject.activeInHierarchy || h == null || h.CurrentHealth <= 0f) gone++; // sacrificed
            else if (Vector3.Distance(e.transform.position, center) <= altar.radius) inside++;
        }

        Check(inside + gone >= (enemies.Count + 1) / 2, F($"most lured enemies end up in the altar's area ({inside} inside, {gone} sacrificed, of {enemies.Count}, radius {altar.radius:0.#})"));
        Check(TaskUpgrades.Lures > lures && TaskUpgrades.Lured > 0, $"the altar lured enemies ({TaskUpgrades.Lured} pulls)");
        var afterLure = MeanDistance(enemies, center, 0f);
        Check(float.IsNaN(afterLure) || before - afterLure > 3f, F($"lured enemies were pulled toward the altar (mean distance {before:0.#} -> {afterLure:0.#}, knock travel {travel:0.#})"));

        // levels: kill one on the altar, the sacrifice counts 1.25x
        var progress = sacrifice!.progress.Value;
        var victims = Spawn(EnemyType.FleshCrab, center, 0.5f, 1);
        yield return 0.5f;
        foreach (var v in victims)
        {
            var h = Health(v);
            if (h != null) TaskUpgrades.Hurt(h, h.MaxHealth * 5f, false);
        }

        yield return 1f;
        Mark(F($"altar progress {progress:0.###} -> {sacrifice.progress.Value:0.###}, Taskmaster bonus {TaskUpgrades.BonusProgress:0.###}"));
        Check(TaskUpgrades.BonusProgress > 0f, "a sacrifice counted extra with +25%");
    }

    private static IEnumerator HerdingBody()
    {
        var herd = Manager<HerdingObjectiveManager>();
        var llamas = herd == null ? null : herd.currentHerdingTargets;
        if (!Check(llamas != null && llamas.Count > 0, "llamas found")) yield break;
        var lama = llamas![0];
        lama.SetWillFollowHerders(true);
        yield return 0.5f;
        Mark(F($"llama follow speed {lama.followSpeed:0.##}"));
        Check(TaskUpgrades.Summary() != null && lama.followSpeed > 0f, "llama has a follow speed");
        var zone = lama.GetZonePosition();
        CloseUp(zone, HerdingObjectiveManager.ZoneRadius * 3f);
        // hold the llama in the zone until the pen notices (its own movement can carry it back out)
        yield return WaitFor(() =>
        {
            if (lama != null && !lama.WasCollected) lama.transform.position = zone;
            return Taskmaster.LlamaPenInstalled || TaskUpgrades.Decharmed > 0;
        }, 5f);
        yield return 0.5f;
        Capture("herding-pen");
        if (Taskmaster.LlamaPenInstalled)
        {
            Check(TaskUpgrades.Decharmed == 0, "Llama Pen is installed, so Taskmaster leaves the pen to it");
        }
        else
        {
            Check(TaskUpgrades.Decharmed > 0, $"a llama in the zone stops following ({TaskUpgrades.Decharmed})");
            Check(!lama.WillFollowHerders, "that llama no longer follows");
        }
    }

    private static IEnumerator PushBody()
    {
        var push = Manager<PushObjectiveManager>();
        var cores = push == null ? null : push.spawnedPushables;
        if (!Check(cores != null && cores.Count > 0, "cores found")) yield break;
        var core = cores![0];
        var zone = push!.transform.position;
        var radius = push.zoneRadius;
        Mark(F($"core push force {core.pushForce:0.#}, zone radius {radius:0.#}"));
        yield return 0.5f;
        Check(TaskUpgrades.GuardsPosted == TaskmasterRules.GuardCount, $"{TaskUpgrades.GuardsPosted} crab goalkeepers stand around the zone");
        CloseUp(zone, radius * 2f + 10f);
        yield return 1f;
        Capture("push-goalkeepers");

        // roll a core to just outside the zone's edge, as if a player pushed it there
        var c = core.transform.position;
        var (dx, dz) = TaskmasterRules.Direction(zone.x, zone.z, c.x, c.z);
        var spot = new Vector3(zone.x + dx * (radius + 4f), c.y, zone.z + dz * (radius + 4f));
        if (core.rigidBody != null)
        {
            core.rigidBody.velocity = Vector3.zero;
            core.rigidBody.position = spot;
        }

        core.transform.position = spot;
        var before = radius + 4f;
        var kicks = TaskUpgrades.Kicks;
        TaskUpgrades.KickAnywhere = true; // the step runs before the start grace and away from the wizard
        CloseUp(spot, 9f); // r18: the zone-wide shot made the kick burst a speck
        yield return 0.25f;
        Capture("push-runup"); // 0.7.1: the crab should be on its way, the core still where it was
        yield return WaitFor(() => TaskUpgrades.Kicks > kicks, 3f);
        yield return 0.12f;
        Capture("push-kick");
        CloseUp(zone, radius * 2f + 10f);
        yield return WaitFor(() => core == null || core.isInZone, 5f);
        c = core.transform.position;
        var after = TaskmasterRules.Distance(c.x, c.z, zone.x, zone.z);
        Check(TaskUpgrades.Kicks > kicks, $"a goalkeeper kicked the core ({TaskUpgrades.Kicks} kicks)");
        Check(core.isInZone || after < radius, F($"the core ended up in the zone ({before:0.#} -> {after:0.#} from the centre, zone radius {radius:0.#})"));
        Capture("push-scored");
        TaskUpgrades.KickAnywhere = false;
    }

    /// <summary>A Push objective with Taskmaster fully off, ended the same way: does the game's own Push end log an error too?</summary>
    private static IEnumerator PlainPush()
    {
        if (EndObjective()) yield return 5f;
        Taskmaster.Switches.Clear();
        Taskmaster.ProgressOverride = 0f;
        Taskmaster.AllOff = true; // a truly vanilla Push: no goalkeepers either
        var director = ObjectiveDirector.Instance;
        var until = Time.realtimeSinceStartup + 20f;
        while (director != null && director.ActiveObjective != null && Time.realtimeSinceStartup < until) yield return 1f;
        var started = director == null ? null : director.StartObjective(Objective.Push);
        Mark(started == null ? "plain Push didn't start" : "plain Push started (Taskmaster off); ending it in 3 s - watch LogOutput.log for an error right after");
        yield return 3f;
        EndObjective();
        yield return 5f;
        Taskmaster.AllOff = false;
        Taskmaster.ProgressOverride = 25f;
    }

    private static IEnumerator CollectBody()
    {
        var collect = Manager<CollectObjectiveManager>();
        if (!Check(collect != null, "collect objective found")) yield break;
        yield return 4f; // let a few spawn
        var shy = 0;
        Collectable? first = null;
        var items = collect!.currentCollectables;
        for (var i = 0; items != null && i < items.Count; i++)
        {
            var item = items[i];
            if (item == null || !TaskUpgrades.IsShy(item)) continue;
            shy++;
            first ??= item;
        }

        Mark($"variant {collect.GetVariantName()}: {items?.Count ?? 0} collectable(s), {shy} shy");
        var (before, after) = TaskUpgrades.LastTimer2;
        Check(after > before * 1.2f, F($"+25% gives more time ({before:0} -> {after:0} s)"));
        if (first == null)
        {
            Mark("no shy (running-away) collectables in this variant; friendly mushrooms not exercised");
            yield break;
        }

        var player = Taskmaster.PlayerPosition() ?? Vector3.zero;
        var d0 = Vector3.Distance(first.transform.position, player);
        CloseUpFollow(first.transform, 9f);
        yield return 3f;
        Capture("collect-mushroom");
        player = Taskmaster.PlayerPosition() ?? player;
        var d1 = first == null ? 0f : Vector3.Distance(first.transform.position, player);
        Check(TaskUpgrades.Charmed > 0, $"shy collectables stop fleeing ({TaskUpgrades.Charmed})");
        Check(d1 < d0 - 1f, F($"a shy collectable walked toward you ({d0:0.#} -> {d1:0.#})"));
    }

    private static IEnumerator HuntBody()
    {
        var hunt = Manager<HuntTargetObjective>();
        var target = hunt == null ? null : hunt.currentHuntTarget;
        var health = target == null ? null : target.HealthContainer;
        if (!Check(target != null && health != null, "hunt target found")) yield break;
        CloseUpFollow(target!.transform, 12f);
        yield return 0.5f;
        Capture("hunt-start");
        Check(TaskUpgrades.TraitorMarked, "the hunt target is marked (ring under it)");

        // levels: one of the owner's hits counts 1.25x
        var hp = health!.CurrentHealth;
        var scaled = TaskUpgrades.ScaledHits;
        TaskUpgrades.Hurt(health, 100f, false);
        var lost = hp - health.CurrentHealth;
        Check(TaskUpgrades.ScaledHits > scaled, "your hit on the target was scaled");
        Mark(F($"a 100 hit took {lost:0.#} health (x1.25 from Taskmaster, the rest is the game's own damage taken modifiers)"));

        // golden frenzy: kill the target, the wizard gets faster attacks + move speed for a while
        var stats = Taskmaster.Identity == null ? null : Taskmaster.Identity.stats;
        if (!Check(stats != null, "wizard stats found")) yield break;
        // r21: the character FireRate is 0 (a bonus the spells read), so judge the first spell's own fire rate
        var spells = stats!.GetEquippedSpells();
        var spell = spells != null && spells.Count > 0 ? spells[0] : default;
        var fire = PlayerAccess.SpellValue(stats!, spell, StatType.FireRate);
        var move = PlayerAccess.CharacterValue(stats!, StatType.MovementSpeed);
        var kills = TaskUpgrades.HuntKills;
        var started = Frenzy.Started;
        TaskUpgrades.Hurt(health, health.CurrentHealth + 50f, false);
        yield return WaitFor(() => Frenzy.Started > started, 3f);
        var body = Taskmaster.Identity == null ? null : Taskmaster.Identity.currentGameplayPlayer;
        if (body != null) CloseUpFollow(body.transform, 13f);
        yield return 0.35f;
        Capture("hunt-frenzy");
        Check(TaskUpgrades.HuntKills > kills && Frenzy.Active, F($"killing the hunt target started the golden frenzy (kills {TaskUpgrades.HuntKills}, frenzy {(Frenzy.Active ? "on" : "off")})"));
        var fireOn = PlayerAccess.SpellValue(stats!, spell, StatType.FireRate);
        var moveOn = PlayerAccess.CharacterValue(stats!, StatType.MovementSpeed);
        Check(Math.Abs(fireOn - fire) > 0.001f, F($"frenzy changed {spell}'s fire rate ({fire:0.###} -> {fireOn:0.###}, character bonus {PlayerAccess.CharacterValue(stats!, StatType.FireRate):0.##})"));
        Check(moveOn > move + 0.001f, F($"frenzy raised move speed ({move:0.##} -> {moveOn:0.##})"));
        Check(Math.Abs(Frenzy.EndsAt - Time.time - TaskmasterRules.FrenzySeconds) < 1.5f, F($"the frenzy lasts {TaskmasterRules.FrenzySeconds:0} s (ends in {Frenzy.EndsAt - Time.time:0.#} s)"));
        // 12-03: the circle turns and breathes with gold ripples, and a buff icon with a timer sits above the health bar
        var ripples = Frenzy.Ripples;
        if (body != null) CloseUpFollow(body.transform, 7f);
        for (var f = 1; f <= 4; f++)
        {
            yield return 0.25f;
            Capture($"hunt-frenzy-ground-{f}");
        }

        Check(Frenzy.Ripples > ripples, F($"gold ripples run out from under the wizard ({Frenzy.Ripples - ripples} in 1 s)"));
        Check(FrenzyBuffIcon.ShownBy != "none", $"the frenzy buff icon is up ({FrenzyBuffIcon.ShownBy})");
        CloseUpOff();
        yield return 0.5f;
        Capture("hunt-frenzy-buff-icon");
        yield return 1f;
        Capture("hunt-frenzy-run");
        Frenzy.Stop();
        yield return 0.1f;
        Check(FrenzyBuffIcon.ShownBy == "none", "the buff icon goes when the frenzy ends");
        yield return 0.2f;
        var fireOff = PlayerAccess.SpellValue(stats!, spell, StatType.FireRate);
        var moveOff = PlayerAccess.CharacterValue(stats!, StatType.MovementSpeed);
        Check(Math.Abs(fireOff - fire) < 0.01f && Math.Abs(moveOff - move) < 0.01f, F($"after the frenzy the stats are back ({fireOff:0.##}, {moveOff:0.##})"));
    }

    private static IEnumerator PetrifiedBody()
    {
        var statues = Manager<PetrifiedEnemiesObjectiveManager>();
        if (!Check(statues != null, "petrified objective found")) yield break;
        yield return WaitFor(() => statues!.petrifiedEnemies != null && statues.petrifiedEnemies.Count > 0, 15f);
        var list = statues!.petrifiedEnemies;
        PetrifiedEnemy? statue = null;
        var player = Taskmaster.PlayerPosition() ?? Vector3.zero;
        for (var i = 0; list != null && i < list.Count; i++)
            if (list[i] != null && (statue == null || Vector3.Distance(list[i].transform.position, player) < Vector3.Distance(statue.transform.position, player)))
                statue = list[i];
        if (!Check(statue != null, "a statue to smash")) yield break;
        var spot = statue!.transform.position;
        var crabs = Spawn(EnemyType.FleshCrab, spot + new Vector3(3f, 0f, 0f), 1.5f, 5);
        yield return 1f;
        CloseUp(spot, 11f);
        yield return 0.5f;
        var waves = TaskUpgrades.Waves;
        var health = statue.healthContainer;
        if (health != null) TaskUpgrades.Hurt(health, health.MaxHealth * 5f, false);
        yield return WaitFor(() => TaskUpgrades.Waves > waves, 5f);
        yield return 0.25f;
        Capture("petrified-wave");
        yield return 1f;
        Capture("petrified-stoned");
        Check(TaskUpgrades.Waves > waves, $"smashing a statue sent a stone wave ({TaskUpgrades.Waves})");
        Check(TaskUpgrades.StoneNow > 0, $"enemies near it turned to stone ({TaskUpgrades.StoneNow} now, {TaskUpgrades.Stoned} total)");
        var frozen = 0;
        var stoned = new System.Collections.Generic.List<Enemy>();
        foreach (var c in crabs)
        {
            var f = c == null ? null : c.GetComponentInChildren<FreezeStateHandler>();
            if (f != null && f.IsFrozen) { frozen++; stoned.Add(c!); }
        }

        Check(frozen > 0, $"the game sees them as frozen ({frozen} of {crabs.Count})");
        yield return TaskmasterRules.StoneSeconds + 0.5f;
        Check(TaskUpgrades.StoneNow == 0, $"they thaw after {TaskmasterRules.StoneSeconds:0} s ({TaskUpgrades.StoneNow} still stone)");
        // 12-03: thawed enemies glided around without animating
        yield return 0.3f;
        // r32: the crabs animate by vertex animation (VertexAnimationSpeedHandler), a frame rate in their renderers' blocks
        int animated = 0, still = 0;
        var block = new MaterialPropertyBlock();
        // r33: only the crabs the wave stoned; one the wave missed can stand still on its own
        foreach (var c in stoned)
        {
            if (c == null || c.WasCollected) continue;
            foreach (var v in c.GetComponentsInChildren<VertexAnimationSpeedHandler>(false))
            {
                if (v == null || v.animatedRenderers == null) continue;
                for (var i = 0; i < v.animatedRenderers.Count; i++)
                {
                    var r = v.animatedRenderers[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(block);
                    if (block.GetFloat(VertexAnimationSpeedHandler.FramerateProperty) > 0.001f) animated++;
                    else still++;
                }
            }

            foreach (var a in c.GetComponentsInChildren<Animator>(false))
                if (a != null) { if (a.enabled && a.speed > 0.001f) animated++; else still++; }
        }

        Mark(F($"after the thaw: {animated} animated renderer(s)/animator(s), {still} at a standstill"));
        Check(still == 0 && animated > 0, F($"thawed enemies animate again ({animated} running, {still} stopped)"));
        if (crabs.Count > 0 && crabs[0] != null) CloseUp(crabs[0].transform.position, 6f);
        yield return 0.5f;
        Capture("petrified-thawed-walking");
        var (before, after) = TaskUpgrades.LastTimer2;
        Check(after > before * 1.2f, F($"+25% gives more time ({before:0} -> {after:0} s)"));

        // Stefan 12-02: an exploding enemy killed while stone blew up in the stone texture
        var tickSpot = OpenGround(Taskmaster.PlayerPosition() ?? Vector3.zero, 7f);
        var ticks = Spawn(EnemyType.ExplodingTick, tickSpot, 1.5f, 3);
        if (ticks.Count == 0) yield break;
        yield return 0.6f;
        var stonedBefore = TaskUpgrades.Stoned;
        TaskUpgrades.StoneWave(tickSpot, Time.unscaledTime);
        CloseUpFollow(ticks[0].transform, 11f);
        yield return 0.5f;
        Check(TaskUpgrades.Stoned > stonedBefore, F($"the exploding ticks turned to stone ({TaskUpgrades.Stoned - stonedBefore})"));
        Mark($"tick renderers skinned: {StoneSkinReport(ticks)}");
        Capture("petrified-ticks-stone");
        foreach (var t in ticks)
        {
            var h = t == null ? null : Health(t);
            if (h != null) TaskUpgrades.Hurt(h, h.CurrentHealth + 50f);
        }

        yield return 0.15f;
        // r26: StoneNow also counted live crabs caught in the same wave, so the check flipped run to run; count the ticks only
        var stillStone = 0;
        foreach (var t in ticks)
        {
            var h = t == null ? null : Health(t);
            if (h != null && TaskUpgrades.IsStone(h)) stillStone++;
        }

        Check(stillStone == 0, F($"dead stone enemies drop the stone skin before their death effect ({stillStone} of {ticks.Count} ticks still stone)"));
        Capture("petrified-ticks-explode");
        yield return 0.35f;
        Capture("petrified-ticks-explode-2");
    }

    /// <summary>Which of the enemies' renderers would get the stone skin (body) and which are left alone (effects).</summary>
    private static string StoneSkinReport(List<Enemy> enemies)
    {
        var body = new List<string>();
        var effect = new List<string>();
        foreach (var e in enemies)
        {
            if (e == null) continue;
            foreach (var r in e.GetComponentsInChildren<Renderer>(true))
                (TaskUpgrades.LooksLikeEffect(r) ? effect : body).Add(r.gameObject.name + ":" + (r.sharedMaterial == null || r.sharedMaterial.shader == null ? "?" : r.sharedMaterial.shader.name));
            break;
        }

        return $"body [{string.Join(", ", body)}], effects [{string.Join(", ", effect)}]";
    }

    private static IEnumerator CleanBody()
    {
        var clean = Manager<CleanObjectiveManager>();
        var zone = clean == null ? null : clean.cleanZone;
        if (!Check(zone != null, "sludge zone found")) yield break;
        Taskmaster.Switches.Force(TaskUpgrade.Clean, false); // a clean 'before' shot: the wizard's own hits paint too
        Mark(F($"clean threshold {clean!.cleanCompletionTreshold:0.###}"));
        var bounds = zone!.GetBounds();
        var c = bounds.center;
        var center = new Vector3(c.x, zone.transform.position.y, c.y);
        CloseUp(center, Math.Max(bounds.width, bounds.height) * 1.2f);
        yield return 1f;
        var before = TaskUpgrades.CleaningProgress;
        Capture("clean-before");
        yield return 0.2f;
        Taskmaster.Switches.Force(TaskUpgrade.Clean, true);
        for (var i = 0; i < 8; i++)
        {
            var a = i * Mathf.PI * 2f / 8f;
            var r = Math.Min(bounds.width, bounds.height) * 0.25f;
            TaskUpgrades.OwnerHitAt(center + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r), true);
        }

        // and one from a real hit: an enemy in the zone takes the owner's damage
        var victims = Spawn(EnemyType.FleshCrab, center, 0.5f, 1);
        yield return 0.5f;
        var paints = TaskUpgrades.Paints;
        foreach (var v in victims)
        {
            var h = Health(v);
            if (h != null) TaskUpgrades.Hurt(h, 1f, false);
        }

        yield return 1.5f;
        Capture("clean-after");
        var after = TaskUpgrades.CleaningProgress;
        Check(TaskUpgrades.SplashLayer >= 0, $"splashes have a layer only the sludge mask sees ({TaskUpgrades.SplashLayer})");
        Check(TaskUpgrades.Paints > paints, $"an owner hit in the zone splashed ({TaskUpgrades.Paints})");
        Check(after > before + 0.01f, F($"splashes cleaned sludge ({before:0.###} -> {after:0.###})"));
    }

    /// <summary>The order's step and the pillar it wants next (-1 when it can't be known yet).</summary>
    private static (int Seq, int Expected) OrderNext(OrderObjective order)
    {
        var d = order.currentOrderDeterminer;
        var simon = d?.TryCast<SimonSaysOrderDeterminer>();
        if (simon != null)
        {
            var seq = simon.sequencePosition;
            var list = simon.determinedOrder;
            return (seq, seq > 0 && list != null && seq < list.Count ? list[seq] : -1);
        }

        var random = d?.TryCast<RandomOrderDeterminer>();
        if (random != null)
        {
            var seq = random.sequencePosition;
            var list = random.correctOrder;
            return (seq, list != null && seq < list.Count ? list[seq] : -1);
        }

        return (-1, -1);
    }

    /// <summary>An unlit pillar that isn't the expected one (lit pillars ignore presses).</summary>
    private static int WrongPillar(Il2CppSystem.Collections.Generic.List<OrderObjectiveInteractable> pillars, int expected)
    {
        for (var i = 0; i < pillars.Count; i++)
            if (i != expected && pillars[i] != null && pillars[i].state == OrderObjectiveInteractableState.Idle) return i;
        return (expected + 1) % pillars.Count;
    }

    private static IEnumerator OrderBody()
    {
        var order = Manager<OrderObjective>();
        var pillars = order == null ? null : order.interactableObjects;
        if (!Check(pillars != null && pillars.Count >= 2, "pillars found")) yield break;
        TaskUpgrades.PillarCorrect(order!, 0);
        TaskUpgrades.PillarCorrect(order!, 1);
        Check(TaskUpgrades.FenceLinks == 1 && TaskFx.BeamCount == 1, $"two correct pillars make one beam ({TaskUpgrades.FenceLinks} link, {TaskFx.BeamCount} beam)");
        var a = pillars![0].transform.position;
        var b = pillars[1].transform.position;
        var mid = (a + b) * 0.5f;
        Spawn(EnemyType.FleshCrab, mid, 0.3f, 2);
        CloseUp(mid, Vector3.Distance(a, b) * 0.9f + 3f);
        var zaps = TaskUpgrades.Zaps;
        yield return WaitFor(() => TaskUpgrades.Zaps > zaps, 6f);
        yield return 0.1f;
        Capture("order-fence");
        yield return 0.3f; // the capture is taken at the end of the frame: keep the fence up until then
        Check(TaskUpgrades.Zaps > zaps, $"the fence zapped enemies on it ({TaskUpgrades.Zaps})");

        // spare mistake: the first wrong pillar is forgiven, the second resets as usual
        var forgiven = OrderSpare.Forgiven;
        var wrongs = OrderSpare.Wrongs;
        var rotate = 0;
        for (var press = 0; press < 24 && OrderSpare.Forgiven == forgiven && !order!.isDespawning; press++)
        {
            var (seq, expected) = OrderNext(order);
            int pick;
            if (seq >= 1 && expected >= 0) pick = WrongPillar(pillars, expected); // known wrong press with progress to lose
            else if (expected >= 0) pick = expected; // make progress first
            else pick = rotate++ % pillars.Count; // the game decides
            var progress = order.completionTracker == null ? -1f : order.completionTracker.CurrentProgress;
            Mark(F($"press pillar {pick} at step {seq} (expected {expected}, progress {progress:0.##})"));
            order.OnInteract(pillars[pick]);
            var pressSeq = seq;
            yield return WaitFor(() => OrderSpare.Wrongs > wrongs || OrderNext(order).Seq > pressSeq, 2.5f);
            if (OrderSpare.Wrongs > wrongs && OrderSpare.Forgiven == forgiven && seq <= 0 && progress <= 0f)
            {
                wrongs = OrderSpare.Wrongs; // a wrong press with nothing to lose: no spare needed, try again
                yield return 1.5f;
                continue;
            }

            if (OrderSpare.Wrongs > wrongs && OrderSpare.Forgiven == forgiven)
            {
                // the wrong press is playing out; the spare puts the order back shortly
                var middle = Vector3.zero;
                foreach (var p in pillars) if (p != null) middle += p.transform.position;
                middle /= pillars.Count;
                var span = 0f;
                foreach (var p in pillars) if (p != null) span = Math.Max(span, Vector3.Distance(p.transform.position, middle));
                CloseUp(middle, span + 4f); // every pillar in view: the lit ones come back with a gold burst
                yield return WaitFor(() => OrderSpare.Forgiven > forgiven, TaskmasterRules.SpareRestoreDelay + 3f);
                yield return 0.25f;
                Capture("order-spare");
                yield return 0.3f;
                var (seqAfter, _) = OrderNext(order);
                var progressAfter = order.completionTracker == null ? -1f : order.completionTracker.CurrentProgress;
                Check(seqAfter == seq, $"the forgiven press kept the order at step {seq} (now {seqAfter})");
                // r19: the reading before the press can lag the game's own update by a frame (0, then 1 for the lit pillar), so
                // the bar only has to be no lower than before the wrong press
                Check(progressAfter >= progress - 0.01f, F($"the progress bar is back ({progress:0.##} -> {progressAfter:0.##})"));
                var lit = 0;
                foreach (var p in pillars) if (p != null && p.state == OrderObjectiveInteractableState.Correct) lit++;
                Check(lit >= seq, $"the pillars lit before are lit again ({lit}, step {seq})");
                break;
            }

            yield return 0.5f;
        }

        if (Check(OrderSpare.Forgiven > forgiven, $"one wrong pillar was forgiven ({OrderSpare.Forgiven}, {OrderSpare.Wrongs} wrong)"))
        {
            var wrongNow = OrderSpare.Wrongs;
            for (var press = 0; press < 16 && OrderSpare.Wrongs == wrongNow && !order!.isDespawning; press++)
            {
                var (seq, expected) = OrderNext(order);
                var pick = seq >= 1 && expected >= 0 ? WrongPillar(pillars, expected) : expected >= 0 ? expected : rotate++ % pillars.Count;
                order.OnInteract(pillars[pick]);
                yield return 1.5f;
            }

            yield return TaskmasterRules.SpareRestoreDelay + 0.5f;
            Check(OrderSpare.Wrongs > wrongNow && OrderSpare.Forgiven == forgiven + 1, $"the second wrong pillar is not forgiven ({OrderSpare.Forgiven} forgiven, {OrderSpare.Wrongs} wrong)");
        }

        TaskUpgrades.PillarWrong();
        Check(TaskFx.BeamCount == 0, "a wrong pillar takes the fence down");
        var (before, after) = TaskUpgrades.LastTimer2;
        Check(after > before * 1.2f, F($"+25% gives more time ({before:0} -> {after:0} s)"));
    }
}
