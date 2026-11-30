using System.Collections.Generic;
using UnityEngine;

public static class StructureQuery
{
    private static readonly Dictionary<Collider, WorldStructure> structureCache =
        new Dictionary<Collider, WorldStructure>(256);
    private static readonly List<Collider> expired = new List<Collider>(64);
    private const int TrimInterval = 256;
    private static int newCacheEntries;

    private static Collider[] overlapBuffer = new Collider[16];
    private static RaycastHit[] sphereCastBuffer = new RaycastHit[16];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void ResetStaticState()
    {
        structureCache.Clear();
        expired.Clear();
        newCacheEntries = 0;
        overlapBuffer = new Collider[16];
        sphereCastBuffer = new RaycastHit[16];
    }

    public static bool TryGetWorldStructure(
        Collider collider,
        out WorldStructure structure
    )
    {
        structure = null;

        if (collider == null)
            return false;

        if (structureCache.TryGetValue(collider, out WorldStructure cached))
        {
            structure = cached;
            return cached != null;
        }

        structure = collider.GetComponentInParent<WorldStructure>();
        structureCache[collider] = structure;
        if (++newCacheEntries >= TrimInterval)
        {
            newCacheEntries = 0;
            // Runs with no scene reload create/destroy thousands of colliders.
            // Retain hot lookups, but release every destroyed collider reference.
            expired.Clear();
            foreach (var entry in structureCache)
                if (entry.Key == null) expired.Add(entry.Key);
            foreach (Collider dead in expired) structureCache.Remove(dead);
            expired.Clear();
        }

        return structure != null;
    }

    public static bool IsWorldStructure(Collider collider)
    {
        return TryGetWorldStructure(collider, out _);
    }

    // A leased buffer is required when processing an overlap can cause another
    // overlap through a damage, death or game-state callback. Movement probes
    // can still use the faster shared buffer below.
    public readonly struct OverlapLease : System.IDisposable
    {
        private readonly Collider[] buffer;
        internal OverlapLease(Collider[] buffer) => this.buffer = buffer;
        public void Dispose()
        {
            if (buffer != null) System.Buffers.ArrayPool<Collider>.Shared.Return(buffer, clearArray: true);
        }
    }

    public static OverlapLease RentOverlapSphere(Vector3 position, float radius, out Collider[] hits, out int count)
    {
        var pool = System.Buffers.ArrayPool<Collider>.Shared;
        hits = pool.Rent(16);
        count = Physics.OverlapSphereNonAlloc(position, radius, hits);
        while (count == hits.Length)
        {
            int nextSize = hits.Length * 2;
            pool.Return(hits, clearArray: true);
            hits = pool.Rent(nextSize);
            count = Physics.OverlapSphereNonAlloc(position, radius, hits);
        }
        return new OverlapLease(hits);
    }

    public static bool TrySphereCastStructure(Vector3 origin, float radius, Vector3 direction, float maxDistance, out float nearest)
    {
        nearest = maxDistance;
        int count = Physics.SphereCastNonAlloc(origin, radius, direction, sphereCastBuffer,
            maxDistance, ~0, QueryTriggerInteraction.Ignore);
        while (count == sphereCastBuffer.Length)
        {
            sphereCastBuffer = new RaycastHit[sphereCastBuffer.Length * 2];
            count = Physics.SphereCastNonAlloc(origin, radius, direction, sphereCastBuffer,
                maxDistance, ~0, QueryTriggerInteraction.Ignore);
        }
        bool found = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = sphereCastBuffer[i];
            if (!IsWorldStructure(hit.collider)) continue;
            nearest = Mathf.Min(nearest, hit.distance);
            found = true;
        }
        return found;
    }

    public static Collider[] OverlapSphere(
        Vector3 position,
        float radius,
        out int count
    )
    {
        count = Physics.OverlapSphereNonAlloc(
            position,
            radius,
            overlapBuffer
        );

        while (count == overlapBuffer.Length)
        {
            overlapBuffer = new Collider[overlapBuffer.Length * 2];
            count = Physics.OverlapSphereNonAlloc(
                position,
                radius,
                overlapBuffer
            );
        }

        return overlapBuffer;
    }
}
