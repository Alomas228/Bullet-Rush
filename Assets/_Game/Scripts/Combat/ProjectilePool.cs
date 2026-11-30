using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Shared per-prefab pool for gameplay projectiles.</summary>
internal sealed class ProjectilePool<T> where T : Component
{
    private const int MaxRetainedPerPrefab = 96;
    private readonly Dictionary<EntityId, Queue<T>> pools = new();
    private readonly Func<T, EntityId?> getKey;
    private readonly Action<T, EntityId> setKey;

    public ProjectilePool(Func<T, EntityId?> getKey, Action<T, EntityId> setKey)
    {
        this.getKey = getKey;
        this.setKey = setKey;
    }

    public T Spawn(GameObject prefab, Vector3 position, Quaternion rotation)
    {
        if (prefab == null) return null;
        EntityId key = prefab.GetEntityId();
        if (!pools.TryGetValue(key, out Queue<T> queue))
            pools[key] = queue = new Queue<T>();

        while (queue.Count > 0)
        {
            T item = queue.Dequeue();
            if (item == null || item.gameObject.activeSelf) continue;
            item.transform.SetParent(null);
            item.transform.SetPositionAndRotation(position, rotation);
            item.gameObject.SetActive(true);
            return item;
        }

        GameObject instance = UnityEngine.Object.Instantiate(prefab, position, rotation);
        if (!instance.TryGetComponent(out T projectile))
        {
            UnityEngine.Object.Destroy(instance);
            return null;
        }
        setKey(projectile, key);
        if (!instance.activeSelf) instance.SetActive(true);
        return projectile;
    }

    public void Despawn(T item)
    {
        if (item == null || !item.gameObject.activeSelf) return;
        item.gameObject.SetActive(false);
        EntityId? key = getKey(item);
        if (key.HasValue && pools.TryGetValue(key.Value, out Queue<T> queue) && queue.Count < MaxRetainedPerPrefab)
            queue.Enqueue(item);
        else
            UnityEngine.Object.Destroy(item.gameObject);
    }

    public void Reset() => pools.Clear();
}
