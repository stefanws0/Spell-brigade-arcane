namespace SpellBrigadeArcane.Game;

using System;
using Unity.Netcode;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// What your spells hit when they smash the Hoarder altar: one of the game's own breakable props (the kind spells already
/// break), spawned by the host at the altar with its own look hidden, its loot off and more Health. The mod watches its
/// Health and spills the altar's XP when it breaks. Host only.
/// </summary>
internal sealed class AltarTarget
{
    private static GameObject? _prefab;
    private static bool _prefabSearched;

    private readonly NetworkObject? _network;
    private readonly HealthContainer? _health;

    private AltarTarget(NetworkObject network, HealthContainer health)
    {
        _network = network;
        _health = health;
    }

    /// <summary>True once spells took all its Health (or the game removed it).</summary>
    public bool Broken
    {
        get
        {
            try
            {
                return _network == null || _health == null || !_network.gameObject.activeInHierarchy || !(_health.CurrentHealth > 0f);
            }
            catch (Exception)
            {
                return true; // destroyed under us
            }
        }
    }

    /// <summary>The share of Health left (1 when untouched).</summary>
    public float HealthShare
    {
        get
        {
            try
            {
                return _health != null && _health.MaxHealth > 0f ? Mathf.Clamp01(_health.CurrentHealth / _health.MaxHealth) : 0f;
            }
            catch (Exception)
            {
                return 0f;
            }
        }
    }

    /// <summary>A new target at the altar, or null when this map has no breakable prop to copy (then it can't be smashed).</summary>
    public static AltarTarget? Spawn(Vector3 at, float health, float size)
    {
        var prefab = FindPrefab();
        if (prefab == null) return null;
        try
        {
            var copy = Object.Instantiate(prefab, at, Quaternion.identity);
            copy.name = "ARC_AltarTarget";
            copy.transform.localScale = prefab.transform.localScale * size;
            var container = copy.GetComponent<BreakablePropHealthContainer>() ?? copy.GetComponentInChildren<BreakablePropHealthContainer>(true);
            if (container != null) container.maxHealth = health;
            foreach (var dropper in copy.GetComponentsInChildren<PickupDropper>(true))
            {
                if (dropper == null) continue;
                dropper.numberOfExperience = 0f; // the mod spills the altar's XP itself
                dropper.pickupDropChance = 0f;
            }

            var network = copy.GetComponent<NetworkObject>();
            var prop = copy.GetComponent<BreakableProp>() ?? copy.GetComponentInChildren<BreakableProp>(true);
            if (network == null || prop == null)
            {
                Object.Destroy(copy);
                return null;
            }

            network.Spawn(true);
            if (prop.visual != null) prop.visual.SetActive(false); // the idol is the look
            HealthContainer? healthContainer = container != null ? container : prop.healthContainer;
            if (healthContainer == null)
            {
                network.Despawn(true);
                return null;
            }

            return new AltarTarget(network, healthContainer);
        }
        catch (Exception ex)
        {
            ModLog.Warn($"AltarTarget: could not spawn the altar's hit target: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    public void Remove()
    {
        try
        {
            if (_network != null && _network.IsSpawned) _network.Despawn(true);
        }
        catch (Exception)
        {
            // already gone
        }
    }

    private static GameObject? FindPrefab()
    {
        if (_prefab != null) return _prefab;
        if (_prefabSearched) return null;
        _prefabSearched = true;
        try
        {
            var prefabs = NetworkManager.Singleton?.NetworkConfig?.Prefabs?.m_Prefabs;
            for (var i = 0; prefabs != null && i < prefabs.Count; i++)
            {
                var go = prefabs[i]?.Prefab;
                if (go == null || go.GetComponent<BreakableProp>() == null) continue;
                _prefab = go;
                ModLog.Info($"AltarTarget: the altar is smashed like the game's '{go.name}'.");
                return _prefab;
            }
        }
        catch (Exception ex)
        {
            ModLog.Warn($"AltarTarget: could not read the game's prefabs: {ex.GetType().Name}: {ex.Message}");
        }

        ModLog.Warn("AltarTarget: found no breakable prop in the game's prefabs; the altar can't be smashed and pays out when you stand at it.");
        return null;
    }
}
