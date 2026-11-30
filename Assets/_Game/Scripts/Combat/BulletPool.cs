using UnityEngine;

public static class BulletPool
{
    private static readonly ProjectilePool<Bullet> pool = new(item => item.PoolKey, (item, key) => item.PoolKey = key);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => pool.Reset();

    public static Bullet Spawn(GameObject prefab, Vector3 position, Quaternion rotation) => pool.Spawn(prefab, position, rotation);

    public static void Despawn(Bullet bullet) => pool.Despawn(bullet);
}
