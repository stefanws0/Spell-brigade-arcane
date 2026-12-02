namespace SpellBrigadeArcane.Game;

using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>
/// Live lists of the few game objects the mod watches during a run (summons, turret spells, health potions), kept
/// from the types' own spawn/despawn calls instead of whole-level searches (FindObjectsOfType walks every loaded
/// object: ~4 ms on a fast PC, a dropped frame on a laptop host). One search per list per scene seeds it, so
/// anything spawned before the hooks went in is found too. If a hook can't go in, that list falls back to a search
/// every <see cref="FallbackSeconds"/>.
/// </summary>
internal static class Spawned
{
    private const float FallbackSeconds = 5f;

    public static readonly Watch<Summon> Summons = new("Summon", nameof(Summon.Awake), nameof(Summon.OnDestroy));
    public static readonly Watch<TurretSpell> TurretSpells = new("TurretSpell", nameof(TurretSpell.SetActive), null);
    public static readonly Watch<HealthPickup> Potions = new("HealthPickup", nameof(HealthPickup.OnNetworkSpawn), nameof(HealthPickup.OnNetworkDespawn));

    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        Summons.Install(typeof(Spawned).GetMethod(nameof(SummonAdded), BindingFlags.Static | BindingFlags.NonPublic)!, typeof(Spawned).GetMethod(nameof(SummonGone), BindingFlags.Static | BindingFlags.NonPublic));
        TurretSpells.Install(typeof(Spawned).GetMethod(nameof(TurretAdded), BindingFlags.Static | BindingFlags.NonPublic)!, null);
        Potions.Install(typeof(Spawned).GetMethod(nameof(PotionAdded), BindingFlags.Static | BindingFlags.NonPublic)!, typeof(Spawned).GetMethod(nameof(PotionGone), BindingFlags.Static | BindingFlags.NonPublic));
    }

    private static void SummonAdded(Summon __instance) => Summons.Add(__instance);
    private static void SummonGone(Summon __instance) => Summons.Remove(__instance);
    private static void TurretAdded(TurretSpell __instance) => TurretSpells.Add(__instance);
    private static void PotionAdded(HealthPickup __instance) => Potions.Add(__instance);
    private static void PotionGone(HealthPickup __instance) => Potions.Remove(__instance);

    /// <summary>One watched type: its live objects, seeded once per scene, pruned of destroyed ones on read.</summary>
    internal sealed class Watch<T> where T : Object
    {
        private readonly string _name;
        private readonly string _addMethod;
        private readonly string? _removeMethod;
        private readonly List<T> _items = new();
        private readonly HashSet<IntPtr> _known = new();
        private bool _hooked;
        private int _seededScene = -1;
        private float _searchedAt = -100f;

        public Watch(string name, string addMethod, string? removeMethod)
        {
            _name = name;
            _addMethod = addMethod;
            _removeMethod = removeMethod;
        }

        public void Install(MethodInfo onAdd, MethodInfo? onRemove)
        {
            try
            {
                var add = Method(_addMethod);
                if (add == null || !NativeCode.CanPatch(add, $"{_name}.{_addMethod}", out var why))
                {
                    ModLog.Info($"Spawned: no hook on {_name}.{_addMethod}; that list searches every {FallbackSeconds:0} s instead.");
                    return;
                }

                Plugin.Harmony.Patch(add, postfix: new HarmonyMethod(onAdd));
                if (_removeMethod != null && onRemove != null)
                {
                    var remove = Method(_removeMethod);
                    if (remove != null && NativeCode.CanPatch(remove, $"{_name}.{_removeMethod}", out _))
                        Plugin.Harmony.Patch(remove, prefix: new HarmonyMethod(onRemove));
                }

                _hooked = true;
                ModLog.Info($"Spawned: watching {_name} through {_name}.{_addMethod} ({why}).");
            }
            catch (Exception ex)
            {
                _hooked = false;
                ModLog.Warn($"Spawned: hooking {_name} failed ({ex.GetType().Name}: {ex.Message}); that list searches every {FallbackSeconds:0} s instead.");
            }
        }

        private static MethodInfo? Method(string name)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            return typeof(T).GetMethod(name, flags, null, Type.EmptyTypes, null);
        }

        public void Add(T item)
        {
            try
            {
                if (item != null && _known.Add(item.Pointer)) _items.Add(item);
            }
            catch
            {
                // never break the game's own call
            }
        }

        public void Remove(T item)
        {
            try
            {
                if (item == null || !_known.Remove(item.Pointer)) return;
                for (var i = _items.Count - 1; i >= 0; i--)
                    if (_items[i] == null || _items[i].WasCollected || _items[i].Pointer == item.Pointer) _items.RemoveAt(i);
            }
            catch
            {
                // never break the game's own call
            }
        }

        /// <summary>The live objects. Seeds with one search per scene (or searches every few seconds without a hook).</summary>
        public List<T> Live()
        {
            var scene = SceneManager.GetActiveScene().handle;
            var now = Time.realtimeSinceStartup;
            if (scene != _seededScene || (!_hooked && now - _searchedAt >= FallbackSeconds))
            {
                _seededScene = scene;
                _searchedAt = now;
                Search();
            }

            for (var i = _items.Count - 1; i >= 0; i--)
            {
                var item = _items[i];
                if (item == null || item.WasCollected)
                {
                    _items.RemoveAt(i);
                    continue;
                }

                bool alive;
                try
                {
                    alive = item; // Unity's own "destroyed" check
                }
                catch
                {
                    alive = false;
                }

                if (!alive)
                {
                    _known.Remove(item.Pointer);
                    _items.RemoveAt(i);
                }
            }

            return _items;
        }

        private void Search()
        {
            _items.Clear();
            _known.Clear();
            foreach (var obj in Object.FindObjectsOfType(Il2CppType.Of<T>()))
            {
                var item = obj?.TryCast<T>();
                if (item != null && _known.Add(item.Pointer)) _items.Add(item);
            }
        }
    }
}
