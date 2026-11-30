using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public partial class EnemySpawner
{
    // =========================================================
    // WAVE COMPOSITION
    // =========================================================

    private GameObject GetEnemyPrefabForWave(
        int wave)
    {
        GameObject prefab = RollEnemyPrefabForWave(wave);
        if (normalPrefab == null) return prefab;

        // Apply to all random composition paths, including map and run biases.
        if (prefab == tankPrefab && tankPrefab != null &&
            (Enemy.CountAliveOfType(EnemyType.Tank) >= maxWaveTanks || Random.value < 0.65f))
            return normalPrefab;
        if (prefab == rangedPrefab && rangedPrefab != null &&
            (Enemy.CountAliveOfType(EnemyType.Ranged) >= maxWaveRanged || Random.value < 0.20f))
            return normalPrefab;
        return prefab;
    }

    private GameObject RollEnemyPrefabForWave(int wave)
    {
        // Тема забега подмешивает свой тип поверх любой волны —
        // это фон всего забега, а не акцент одной волны.
        if (TryGetRunBiasPrefab(wave, out GameObject runBiased))
            return runBiased;

        // Механика карты — второй, более слабый уклон поверх темы забега.
        if (TryGetMapBiasPrefab(wave, out GameObject mapBiased))
            return mapBiased;

        // Модификатор не добавляет новых типов — он перекачивает
        // часть существующих ролей в конкретный тип. Поэтому волна
        // выглядит и ощущается иначе, а пул врагов остаётся прежним.
        if (TryGetModifierPrefab(wave, out GameObject forced))
            return forced;

        if (TryGetApproachPrefab(wave, out GameObject approachPrefab))
            return approachPrefab;

        switch (currentWaveArchetype)
        {
            case WaveArchetype.Swarm:
                return GetSwarmPrefabForWave(wave);

            case WaveArchetype.Siege:
                return GetSiegePrefabForWave(wave);

            case WaveArchetype.Hunt:
                return GetHuntPrefabForWave(wave);

            default:
                return GetStandardPrefabForWave(wave);
        }
    }

    private bool TryGetApproachPrefab(
        int wave,
        out GameObject prefab)
    {
        prefab = null;

        if (currentWaveApproach == WaveApproach.Front &&
            wave >= 3 &&
            rangedPrefab != null &&
            Random.value < 0.32f)
        {
            prefab = rangedPrefab;
            return true;
        }

        if (currentWaveApproach == WaveApproach.Flanks &&
            wave >= 2 &&
            fastPrefab != null &&
            Random.value < 0.32f)
        {
            prefab = fastPrefab;
            return true;
        }

        return false;
    }

    // Акцент волны решает, кого выбить из роли. Шансы небольшие:
    // модификатор должен менять характер волны, а не превращать её
    // в «восемьдесят процентов дальников».
    private bool TryGetModifierPrefab(
        int wave,
        out GameObject prefab)
    {
        prefab = null;

        if (currentWaveModifier.Has(WaveModifier.FastAssault) &&
            wave >= 2 &&
            fastPrefab != null &&
            Random.value < fastAssaultWeight)
        {
            prefab = fastPrefab;
            return true;
        }

        if (currentWaveModifier.Has(WaveModifier.RangedAssault) &&
            wave >= 3 &&
            rangedPrefab != null &&
            Random.value < rangedAssaultWeight)
        {
            prefab = rangedPrefab;
            return true;
        }

        if (currentWaveModifier.Has(WaveModifier.Ambush) &&
            wave >= 2 &&
            fastPrefab != null &&
            Random.value < ambushFastWeight)
        {
            prefab = fastPrefab;
            return true;
        }

        if (currentWaveModifier.Has(WaveModifier.DangerZone) &&
            wave >= 3 &&
            rangedPrefab != null &&
            Random.value < dangerZoneRangedWeight)
        {
            prefab = rangedPrefab;
            return true;
        }

        return false;
    }

    // Тема забега перекачивает часть врагов в свой тип на всей
    // длине забега. Шанс небольшой: тема должна окрашивать состав,
    // а не превращать каждую волну в один тип.
    private bool TryGetRunBiasPrefab(
        int wave,
        out GameObject prefab)
    {
        prefab = null;

        RunSpawnBias bias = RunModifierManager.SpawnBiasType;

        var journey = GameplayJourney.Instance;
        if (journey != null && wave > 50 && wave <= journey.EndlessThrough && Random.value < 0.3f)
        {
            prefab = GetPrefabByType(journey.EndlessBias == RunSpawnBias.Fast ? EnemyType.Fast :
                journey.EndlessBias == RunSpawnBias.Tank ? EnemyType.Tank : EnemyType.Ranged);
            if (prefab != null) return true;
        }

        if (bias == RunSpawnBias.None)
            return false;

        float chance = RunModifierManager.SpawnBiasProbability;

        if (chance <= 0f || Random.value >= chance)
            return false;

        switch (bias)
        {
            case RunSpawnBias.Fast:
                if (wave >= 2 && fastPrefab != null)
                {
                    prefab = fastPrefab;
                    return true;
                }
                break;

            case RunSpawnBias.Ranged:
                if (wave >= 3 && rangedPrefab != null)
                {
                    prefab = rangedPrefab;
                    return true;
                }
                break;

            case RunSpawnBias.Tank:
                if (wave >= 4 && tankPrefab != null)
                {
                    prefab = tankPrefab;
                    return true;
                }
                break;
        }

        return false;
    }

    // Механика карты перекачивает часть врагов в свой тип: город —
    // засады дальников, открытая местность — прострелы, горы — танки.
    // Шанс ниже, чем у темы забега: локация окрашивает состав, а не
    // заменяет его.
    private bool TryGetMapBiasPrefab(
        int wave,
        out GameObject prefab)
    {
        prefab = null;

        RunSpawnBias bias = MapMechanicManager.SpawnBiasType;

        if (bias == RunSpawnBias.None)
            return false;

        float chance = MapMechanicManager.SpawnBiasProbability;

        if (chance <= 0f || Random.value >= chance)
            return false;

        switch (bias)
        {
            case RunSpawnBias.Fast:
                if (wave >= 2 && fastPrefab != null)
                {
                    prefab = fastPrefab;
                    return true;
                }
                break;

            case RunSpawnBias.Ranged:
                if (wave >= 3 && rangedPrefab != null)
                {
                    prefab = rangedPrefab;
                    return true;
                }
                break;

            case RunSpawnBias.Tank:
                if (wave >= 4 && tankPrefab != null)
                {
                    prefab = tankPrefab;
                    return true;
                }
                break;
        }

        return false;
    }

    // Сбалансированная смесь всех типов.
    private GameObject GetStandardPrefabForWave(
        int wave)
    {
        int totalWeight = 0;

        if (normalPrefab != null)
            totalWeight += 10;

        if (wave >= 2 && fastPrefab != null)
            totalWeight += 3;

        if (wave >= 3 && rangedPrefab != null)
            totalWeight += 2;

        if (wave >= 4 && tankPrefab != null)
            totalWeight += 1;

        if (wave >= 5 && bomberPrefab != null)
            totalWeight += 2;

        if (wave >= 7 && elitePrefab != null)
            totalWeight += 1 + Mathf.FloorToInt((wave - 7) / 12f);

        if (totalWeight <= 0)
            return null;

        int roll = Random.Range(0, totalWeight);

        if (normalPrefab != null)
        {
            roll -= 10;
            if (roll < 0)
                return normalPrefab;
        }

        if (wave >= 2 && fastPrefab != null)
        {
            roll -= 3;
            if (roll < 0)
                return fastPrefab;
        }

        if (wave >= 3 && rangedPrefab != null)
        {
            roll -= 2;
            if (roll < 0)
                return rangedPrefab;
        }

        if (wave >= 4 && tankPrefab != null)
        {
            roll -= 1;
            if (roll < 0)
                return tankPrefab;
        }

        if (wave >= 5 && bomberPrefab != null)
        {
            roll -= 2;
            if (roll < 0)
                return bomberPrefab;
        }

        if (wave >= 7 && elitePrefab != null)
            return elitePrefab;

        return null;
    }

    // «Рой»: давление быстрых бегунов.
    private GameObject GetSwarmPrefabForWave(
        int wave)
    {
        int totalWeight = 0;

        if (normalPrefab != null)
            totalWeight += 4;

        if (wave >= 2 && fastPrefab != null)
            totalWeight += 9;

        if (wave >= 4 && rangedPrefab != null)
            totalWeight += 1;

        if (wave >= 5 && bomberPrefab != null)
            totalWeight += 1;

        if (wave >= 8 && elitePrefab != null)
            totalWeight += 1 + Mathf.FloorToInt((wave - 8) / 8f);

        if (totalWeight <= 0)
            return null;

        int roll = Random.Range(0, totalWeight);

        if (normalPrefab != null)
        {
            roll -= 4;
            if (roll < 0)
                return normalPrefab;
        }

        if (wave >= 2 && fastPrefab != null)
        {
            roll -= 9;
            if (roll < 0)
                return fastPrefab;
        }

        if (wave >= 4 && rangedPrefab != null)
        {
            roll -= 1;
            if (roll < 0)
                return rangedPrefab;
        }

        if (wave >= 5 && bomberPrefab != null)
        {
            roll -= 1;
            if (roll < 0)
                return bomberPrefab;
        }

        if (wave >= 8 && elitePrefab != null)
            return elitePrefab;

        return null;
    }

    // «Осада»: тяжёлые впереди, дальники стреляют из-за блоков.
    private GameObject GetSiegePrefabForWave(
        int wave)
    {
        int totalWeight = 0;

        if (normalPrefab != null)
            totalWeight += 4;

        if (wave >= 2 && fastPrefab != null)
            totalWeight += 1;

        if (wave >= 3 && rangedPrefab != null)
            totalWeight += 6;

        if (wave >= 4 && tankPrefab != null)
            totalWeight += 3;

        if (wave >= 5 && bomberPrefab != null)
            totalWeight += 2;

        if (wave >= 9 && elitePrefab != null)
            totalWeight += 1;

        if (totalWeight <= 0)
            return null;

        int roll = Random.Range(0, totalWeight);

        if (normalPrefab != null)
        {
            roll -= 4;
            if (roll < 0)
                return normalPrefab;
        }

        if (wave >= 2 && fastPrefab != null)
        {
            roll -= 1;
            if (roll < 0)
                return fastPrefab;
        }

        if (wave >= 3 && rangedPrefab != null)
        {
            roll -= 6;
            if (roll < 0)
                return rangedPrefab;
        }

        if (wave >= 4 && tankPrefab != null)
        {
            roll -= 3;
            if (roll < 0)
                return tankPrefab;
        }

        if (wave >= 5 && bomberPrefab != null)
        {
            roll -= 2;
            if (roll < 0)
                return bomberPrefab;
        }

        if (wave >= 9 && elitePrefab != null)
            return elitePrefab;

        return null;
    }

    // «Вылазка»: элита впереди под прикрытием обычных.
    // При акценте «охота на элиту» элита выводится отдельной
    // задачей, поэтому из общей смеси она убирается — иначе охоту
    // портит случайная элита в общей толпе, и цель теряется.
    private GameObject GetHuntPrefabForWave(
        int wave)
    {
        bool huntActive =
            currentWaveModifier.Has(WaveModifier.EliteHunt);

        int totalWeight = 0;

        if (normalPrefab != null)
            totalWeight += 6;

        if (wave >= 2 && fastPrefab != null)
            totalWeight += 2;

        if (wave >= 3 && rangedPrefab != null)
            totalWeight += 2;

        if (wave >= 4 && tankPrefab != null)
            totalWeight += 1;

        if (wave >= 5 && bomberPrefab != null)
            totalWeight += 2;

        if (!huntActive && wave >= 7 && elitePrefab != null)
            totalWeight += 2;

        if (totalWeight <= 0)
            return null;

        int roll = Random.Range(0, totalWeight);

        if (normalPrefab != null)
        {
            roll -= 6;
            if (roll < 0)
                return normalPrefab;
        }

        if (wave >= 2 && fastPrefab != null)
        {
            roll -= 2;
            if (roll < 0)
                return fastPrefab;
        }

        if (wave >= 3 && rangedPrefab != null)
        {
            roll -= 2;
            if (roll < 0)
                return rangedPrefab;
        }

        if (wave >= 4 && tankPrefab != null)
        {
            roll -= 1;
            if (roll < 0)
                return tankPrefab;
        }

        if (wave >= 5 && bomberPrefab != null)
        {
            roll -= 2;
            if (roll < 0)
                return bomberPrefab;
        }

        if (!huntActive && wave >= 7 && elitePrefab != null)
            return elitePrefab;

        return normalPrefab;
    }
}
