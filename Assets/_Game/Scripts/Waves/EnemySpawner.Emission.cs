using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public partial class EnemySpawner
{
    // =========================================================
    // WAVE EMISSION
    // =========================================================

    public void SpawnWave(
        int enemyCount,
        int wave,
        WaveArchetype archetype =
            WaveArchetype.Standard,
        WaveModifier modifier =
            WaveModifier.None,
        WaveApproach approach =
            WaveApproach.Surround)
    {
        StopSpawnQueue();

        CurrentArchetype = archetype;
        currentWaveArchetype = archetype;
        currentWaveModifier = modifier;
        currentWaveApproach = approach;
        currentLaneIndex = 0;
        // City blocks are axis-aligned: directed waves follow the street axes.
        waveLaneBaseAngle = MapMechanicManager.CurrentMechanic == MapMechanic.Urban
            ? Random.Range(0, 4) * 90f : Random.Range(0f, 360f);
        spawnedPositions.Clear();

        IsSpawning = enemyCount > 0;
        spawnQueueCoroutine = StartCoroutine(
            SpawnWaveRoutine(enemyCount, wave, archetype, modifier, approach)
        );
    }

    public void StopSpawnQueue()
    {
        if (reinforcementRoutine != null)
        {
            StopCoroutine(reinforcementRoutine);
            reinforcementRoutine = null;
        }
        if (spawnQueueCoroutine != null)
        {
            StopCoroutine(spawnQueueCoroutine);
            spawnQueueCoroutine = null;
        }

        spawnedPositions.Clear();
        batchAngles.Clear();
        PendingSpawnCount = 0;
        IsSpawning = false;
        timedSpawnDeadline = -1f;
    }

    public void SetManualSpawning(bool active, WaveModifier modifier = WaveModifier.None)
    {
        IsSpawning = active;

        // Ручной спавн (босс и его прислуга) не ведёт очередь:
        // сколько там будет врагов, решает сценарий, а не спавнер.
        if (active)
        {
            timedSpawnDeadline = -1f;
            PendingSpawnCount = 0;
            currentWaveModifier = modifier;
            spawnedPositions.Clear();
        }
    }

    public int MaxAliveEnemies =>
        Mathf.Max(MobileControls.IsTouchDevice
            ? Mathf.Min(maxAliveEnemies, mobileMaxAliveEnemies) : maxAliveEnemies, 1);

    // Also reject asynchronous event reinforcements during the upgrade break.
    public void EndWaveSpawning()
    {
        StopSpawnQueue();
        timedSpawnDeadline = Time.time;
    }

    // События посреди волны идут мимо очереди, поэтому потолок живых
    // врагов сам по себе их не касается: без этой проверки засада
    // поверх полной арены добавляет ещё десяток поверх и так
    // предельной нагрузки, и волна становится нечестной, а не сложной.
    // Опасные зоны живых врагов не добавляют, но накрывают арену
    // вокруг игрока, поэтому для них считается та же величина.
    public bool HasRoomForEvent(int plannedCount)
    {
        return
            (timedSpawnDeadline < 0f || Time.time < timedSpawnDeadline) &&
            Enemy.AliveCount +
            Mathf.Max(plannedCount, 0) <=
            MaxAliveEnemies;
    }

    // The count is a pacing estimate, not a finite queue. Kills make room for
    // the next spawn; a full arena never accumulates a backlog.
    public void SpawnTimedWave(int estimatedCount, int wave, float duration,
        float quietSeconds, WaveArchetype archetype, WaveModifier modifier,
        WaveApproach approach, bool horde)
    {
        StopSpawnQueue();
        CurrentWave = wave;
        CurrentArchetype = currentWaveArchetype = archetype;
        currentWaveModifier = modifier;
        currentWaveApproach = approach;
        currentLaneIndex = 0;
        waveLaneBaseAngle = MapMechanicManager.CurrentMechanic == MapMechanic.Urban
            ? Random.Range(0, 4) * 90f : Random.Range(0f, 360f);
        float activeDuration = Mathf.Max(1f, duration - quietSeconds);
        timedSpawnDeadline = Time.time + activeDuration;
        IsSpawning = true;
        spawnQueueCoroutine = StartCoroutine(TimedWaveRoutine(estimatedCount, wave,
            activeDuration, horde, modifier));
    }

    private IEnumerator TimedWaveRoutine(int estimatedCount, int wave, float duration,
        bool horde, WaveModifier modifier)
    {
        float startedAt = Time.time;
        float nextSpawnAt = startedAt;
        const float spawnRateMultiplier = 2.25f;
        float baseRate = Mathf.Clamp(estimatedCount / duration * 1.45f, 1.2f, 4.0f) * spawnRateMultiplier;
        if (horde) baseRate *= 1.45f;
        int opening = Mathf.Max(firstBatchSize + 3, 6);

        while (Time.time < timedSpawnDeadline)
        {
            if (Time.timeScale <= 0f || Time.time < nextSpawnAt || !HasRoomForEvent(1))
            {
                yield return null;
                continue;
            }

            batchAngles.Clear();
            // Alternate opposite directions and fill diagonal gaps before
            // repeating the ring. The regular wave never favors a single lane.
            int sector = currentLaneIndex % 8;
            int direction = (sector & 1) * 4 + (sector & 2) + ((sector & 4) >> 2);
            float angle = waveLaneBaseAngle + direction * 45f;
            bool spawned = SpawnEnemy(wave, preferredAngle: Mathf.Repeat(angle, 360f),
                balancedDirection: true);
            currentLaneIndex++;
            if (spawned)
            {
                float progress = Mathf.Clamp01((Time.time - startedAt) / duration);
                float rate = baseRate * Mathf.Lerp(0.95f, 1.75f, progress);
                if (modifier.Has(WaveModifier.LastStand) && progress > 0.72f)
                    rate *= 1.2f;
                nextSpawnAt = Time.time + (opening-- > 0
                    ? Mathf.Max(0.12f, spawnStagger) / spawnRateMultiplier : 1f / Mathf.Max(rate, 0.1f));
            }
            else
                nextSpawnAt = Time.time + Mathf.Max(spawnRetryInterval, 0.1f);
            yield return null;
        }

        // Keep the deadline in force for event spawns until the wave ends.
        IsSpawning = false;
        spawnQueueCoroutine = null;
    }

    // Волна не вываливается за один кадр, а «вытекает» приёмами:
    // щуп → регулярные порции → паузы. Так у игрока есть время
    // среагировать на каждый выход, а не паника от 20 врагов разом.
    // Архетип правит и размером порций, и частотой приёмов,
    // модификатор — темпом и порядком появления врагов.
    private IEnumerator SpawnWaveRoutine(
        int enemyCount,
        int wave,
        WaveArchetype archetype,
        WaveModifier modifier,
        WaveApproach approach)
    {
        int remaining = Mathf.Max(enemyCount, 0);
        bool firstBatch = true;

        currentWaveArchetype = archetype;
        currentWaveModifier = modifier;
        currentWaveApproach = approach;

        // Давление волны растёт с её номером: порции крупнее,
        // паузы между ними короче. Скорость роста настраивается
        // делителем — чем он меньше, тем раньше волны «жарят».
        int batchSizeGrowth =
            Mathf.FloorToInt(
                Mathf.Max(wave - 1, 0) /
                Mathf.Max(batchSizeGrowthDivisor, 1f)
            );

        int effectiveBatchSize =
            Mathf.RoundToInt(
                Mathf.Max(spawnBatchSize, 1) *
                GetBatchSizeMultiplier(archetype)
            ) +
            batchSizeGrowth;

        effectiveBatchSize =
            Mathf.Clamp(
                effectiveBatchSize,
                1,
                Mathf.Max(maxScaledBatchSize, spawnBatchSize, 1)
            );

        float effectiveInterval =
            spawnBatchInterval *
            GetIntervalMultiplier(archetype) *
            Mathf.Pow(
                spawnIntervalDecay,
                Mathf.Max(wave - 1, 0)
            );

        effectiveInterval =
            Mathf.Max(
                effectiveInterval,
                minSpawnInterval *
                GetIntervalMultiplier(archetype)
            );

        int openingBatch = Mathf.Clamp(firstBatchSize, 1, effectiveBatchSize);
        float effectiveStagger = Mathf.Max(spawnStagger, 0.1f);

        int lastStandCount =
            GetLastStandCount(modifier, wave);

        int elitePending =
            GetEliteCountForWave(modifier, wave);

        int lastStandPending = lastStandCount;

        PendingSpawnCount = remaining + elitePending + lastStandPending;

        float elapsed = 0f;

        while (remaining > 0)
        {
            yield return WaitForFieldRoom();

            if (ShouldRevealElites(
                    modifier,
                    elitePending,
                    elapsed,
                    remaining,
                    enemyCount))
            {
                int eliteCount = elitePending;
                elitePending = 0;

                yield return SpawnEliteWave(wave, eliteCount, effectiveStagger);

                yield return new WaitForSeconds(
                    effectiveInterval
                );

                elapsed += effectiveInterval;
            }

            int batchSize = firstBatch
                ? Mathf.Min(openingBatch, remaining)
                : Mathf.Min(effectiveBatchSize, remaining);
            firstBatch = false;

            // С заходом с фланга приём не раздувается: широкая пачка
            // перестаёт читаться как один фронт и просто
            // разбрасывается по кольцу. Узкий приём зато и сменяет
            // направление чаще — волна обходит игрока сторонами.
            if (modifier.Has(WaveModifier.Ambush))
            {
                batchSize = Mathf.Min(
                    batchSize,
                    Mathf.Max(ambushLaneCount, 1) * 2
                );
            }

            batchAngles.Clear();

            // Avoid an oversized opening batch spilling over the population cap.
            batchSize = Mathf.Min(batchSize, Mathf.Max(1, MaxAliveEnemies - Enemy.AliveCount));

            for (int i = 0; i < batchSize; i++)
            {
                yield return SpawnQueuedEnemy(
                    wave,
                    null,
                    GetLaneAngleForSlot(i, batchSize)
                );

                remaining--;
                PendingSpawnCount--;

                if (remaining <= 0)
                    break;

                if (effectiveStagger > 0f)
                {
                    elapsed += effectiveStagger;
                    yield return new WaitForSeconds(effectiveStagger);
                }
            }

            // Смена «направления выхода» — только между приёмами,
            // иначе приём расползётся по кольцу и перестанет читаться
            // как одна волна с одного фланга.
            currentLaneIndex++;

            if (remaining > 0 && effectiveInterval > 0f)
            {
                float delay = effectiveInterval;
                elapsed += delay;
                yield return new WaitForSeconds(delay);
            }
        }

        // Охота не должна закончиться, пока элита ещё не вышла:
        // иначе игрок убьёт обычных, увидит «конец волны» и получит
        // элиту в следующей — уже без нужды идти к ней.
        if (elitePending > 0)
        {
            yield return WaitForEliteRevealWindow(elapsed);

            yield return SpawnEliteWave(wave, elitePending, effectiveStagger);
            elitePending = 0;
        }

        // Финальная пачка идёт строго внутри очереди спавна. Если
        // выпустить её отдельным сценарием, IsSpawning уже снялся бы,
        // волна объявилась бы законченной, и игрок увидел бы врагов,
        // которых бой уже не ждёт.
        if (lastStandPending > 0)
        {
            if (lastStandDelay > 0f)
                yield return new WaitForSeconds(lastStandDelay);

            yield return WaitForFieldRoom();

            yield return SpawnLastStand(wave, lastStandPending, effectiveStagger);

            lastStandPending = 0;
        }

        spawnQueueCoroutine = null;
        IsSpawning = false;
    }

    // A full arena pauses the queue. Spawned enemies are never removed to make room.
    private IEnumerator WaitForFieldRoom()
    {
        while (!HasRoomForEvent(1))
            yield return null;
    }

    private IEnumerator SpawnQueuedEnemy(int wave, GameObject forcedPrefab, float preferredAngle = -1f)
    {
        GameObject prefab = forcedPrefab != null ? forcedPrefab : GetEnemyPrefabForWave(wave);
        if (prefab == null)
        {
            Debug.LogError($"EnemySpawner: No available enemy prefab for wave {wave}.");
            yield break;
        }

        // The slot is consumed only after a successful spawn. A blocked
        // direction or a crowded arena is retried, not counted as a kill.
        while (true)
        {
            yield return WaitForFieldRoom();
            if (SpawnEnemy(wave, prefab, preferredAngle)) yield break;
            yield return new WaitForSeconds(Mathf.Max(spawnRetryInterval, 0.1f));
        }
    }

    // =========================================================
    // ELITE REVEAL (HUNT)
    // =========================================================

    private int GetEliteCountForWave(
        WaveModifier modifier,
        int wave)
    {
        // Без акцента «охота на элиту» обычная «Вылазка» оставляет
        // элиту в общей взвешенной смеси — там она часть фона, а не
        // цель. Охота делает её отдельной задачей.
        bool huntActive =
            modifier.Has(WaveModifier.EliteHunt);

        if (!huntActive)
            return 0;

        if (elitePrefab == null || wave < 7)
            return 0;

        int extra =
            Mathf.Max(wave - 7, 0) /
            Mathf.Max(eliteCountPerWaves, 1);

        return Mathf.Clamp(
            baseEliteCount + extra,
            1,
            Mathf.Max(maxEliteCount, 1)
        );
    }

    // Элита выходит не сразу: сначала игрок съедает обычных врагов,
    // привыкает к темпу волны, и только потом получает цель, которую
    // надо найти и решить, когда подходить.
    private bool ShouldRevealElites(
        WaveModifier modifier,
        int elitePending,
        float elapsed,
        int remaining,
        int total)
    {
        if (elitePending <= 0)
            return false;

        if (elapsed < eliteRevealMinDelay)
            return false;

        int totalForFraction =
            Mathf.Max(total, 1);

        float released =
            1f -
            (remaining / (float)totalForFraction);

        return released >= eliteRevealFraction;
    }

    private IEnumerator WaitForEliteRevealWindow(float elapsed)
    {
        // Даже на короткой волне элита не должна выскакивать в тот же
        // кадр, что и последний обычный враг: нужен хоть минимальный
        // шанс её заметить.
        float missing =
            eliteRevealMinDelay -
            elapsed;

        if (missing > 0f)
            yield return new WaitForSeconds(missing);
    }

    // Элиты выходят одной группой, но через обычный поиск свободной
    // точки у края арены — поэтому не слипаются в одну точку и
    // появляются с тем же «материализованием», что и остальные враги.
    private IEnumerator SpawnEliteWave(
        int wave,
        int count,
        float stagger)
    {
        batchAngles.Clear();

        for (int i = 0; i < count; i++)
        {
            yield return SpawnQueuedEnemy(wave, elitePrefab);
            PendingSpawnCount--;
            if (i + 1 < count) yield return new WaitForSeconds(stagger);
        }
    }

    // =========================================================
    // LAST STAND
    // =========================================================

    private int GetLastStandCount(
        WaveModifier modifier,
        int wave)
    {
        if (!modifier.Has(WaveModifier.LastStand))
            return 0;

        // Финальная пачка — только когда в игре уже появились типы,
        // из которых есть что выбрать. Иначе она была бы шайкой
        // обычных врагов без следа.
        if (wave < 4 || tankPrefab == null && rangedPrefab == null)
            return 0;

        int extra =
            Mathf.Max(wave - 4, 0) /
            Mathf.Max(lastStandCountPerWaves, 1);

        return Mathf.Clamp(
            lastStandBaseCount + extra,
            1,
            Mathf.Max(lastStandMaxCount, 1)
        );
    }

    // Пачка из сильных типов: танк, дальник и обычный. Роль не в том,
    // чтобы «страшнее», а в том, чтобы игрок последние секунды волны
    // решал, кого бить первым.
    private IEnumerator SpawnLastStand(
        int wave,
        int count,
        float stagger)
    {
        batchAngles.Clear();

        for (int i = 0; i < count; i++)
        {
            yield return SpawnQueuedEnemy(wave, GetPrefabByType(PickLastStandType(wave)));
            PendingSpawnCount--;
            if (i + 1 < count) yield return new WaitForSeconds(stagger);
        }
    }

    private EnemyType PickLastStandType(int wave)
    {
        int totalWeight = 0;

        if (normalPrefab != null)
            totalWeight += 2;

        if (wave >= 4 && tankPrefab != null)
            totalWeight += 3;

        if (wave >= 3 && rangedPrefab != null)
            totalWeight += 3;

        if (totalWeight <= 0)
            return EnemyType.Normal;

        int roll = Random.Range(0, totalWeight);

        if (normalPrefab != null)
        {
            roll -= 2;
            if (roll < 0)
                return EnemyType.Normal;
        }

        if (wave >= 4 && tankPrefab != null)
        {
            roll -= 3;
            if (roll < 0)
                return EnemyType.Tank;
        }

        return EnemyType.Ranged;
    }

    private float GetBatchSizeMultiplier(
        WaveArchetype archetype)
    {
        switch (archetype)
        {
            case WaveArchetype.Swarm:
                return Mathf.Max(swarmBatchSizeMultiplier, 0.1f);

            case WaveArchetype.Siege:
                return Mathf.Max(siegeBatchSizeMultiplier, 0.1f);

            case WaveArchetype.Hunt:
                return Mathf.Max(huntBatchSizeMultiplier, 0.1f);

            default:
                return 1f;
        }
    }

    private float GetIntervalMultiplier(
        WaveArchetype archetype)
    {
        switch (archetype)
        {
            case WaveArchetype.Swarm:
                return Mathf.Max(swarmIntervalMultiplier, 0.1f);

            case WaveArchetype.Siege:
                return Mathf.Max(siegeIntervalMultiplier, 0.1f);

            case WaveArchetype.Hunt:
                return Mathf.Max(huntIntervalMultiplier, 0.1f);

            default:
                return 1f;
        }
    }

    private bool SpawnEnemy(
        int wave,
        GameObject forcedPrefab = null,
        float preferredAngle = -1f,
        bool balancedDirection = false)
    {
        ResolvePlayer();
        if (!IsUsablePlayer(player) || !HasRoomForEvent(1)) return false;

        GameObject prefab =
            forcedPrefab != null
                ? forcedPrefab
                : GetEnemyPrefabForWave(wave);

        if (prefab == null)
        {
            Debug.LogWarning(
                $"EnemySpawner: No enemy prefab available for wave {wave}."
            );

            return false;
        }

        EnemyType type = GetTypeForPrefab(prefab);
        if (!TryGetWaveSpawnPosition(
                preferredAngle,
                GetMinSpawnDistanceFor(type),
                out Vector3 spawnPosition, true, true, GetMaxSpawnDistanceFor(type),
                balancedDirection))
        {
            return false;
        }

        GameObject enemyObject =
            Instantiate(
                prefab,
                spawnPosition,
                Quaternion.identity
            );

        ReserveSpawnPosition(spawnPosition, spawnInDuration);

        ApplySpawnInEffect(enemyObject, spawnInDuration);

        Enemy enemy = enemyObject.GetComponent<Enemy>();

        if (enemy != null)
            enemy.Initialize(wave, currentWaveModifier);
        return true;
    }

}
