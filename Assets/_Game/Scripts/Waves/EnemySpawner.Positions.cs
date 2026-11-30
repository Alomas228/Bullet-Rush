using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public partial class EnemySpawner
{
    // =========================================================
    // SPAWN POSITIONS
    // =========================================================

    // Обычный приём берёт случайный угол по всему кольцу. Приём волны с
    // акцентом «заход с флангов» вместо этого раскладывается вдоль
    // полосы выхода, а полоса меняется от приёма к приёму: волна
    // приходит попеременно с разных сторон, и «переждать» её в одном
    // углу больше нельзя.
    private float GetLaneAngleForSlot(
        int slotInBatch,
        int batchSize)
    {
        if (!currentWaveModifier.Has(WaveModifier.Ambush))
        {
            float approachCenter = waveLaneBaseAngle;

            if (currentWaveApproach == WaveApproach.Surround)
                approachCenter += (currentLaneIndex % 3) * 120f;
            else if (currentWaveApproach == WaveApproach.Flanks)
                approachCenter += (currentLaneIndex % 2) * 180f;

            float approachSpacing = Mathf.Max(minAngularSeparation, 15f);
            float approachOffset =
                (slotInBatch - (batchSize - 1) * 0.5f) * approachSpacing;

            return Mathf.Repeat(approachCenter + approachOffset, 360f);
        }

        int lanes =
            Mathf.Max(ambushLaneCount, 1);

        if (lanes <= 1)
            return -1f;

        float step =
            lanes == 3
                ? ambushLaneStep
                : 360f / lanes;

        int lane =
            PositiveMod(currentLaneIndex, lanes);

        // Стартовое направление выбирается один раз на волну. Если
        // брать случайный базовый угол для каждого приёма, полосы
        // разъезжаются и «заход с флангов» превращается в обычный
        // случайный спавн, то есть в обычную волну.
        float center =
            waveLaneBaseAngle +
            lane * step +
            Random.Range(
                -ambushLaneJitter,
                ambushLaneJitter
            );

        // Враги одного приёма раскладываются линией вдоль полосы.
        // Случайный угол здесь не годится: проверка минимального
        // угла между соседями отбрасывала бы большую часть попыток,
        // и приём вырождался бы в одного-двух мобов за раз.
        //
        // Шаг обязан быть не меньше minAngularSeparation, а не
        // «чуть меньше». Проверка отбрасывает угол, если он ближе
        // этого порога к уже занятому, и повторные попытки берут тот
        // же угол: при шаге меньше порога приём не проходит целиком
        // и не спавнится ни одного врага.
        float spacing =
            Mathf.Max(minAngularSeparation, 12f);

        float offset =
            (slotInBatch - (batchSize - 1) * 0.5f) *
            spacing;

        return Mathf.Repeat(center + offset, 360f);
    }

    private static int PositiveMod(int value, int modulus)
    {
        int result = value % modulus;

        return result < 0
            ? result + modulus
            : result;
    }

    // Кольцо спауна строится вокруг игрока, а не вокруг центра арены:
    // иначе игрок может отойти к стене и стоять там, пока все подходят
    // через всю карту. Чтобы враги при этом не появлялись за стенами,
    // луч от игрока обрезается границами арены: если в выбранном
    // направлении до стены меньше, чем кольцо, радиус подрезается до
    // доступного, а если и его не хватает — направление отбрасывается.
    //
    // Три прохода: сначала нужный сектор, потом более широкий сектор,
    // затем поиск во всех направлениях с увеличенным радиусом.
    // Для волны все точки должны находиться за экраном.
    //
    // preferredAngle >= 0 — предпочтительное направление выхода.
    // Ближняя граница кольца для конкретного типа. Значение не может
    // оказаться выше playerRingMaxDistance: иначе кольцо схлопнется в
    // точку и спавн прижмётся к стене. В этом случае берётся дальняя
    // граница — «максимально издалека», а не «невозможно».
    private float GetMinSpawnDistanceFor(
        EnemyType enemyType)
    {
        float value;

        switch (enemyType)
        {
            case EnemyType.Normal:
                value = normalMinSpawnDistance;
                break;

            case EnemyType.Fast:
                value = fastMinSpawnDistance;
                break;

            case EnemyType.Tank:
                value = tankMinSpawnDistance;
                break;

            case EnemyType.Ranged:
                value = rangedMinSpawnDistance;
                break;

            case EnemyType.Elite:
                value = eliteMinSpawnDistance;
                break;

            case EnemyType.Boss:
                value = bossMinSpawnDistance;
                break;

            case EnemyType.Bomber:
                value = bomberMinSpawnDistance;
                break;

            default:
                value = playerRingMinDistance;
                break;
        }

        float ringMax =
            Mathf.Max(playerRingMaxDistance, playerRingMinDistance);

        return Mathf.Clamp(
            value,
            minPlayerSpawnDistance,
            ringMax
        );
    }

    private float GetMaxSpawnDistanceFor(EnemyType type)
    {
        float min = GetMinSpawnDistanceFor(type);
        float spread = type == EnemyType.Tank ? 5f : 6f;
        return Mathf.Max(min + 1f, Mathf.Min(playerRingMaxDistance, min + spread));
    }

    // Обратная к GetPrefabByType: приём уже выбрал префаб, но
    // дистанция настраивается по типу, а не по ассету.
    private EnemyType GetTypeForPrefab(
        GameObject prefab)
    {
        if (prefab == null)
            return EnemyType.Normal;

        if (prefab == elitePrefab)
            return EnemyType.Elite;

        if (prefab == bossPrefab)
            return EnemyType.Boss;

        if (prefab == bomberPrefab)
            return EnemyType.Bomber;

        if (prefab == fastPrefab)
            return EnemyType.Fast;

        if (prefab == tankPrefab)
            return EnemyType.Tank;

        if (prefab == rangedPrefab)
            return EnemyType.Ranged;

        return EnemyType.Normal;
    }

    private bool TryGetWaveSpawnPosition(
        float preferredAngle,
        out Vector3 spawnPosition)
    {
        return TryGetWaveSpawnPosition(
            preferredAngle,
            playerRingMinDistance,
            out spawnPosition,
            false
        );
    }

    // preferredAngle >= 0 — сначала ищем в заданном секторе.
    private bool TryGetWaveSpawnPosition(
        float preferredAngle,
        float typeMinDistance,
        out Vector3 spawnPosition,
        bool respectBatchAngles = true,
        bool requireOffscreen = true,
        float requestedMaxDistance = 0f,
        bool balancedDirection = false)
    {
        Vector3 ringCenter = GetRingCenter();

        // Ближняя граница — это максимум из общей и типовой: обычные
        // берут playerRingMinDistance, быстрые отталкиваются дальше.
        float ringMin = Mathf.Max(typeMinDistance, minPlayerSpawnDistance);

        float ringMax = Mathf.Max(ringMin + 1f, requestedMaxDistance > 0f ? requestedMaxDistance : playerRingMaxDistance);

        for (int pass = 0; pass < 3; pass++)
        {
            // Fallbacks relax the preferred lane and extend the search radius,
            // never the camera exclusion or the minimum player distance.
            float maxSearchRadius = ringMax + (pass == 2 || (balancedDirection && pass == 1) ? 7f : 0f);

            for (int attempt = 0;
                 attempt < spawnAttempts;
                 attempt++)
            {
                float spread = balancedDirection ? (pass == 0 ? 14f : 22f) : (pass == 0 ? 24f : 85f);
                float angle = preferredAngle >= 0f && pass < 2
                    ? preferredAngle + (attempt == 0 ? 0f : Random.Range(-spread, spread))
                    : Random.Range(0f, 360f);
                angle = Mathf.Repeat(angle, 360f);

                if (respectBatchAngles && pass < 2 && !IsAngleSeparated(angle))
                    continue;

                // Дальняя граница — это ringMax, подрезанная лучом до стены.
                // Без Mathf.Min кольцо растягивалось от ringMin до самой
                // стены, и враги выходили у самого края арены вместо
                // того, чтобы подойти к игроку.
                float maxRadius =
                    Mathf.Min(
                        maxSearchRadius,
                        GetRayLimitInsideArena(ringCenter, angle)
                    );

                // В этом направлении арена не вмещает даже минимальный
                // зазор: брать точку у стены под ногами игрока хуже,
                // чем поискать другое направление.
                if (maxRadius < ringMin)
                    continue;

                // Ближнюю границу больше не уменьшаем у стены.
                float radius = Random.Range(ringMin, maxRadius);

                // Высоту берём у игрока: пол арены приподнят относительно
                // нуля, а коллайдер врага центрирован на его transform.
                // Спавн на y = arenaCenter.y утапливал врага в KillZone.
                Vector3 candidate =
                    ringCenter +
                    new Vector3(
                        Mathf.Cos(angle * Mathf.Deg2Rad) * radius,
                        0f,
                        Mathf.Sin(angle * Mathf.Deg2Rad) * radius
                    );

                candidate.y =
                    IsUsablePlayer(player)
                        ? player.position.y
                        : GetArenaCenter().y;

                // Не выходить за квадратные границы игровой арены
                // (стены на ±50): луч уже обрезан, но после подрезки
                // радиуса точка всё равно прижимается к стене.
                candidate = ClampToArena(candidate);

                // Проверка зазора идёт от настоящего игрока. С ассетом
                // префаба в поле distance считалась от нуля, и гарантия
                // «не ближе minPlayerSpawnDistance» не работала вовсе.
                if (IsUsablePlayer(player) &&
                    FlatDistance(player.position, candidate) <
                    ringMin - 0.01f)
                {
                    continue;
                }

                if (requireOffscreen && IsPositionVisible(candidate))
                    continue;

                if (IsSpawnPositionFree(candidate))
                {
                    if (respectBatchAngles) batchAngles.Add(angle);
                    spawnPosition = candidate;
                    return true;
                }
            }
        }

        spawnPosition = Vector3.zero;
        return false;
    }

    // Центр кольца спауна — позиция игрока. Без пригодной ссылки на
    // игрока (загрузка, отладка) откатываемся на центр арены, чтобы
    // волна не собралась в точке у нуля.
    private Vector3 GetRingCenter()
    {
        if (!IsUsablePlayer(player))
            return GetArenaCenter();

        return new Vector3(
            player.position.x,
            GetArenaCenter().y,
            player.position.z
        );
    }

    // Насколько далеко от точки можно уйти в этом направлении, не
    // выйдя за квадратные стены арены. Возвращает бесконечность,
    // если ограничение выключено.
    private float GetRayLimitInsideArena(
        Vector3 origin,
        float angle)
    {
        if (arenaHalfSize <= 0f)
            return float.MaxValue;

        float limit =
            Mathf.Max(
                arenaHalfSize - arenaWallMargin,
                0f
            );

        float directionX =
            Mathf.Cos(angle * Mathf.Deg2Rad);
        float directionZ =
            Mathf.Sin(angle * Mathf.Deg2Rad);

        float distance = float.MaxValue;

        if (directionX > 0.0001f)
        {
            distance =
                Mathf.Min(
                    distance,
                    (limit - origin.x) / directionX
                );
        }
        else if (directionX < -0.0001f)
        {
            distance =
                Mathf.Min(
                    distance,
                    (-limit - origin.x) / directionX
                );
        }

        if (directionZ > 0.0001f)
        {
            distance =
                Mathf.Min(
                    distance,
                    (limit - origin.z) / directionZ
                );
        }
        else if (directionZ < -0.0001f)
        {
            distance =
                Mathf.Min(
                    distance,
                    (-limit - origin.z) / directionZ
                );
        }

        return distance;
    }

    // Точка с кольца вокруг игрока — для боссов, прислуги и
    // финальной пачки «последнего рубежа».
    //
    // Раньше кольцо бралось вслепую, без единой проверки: игрок,
    // стоящий на той же окружности, получал босса на голову, а
    // финальная пачка выходила вплотную к тем, кого должна была
    // оставить на последние секунды волны. Теперь та же
    // трёхпроходная проверка, что и у обычного приёма: вне экрана
    // и не ближе проёма, затем без экрана, затем с гарантированным
    // зазором.
    public Vector3 GetPlayerRingSpawnPosition()
    {
        // Угол не задан — приём сам раскидывается по кольцу, иначе
        // босс с прислугой вышли бы одной точкой.
        if (TryGetWaveSpawnPosition(-1f, out Vector3 spawnPosition))
            return spawnPosition;

        // Scripted encounters and player revival need a position even if the
        // entire free part of the arena is currently visible.
        if (TryGetWaveSpawnPosition(-1f, playerRingMinDistance, out spawnPosition, false, false))
            return spawnPosition;

        // Арена настолько забита, что свободной точки вне экрана не
        // нашлось. Отдаём ближний край кольца — хоть и близко, но
        // точно не в стене и не под ногами у игрока.
        Vector3 ringCenter = GetRingCenter();

        Vector3 towardCenter = GetArenaCenter() - ringCenter;
        towardCenter.y = 0f;
        if (towardCenter.sqrMagnitude < 0.01f) towardCenter = Vector3.forward;
        float angle = Mathf.Atan2(towardCenter.z, towardCenter.x) * Mathf.Rad2Deg;
        float radius = Mathf.Min(playerRingMaxDistance, GetRayLimitInsideArena(ringCenter, angle));

        Vector3 fallback =
            ringCenter +
            towardCenter.normalized * radius;

        fallback.y = IsUsablePlayer(player) ? player.position.y : ringCenter.y;

        return ClampToArena(fallback);
    }

    private static float FlatDistance(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;

        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    // Враги не должны появляться за пределами игровой арены:
    // точка прижимается к квадратным стенам ±(arenaHalfSize - запас).
    private Vector3 ClampToArena(Vector3 position)
    {
        if (arenaHalfSize <= 0f)
            return position;

        float limit =
            Mathf.Max(
                arenaHalfSize - arenaWallMargin,
                0f
            );

        position.x = Mathf.Clamp(position.x, -limit, limit);
        position.z = Mathf.Clamp(position.z, -limit, limit);

        return position;
    }

    // Углы одного приёма держим на равном удалении, чтобы враги
    // не выходили группой в одну точку, а распределялись по кольцу.
    private bool IsAngleSeparated(float angle)
    {
        if (batchAngles.Count == 0)
            return true;

        for (int i = 0; i < batchAngles.Count; i++)
        {
            float difference =
                Mathf.Repeat(
                    Mathf.Abs(angle - batchAngles[i]),
                    360f
                );

            difference =
                Mathf.Min(
                    difference,
                    360f - difference
                );

            if (difference < minAngularSeparation)
                return false;
        }

        return true;
    }

    // True, если точка попала в видимую область камеры (с запасом).
    // Запас чуть шире экрана, чтобы враг не «вспыхивал» на кромке кадра.
    private bool IsPositionVisible(Vector3 worldPosition)
    {
        if (cachedCamera == null)
            cachedCamera = Camera.main;

        Camera cameraComponent = cachedCamera;

        if (cameraComponent == null)
            return false;

        Vector3 viewport =
            cameraComponent.WorldToViewportPoint(worldPosition);

        if (viewport.z < 0f)
            return false;

        const float margin = 0.06f;

        return
            viewport.x > -margin &&
            viewport.x < 1f + margin &&
            viewport.y > -margin &&
            viewport.y < 1f + margin;
    }

    private bool IsSpawnPositionFree(
        Vector3 position)
    {
        Collider[] colliders =
            StructureQuery.OverlapSphere(
                position,
                minimumSpawnDistance,
                out int colliderCount
            );

        for (int i = 0; i < colliderCount; i++)
        {
            Collider collider = colliders[i];

            if (ColliderKindQuery.GetEnemy(collider) != null)
                return false;

            if (StructureQuery.IsWorldStructure(collider))
                return false;
        }

        // Враги, которые сейчас «материализуются», не имеют коллайдеров,
        // поэтому их позиции отслеживаем списком.
        for (int i = spawnedPositions.Count - 1; i >= 0; i--)
        {
            if (spawnedPositions[i].ExpiresAt <= Time.time)
            {
                spawnedPositions.RemoveAt(i);
                continue;
            }
            if (Vector3.Distance(
                    spawnedPositions[i].Position,
                    position
                ) < minimumSpawnDistance * 2f)
            {
                return false;
            }
        }

        return true;
    }

    private void ReserveSpawnPosition(Vector3 position, float duration)
    {
        spawnedPositions.Add(new SpawnReservation
        {
            Position = position,
            ExpiresAt = Time.time + Mathf.Max(duration, 0.05f) + 0.1f
        });
    }

    private bool TryGetFreePositionAround(
        Vector3 center,
        out Vector3 spawnPosition)
    {
        // Сначала проверяем саму заданную точку.
        if (IsSpawnPositionFree(center))
        {
            spawnPosition = center;
            return true;
        }

        // Если занято — ищем свободное место рядом.
        for (int attempt = 0;
             attempt < spawnAttempts;
             attempt++)
        {
            Vector2 randomOffset =
                Random.insideUnitCircle *
                minimumSpawnDistance * 2f;

            spawnPosition =
                ClampToArena(
                    center +
                    new Vector3(
                        randomOffset.x,
                        0f,
                        randomOffset.y
                    )
                );

            if (IsSpawnPositionFree(spawnPosition))
            {
                return true;
            }
        }

        spawnPosition = Vector3.zero;
        return false;
    }

    private Vector3 GetArenaCenter()
    {
        if (worldGenerator != null)
            return worldGenerator.ArenaCenter;

        return Vector3.zero;
    }

    // Границы квадратной арены для внешних систем. Опасная зона,
    // поставленная за стеной, не опасна, а только тратит событие:
    // такую точку должен уметь отбраковать тот, кто ставит.
    public float ArenaHalfSize =>
        arenaHalfSize;

    public Vector3 ArenaCenter =>
        GetArenaCenter();

    // =========================================================
    // SPAWN-IN EFFECT
    // =========================================================

    private void ApplySpawnInEffect(
        GameObject enemyObject,
        float duration)
    {
        PlayEnemySpawnSound(enemyObject.transform.position);

        if (duration <= 0f)
            return;

        SpawnInEffect effect =
            enemyObject.AddComponent<SpawnInEffect>();

        effect.Initialize(duration);
    }

    private static void PlayEnemySpawnSound(Vector3 position)
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx = AudioManager.Instance.SFXLibrary;

        if (sfx != null)
            AudioManager.Instance.PlaySFXVariationAt(
                sfx.EnemySpawn,
                position,
                priority: SfxPriority.Low
            );
    }

    // =========================================================
    // SINGLE ENEMY SPAWN (Boss / Summons)
    // =========================================================

    public Enemy SpawnEnemyAtPosition(
        EnemyType enemyType,
        Vector3 position,
        float spawnDuration = -1f,
        BossData bossProfile = null)
    {
        if (!HasRoomForEvent(1)) return null;
        GameObject prefab =
            GetPrefabByType(enemyType);

        if (prefab == null)
        {
            Debug.LogWarning(
                $"EnemySpawner: Prefab for {enemyType} is not assigned."
            );

            return null;
        }

        // Заявленная точка прижимается к арене: босс у стены зовёт
        // прислугу, и без зажима часть призыва уходила за стену.
        Vector3 spawnPosition;

        if (!TryGetFreePositionAround(
                ClampToArena(position),
                out spawnPosition))
        {
            Debug.LogWarning(
                $"EnemySpawner: Could not find a free position for {enemyType}."
            );

            return null;
        }

        return SpawnSingle(prefab, spawnPosition, spawnDuration, bossProfile);
    }

    internal Enemy SpawnLiftBoss(Vector3 position, float duration, BossData profile)
    {
        return bossPrefab != null ? SpawnSingle(bossPrefab, position, duration, profile) : null;
    }

    private Enemy SpawnSingle(GameObject prefab, Vector3 position, float spawnDuration, BossData bossProfile)
    {
        GameObject enemyObject = Instantiate(prefab, position, Quaternion.identity);
        float effectDuration =
            spawnDuration >= 0f
                ? spawnDuration
                : spawnInDuration;

        ReserveSpawnPosition(position, effectDuration);
        ApplySpawnInEffect(enemyObject, effectDuration);

        Enemy enemy = enemyObject.GetComponent<Enemy>();

        if (enemy != null)
            enemy.Initialize(
                CurrentWave,
                currentWaveModifier,
                bossProfile
            );

        return enemy;
    }

    // =========================================================
    // MID-WAVE EVENTS (Ambush / Rush)
    // =========================================================

    // Засада: волна уже на игроке и приходит сразу со всех сторон.
    // Отличие от «Рывка» — в дистанции и составе: враги появляются
    // вплотную (игрок уже в бою) и вперемешку, а не одним типом с
    // дальнего фланга. Задача события — заставить отойти, а не
    // выбирать, кого бить первым.
    // Пошаговая версия. Пачка, материализующаяся в один кадр, не
    // читается: игрок не успевает ни уклониться, ни выбрать цель,
    // а урон прилетает сразу из восьми сторон. Шаг в 0.1с при
    // длительности появления 0.35с даёт узнаваемый фронт.
    public void SpawnAmbush(
        int count,
        float minDistance,
        float maxDistance,
        bool allowRanged = true,
        float stagger = 0f)
    {
        if (player == null || count <= 0 || reinforcementRoutine != null)
            return;

        reinforcementRoutine = StartCoroutine(
            TrackAmbush(
                count,
                minDistance,
                maxDistance,
                allowRanged,
                stagger
            )
        );
    }

    private IEnumerator TrackAmbush(int count, float minDistance, float maxDistance, bool allowRanged, float stagger)
    {
        yield return null;
        yield return SpawnAmbushRoutine(count, minDistance, maxDistance, allowRanged, stagger);
        reinforcementRoutine = null;
    }

    private IEnumerator SpawnAmbushRoutine(
        int count,
        float minDistance,
        float maxDistance,
        bool allowRanged,
        float stagger)
    {
        // Кольцо строится до старта, иначе каждый враг брал бы
        // новый случайный старт и половина кольца выходила бы
        // с одного бока.
        float startAngle = Random.Range(0f, 360f);

        for (int i = 0; i < count; i++)
        {
            if (i > 0)
            {
                yield return new WaitForSeconds(Mathf.Max(stagger, spawnStagger));
            }

            // Если за время шага игрок вышел из боя или начался
            // откат — не доспавниваем остаток: кольцо вокруг уже
            // не имеет смысла.
            if (player == null || (GameStateManager.Instance != null &&
                GameStateManager.Instance.CurrentState != GameState.Playing) || !HasRoomForEvent(1))
                yield break;

            float angle =
                Mathf.Repeat(
                    startAngle +
                    (count > 1 ? ((float)i / (count - 1) - 0.5f) * 150f : 0f) +
                    Random.Range(-12f, 12f),
                    360f
                );

            EnemyType type = PickAmbushType(allowRanged);
            GameObject prefab = GetPrefabByType(type);
            if (prefab != null && TryGetWaveSpawnPosition(angle,
                Mathf.Max(minDistance, GetMinSpawnDistanceFor(type)), out Vector3 position,
                false, true, Mathf.Max(maxDistance, GetMaxSpawnDistanceFor(type))))
                SpawnSingle(prefab, position, -1f, null);
        }
    }

    // Смесь внутри засады: быстрые давят, обычные держат кольцо,
    // дальник бьёт с закрытого фланга. Если дальник ещё не открыт
    // по номеру волны, роли просто делятся между двумя типами.
    private EnemyType PickAmbushType(
        bool allowRanged)
    {
        bool canDash = CurrentWave >= 2 && fastPrefab != null;

        bool canShoot =
            allowRanged &&
            CurrentWave >= 3 &&
            rangedPrefab != null;

        if (!canDash)
            return EnemyType.Normal;

        if (canShoot && Random.value < 0.25f)
            return EnemyType.Ranged;

        return Random.value < 0.7f
            ? EnemyType.Fast
            : EnemyType.Normal;
    }

    // Стенда с одного фланга: только быстрые, с самого края арены и
    // из узкой дуги. Отличие от «Засады» — в дистанции и ритме: пачка
    // приходит волнами с одного направления, и игрок успевает занять
    // позицию напротив фланга, а не убегать от кольца.
    // centerAngle >= 0 держит направление между волнами пачки —
    // иначе две волны пришли бы с разных сторон и событие
    // превратилось бы в засаду.
    public void SpawnRushPack(
        int count,
        float arcDegrees,
        int wave,
        float centerAngle = -1f)
    {
        if (player == null || count <= 0)
            return;

        // Стенда идёт с одного фланга и почти всегда быстрая, поэтому
        // ближняя граница берётся типовой: иначе пачка вылезала бы
        // из-под ног на максимальной скорости, ровно тот навал,
        // от которого стенда и должна была отличаться.
        EnemyType type =
            wave >= 2
                ? EnemyType.Fast
                : EnemyType.Normal;

        float ringMin =
            GetMinSpawnDistanceFor(type);
        if (centerAngle < 0f)
            centerAngle = Random.Range(0f, 360f);

        float halfArc =
            Mathf.Clamp(arcDegrees, 10f, 180f) *
            0.5f;

        for (int i = 0; i < count; i++)
        {
            if (!HasRoomForEvent(1)) break;
            float angle =
                centerAngle +
                Random.Range(-halfArc, halfArc);

            // Стенда идёт с одного фланга, поэтому луч обрезается
            // ареной: если у игрока за спиной стена, пачка выходит
            // с доступной стороны. Дальняя граница — ringMax, иначе
            // кольцо растянулось бы до самой стены.
            if (!TryGetWaveSpawnPosition(angle, ringMin, out Vector3 candidate, false, true, GetMaxSpawnDistanceFor(type)))
                continue;

            // Немного разного времени материализации, чтобы пачка
            // выходила «волной», а не одним кадром.
            float materialize =
                Random.Range(
                    spawnInDuration * 0.6f,
                    spawnInDuration * 1.3f
                );

            GameObject prefab = GetPrefabByType(type);
            if (prefab != null) SpawnSingle(prefab, candidate, materialize, null);
        }
    }

    private GameObject GetPrefabByType(
        EnemyType enemyType)
    {
        switch (enemyType)
        {
            case EnemyType.Normal:
                return normalPrefab;

            case EnemyType.Fast:
                return fastPrefab;

            case EnemyType.Tank:
                return tankPrefab;

            case EnemyType.Ranged:
                return rangedPrefab;

            case EnemyType.Elite:
                return elitePrefab;

            case EnemyType.Boss:
                return bossPrefab;

            case EnemyType.Bomber:
                return bomberPrefab;
        }

        return null;
    }

}
