using UnityEngine;

public static class EnemyProjectilePool
{
    private static readonly ProjectilePool<EnemyProjectile> pool = new(item => item.PoolKey, (item, key) => item.PoolKey = key);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => pool.Reset();

    public static EnemyProjectile Spawn(GameObject prefab, Vector3 position, Quaternion rotation) => pool.Spawn(prefab, position, rotation);

    public static void Despawn(EnemyProjectile projectile) => pool.Despawn(projectile);
}
