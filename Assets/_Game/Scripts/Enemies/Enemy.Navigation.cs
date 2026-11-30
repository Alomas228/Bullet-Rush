using UnityEngine;
using System.Collections.Generic;

public partial class Enemy
{
    // =========================================================
    // MOVEMENT
    // =========================================================

    private void MoveTowardsPlayer()
    {
        if (player == null)
            return;

        Vector3 desired =
            player.position - transform.position;

        desired.y = 0f;

        if (desired.sqrMagnitude <= 0.01f)
            return;

        // Полная дистанция нужна только быстрым врагам для проверки
        // рывка — обычные не платят за лишний sqrt каждый кадр.
        float distanceToPlayer =
            cachedEnemyType == EnemyType.Fast
                ? Mathf.Sqrt(desired.sqrMagnitude)
                : 0f;

        // Перехват меняет только точку, куда бьёт рывок: он
        // целится туда, куда игрок доедет, а не туда, где стоит.
        Vector3 facing = desired;

        if (distanceToPlayer > 0f)
            facing = GetInterceptDirection(desired, distanceToPlayer);
        else
            facing.Normalize();

        TryStartDash(facing, distanceToPlayer);

        if (isDashing)
        {
            ApplyDash();
            return;
        }

        ApplyFlank(ref facing);

        MoveInDirection(facing, 1f);
    }

    // Единственное место, где моб реально двигается по своей
    // воле. Кэш направления и таймеры разрешения пересечений — те
    // же, что были раньше, просто вынесены сюда, потому что теперь
    // по направлению идут все роли, а не только преследование.
    private void MoveInDirection(
        Vector3 direction,
        float speedScale)
    {
        if (direction.sqrMagnitude <= 0.0001f)
            return;

        float speed =
            (enemyData != null
                ? enemyData.MoveSpeed
                : 2f) *
            moveSpeedMultiplier *
            speedScale *
            runSpeedMultiplier *
            CommandSpeedScale *
            ArenaSlowScale *
            knockbackSpeedScale;

        Vector3 moveDirection;

        if (!hasCachedMoveDirection || navigationTimer <= 0f)
        {
            moveDirection = AvoidObstacles(direction);
            cachedMoveDirection = moveDirection;
            hasCachedMoveDirection = true;
            navigationTimer = Mathf.Max(navigationUpdateInterval, 0.01f);
        }
        else
        {
            moveDirection = cachedMoveDirection;
        }

        transform.position +=
            moveDirection *
            speed *
            Time.deltaTime;

        if (structureResolveTimer <= 0f)
        {
            ResolveStructureOverlap();
            structureResolveTimer = Mathf.Max(structureResolveInterval, 0.02f);
        }

        RotateTowards(moveDirection);
    }

    // Подход не в лоб, а с небольшим уходом в сторону. Без этого
    // толпа слипается в одну линию и выглядит одним мобом: игрок
    // видит одну цель вместо нескольких. Угол и сторона выбираются
    // раз в flankRetargetInterval, иначе моб дёргается на месте.
    private void ApplyFlank(ref Vector3 direction)
    {
        if (flankAngle <= 0.5f)
            return;

        if (flankTimer <= 0f)
        {
            flankTimer = flankRetargetInterval;

            flankSide = Random.value < 0.5f ? -1 : 1;

            flankAmount = Random.Range(0.4f, 1f);

            // Смена стороны обязана сбросить кэш иначе до него ещё
            // доедут старым курсом.
            hasCachedMoveDirection = false;
        }

        Vector3 lateral = GetLateral(direction, flankSide);

        // Slerp между двумя единичными векторами идёт ровно по углу,
        // поэтому flankAngle градусов и даёт столько же градусов
        // отклонения от прямой линии.
        direction = Vector3.Slerp(
            direction,
            lateral,
            Mathf.Clamp01(
                flankAngle * flankAmount / 90f
            )
        );
    }

    // Перехват: быстрый враг целится не в текущую точку игрока,
    // а в точку впереди по его вектору бега. Из-за этого нельзя
    // просто бежать от него по прямой — выход вбок сбивает
    // предсказание. Смещение ограничено, чтобы моб не улетал за
    // угол и не «срезал» через стену.
    private Vector3 GetInterceptDirection(
        Vector3 toPlayer,
        float distance)
    {
        if (interceptLead <= 0.01f ||
            playerController == null)
        {
            return toPlayer.normalized;
        }

        Vector3 lead = playerController.PlanarVelocity * interceptLead;

        lead.y = 0f;

        float limit = Mathf.Min(
            Mathf.Max(maxInterceptDistance, 0f),
            distance
        );

        if (lead.sqrMagnitude > limit * limit)
            lead = lead.normalized * limit;

        Vector3 aimed = player.position + lead;

        Vector3 direction = aimed - transform.position;

        direction.y = 0f;

        return direction.sqrMagnitude > 0.0001f
            ? direction.normalized
            : toPlayer.normalized;
    }


    // =========================================================
    // BOMBER (ФУГАС)
    // =========================================================

    // Фугас живёт по простой схеме: идёт на игрока, а войдя в радиус
    // детонации — замирает, светится и подрывается. Взрыв бьёт и по
    // игроку, и по окрестным врагам: своего подорванного соседа можно
    // «кормить» фугасом. Телеграф здесь — весь цикл замаха, поэтому
    // сам удар не предупреждает дополнительно.
    private void HandleBomberBehaviour()
    {
        if (player == null)
            return;

        if (bombFuseActive)
        {
            // На замахе фугас не бежит: он даёт шанс уйти или добить.
            // Пульс масштаба делает замах читаемым издалека.
            float pulse =
                1f + 0.22f * Mathf.Sin(
                    (bombFuseTotalTime - bombFuseRemainingTime)
                    * 18f
                );

            transform.localScale =
                baseScale * pulse;

            return;
        }

        Vector3 toPlayer =
            player.position - transform.position;

        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude <=
            blastRadius * blastRadius)
        {
            StartBombFuse();
            return;
        }

        MoveTowardsPlayer();
    }

    private void StartBombFuse()
    {
        if (bombFuseActive)
            return;

        bombFuseActive = true;
        bombFuseRemainingTime = blastWarning;
        bombFuseTotalTime = Mathf.Max(blastWarning, 0.05f);

        PlayBombFuseSound();
    }

    // Самоподрыв идёт тем же путём, что и смерть от урона: один
    // конвейер наград, лут и метрики, только источник — окружение.
    private void Detonate()
    {
        if (IsDead)
            return;

        TakeDamage(
            CurrentHealth,
            false,
            DamageSource.Environment
        );
    }

    // =========================================================
    // FAST DASH
    // =========================================================

    // // Быстрые враги не просто гонятся — вблизи бросаются рывком.
    // Схема теперь трёхшаговая: замах (враг приседает, его видно,
    // линия огня по нему честная), рывок, перезарядка. Раньше рывок
    // начинался мгновенно, и реакция выглядела как «моб просто
    // ускорился», за которую игрок не отвечает.
    private void HandleFastBehaviour()
    {
        if (isDashing)
        {
            ApplyDash();
            return;
        }

        if (dashWindup)
        {
            HandleDashWindup();
            return;
        }

        MoveTowardsPlayer();
    }

    // Замах: продолжаем следить за игроком (рывок пойдёт туда, куда
    // он окажется), но двигаемся втрое медленнее и приседаем.
    // Это и есть честное окно реакции: моб опасен, но его видно и
    // от него можно уйти.
    private void HandleDashWindup()
    {
        if (player != null)
        {
            Vector3 toPlayer =
                player.position - transform.position;

            toPlayer.y = 0f;

            if (toPlayer.sqrMagnitude > 0.01f)
                dashWindupDirection = toPlayer.normalized;
        }

        DashVfxBatcher.UpdateWindupDirection(transform, dashWindupDirection);
        dashWindupRemainingTime -= Time.deltaTime;

        ApplyCrouchPose(
            dashWindupRemainingTime,
            dashWindupTotalTime,
            dashTelegraphCrouch
        );

        if (dashWindupRemainingTime > 0f)
        {
            MoveInDirection(
                dashWindupDirection,
                dashWindupSpeedScale
            );

            return;
        }

        dashWindup = false;
        transform.localScale = baseScale;

        isDashing = true;
        dashDirection = dashWindupDirection;

        dashRemainingTime =
            enemyData != null
                ? enemyData.DashDuration
                : 0.25f;

        DashVfxBatcher.BeginDash(transform, dashDirection, dashRemainingTime, true);

        dashTimer =
            dashCooldownMultiplier *
            (enemyData != null
                ? enemyData.DashCooldown
                : 2.8f);
    }

    private void TryStartDash(
        Vector3 direction,
        float distanceToPlayer)
    {
        if (isDashing || dashWindup)
            return;

        if (cachedEnemyType != EnemyType.Fast)
            return;

        if (enemyData == null)
            return;

        if (dashTimer > 0f)
            return;

        if (distanceToPlayer > dashRange)
            return;

        // Вплотную рывок не нужен: там и так работает контактный
        // урон, а телеграф на таком расстоянии не читается.
        if (distanceToPlayer < enemyData.DashMinRange)
            return;

        dashWindup = true;

        dashWindupDirection = direction;

        dashWindupTotalTime = enemyData.DashWarningTime;

        dashWindupRemainingTime = dashWindupTotalTime;

        if (dashWindupTotalTime > 0f)
            DashVfxBatcher.BeginWindup(transform, dashWindupDirection, dashWindupTotalTime);

        if (dashWindupTotalTime <= 0f)
        {
            dashWindup = false;
            isDashing = true;
            dashDirection = direction;
            dashRemainingTime = enemyData.DashDuration;
            dashTimer = dashCooldownMultiplier * enemyData.DashCooldown;
            DashVfxBatcher.BeginDash(transform, dashDirection, dashRemainingTime, true);
        }
    }

    private static readonly RaycastHit[] dashObstacleHits = new RaycastHit[24];
    private static int dashObstacleMask = -1;

    private void ApplyDash()
    {
        dashRemainingTime -= Time.deltaTime;

        if (dashRemainingTime <= 0f)
        {
            isDashing = false;
            DashVfxBatcher.EndDash(transform);
            return;
        }


        float dashSpeed =
            (enemyData != null
                ? enemyData.MoveSpeed *
                  enemyData.DashSpeedMultiplier
                : 14f) *
            knockbackSpeedScale * ArenaSlowScale;

        Vector3 direction = dashDirection;
        direction.y = 0f;
        direction.Normalize();
        float step = Mathf.Max(0f, dashSpeed * Time.deltaTime);
        float safeStep = GetSafeDashDistance(direction, step);
        transform.position += direction * safeStep;

        if (safeStep + 0.001f < step)
        {
            isDashing = false;
            dashRemainingTime = 0f;
            hasCachedMoveDirection = false;
            hasResolveSlideTarget = false;
            DashVfxBatcher.EndDash(transform);
            ResolveStructureOverlap();
            return;
        }

        if (structureResolveTimer <= 0f)
        {
            ResolveStructureOverlap();
            structureResolveTimer = Mathf.Max(structureResolveInterval, 0.02f);
        }

        RotateTowards(dashDirection);
    }

    // Sweep the physical volume, rather than teleporting into a wall and
    // trying to recover from penetration on the following frame.
    private float GetSafeDashDistance(Vector3 direction, float distance)
    {
        if (selfCollider == null || distance <= 0f || direction.sqrMagnitude < 0.001f)
            return distance;

        if (dashObstacleMask == -1)
        {
            int layer = LayerMask.NameToLayer("World");
            dashObstacleMask = layer >= 0 ? 1 << layer : Physics.DefaultRaycastLayers;
        }

        Bounds bounds = selfCollider.bounds;
        Collider[] overlaps = StructureQuery.OverlapSphere(bounds.center, bounds.extents.magnitude, out int overlapCount);
        for (int i = 0; i < overlapCount; i++)
        {
            Collider obstacle = overlaps[i];
            if (!StructureQuery.IsWorldStructure(obstacle)) continue;
            if (Physics.ComputePenetration(selfCollider, transform.position, transform.rotation,
                obstacle, obstacle.transform.position, obstacle.transform.rotation, out _, out float penetration) && penetration > .025f)
                return 0f;
        }

        const float skin = .055f;
        Vector3 half = bounds.extents;
        half.x = Mathf.Max(.06f, half.x - .015f);
        half.y = Mathf.Max(.06f, half.y - .015f);
        half.z = Mathf.Max(.06f, half.z - .015f);
        int hits = Physics.BoxCastNonAlloc(bounds.center, half, direction, dashObstacleHits,
            Quaternion.identity, distance + skin, dashObstacleMask, QueryTriggerInteraction.Ignore);
        float result = distance;
        for (int i = 0; i < hits; i++)
            if (StructureQuery.IsWorldStructure(dashObstacleHits[i].collider))
                result = Mathf.Min(result, Mathf.Max(0f, dashObstacleHits[i].distance - skin));
        return result;
    }

    // =========================================================
    // SMOOTH ROTATION
    // =========================================================

    private void RotateTowards(Vector3 direction)
    {
        if (direction.sqrMagnitude <= 0.0001f)
            return;

        Quaternion targetRotation =
            Quaternion.LookRotation(direction);

        transform.rotation =
            Quaternion.RotateTowards(
                transform.rotation,
                targetRotation,
                (HasDirectionalShield ? Mathf.Min(rotationSpeed, 75f) : rotationSpeed) * Time.deltaTime
            );
    }

    // Телеграф через масштаб: замах виден даже в углу экрана и
    // даже если моб за стеной. Только transform, без VFX и без
    // аллокаций — масштаб возвращается к базовому, когда замах
    // закончился.
    private void ApplyCrouchPose(
        float remaining,
        float total,
        float amount)
    {
        if (total <= 0f || amount <= 0f)
            return;

        float progress =
            Mathf.Clamp01(remaining / total);

        transform.localScale =
            baseScale *
            (1f - amount * progress);
    }


    // =========================================================
    // KNOCKBACK
    // =========================================================

    /// <summary>
    /// Реакция на попадание. Моб не телепортируется: удар
    /// добавляет к его позиции скорость, которая каждый кадр
    /// экспоненциально гаснет, и разом сбивает разгон. Поэтому
    /// движение читается как «задел — сбавил — снова побежал»,
    /// а не как короткий рывок телепортом.
    ///
    /// Сила приходит от попадания (см. Bullet), а насколько моб
    /// устойчив к ней — из его EnemyData: у босса, элиты и
    /// танка сопротивление равно 1, и попадание не двигает их
    /// вообще.
    /// </summary>
    public void ApplyKnockback(
        Vector3 direction,
        float force)
    {
        if (IsDead)
            return;

        if (force <= 0f)
            return;

        float resistance =
            GetKnockbackResistance();

        // Иммунный моб не должен дёрнуться даже на пиксель:
        // заметное смещение выдало бы «неотталкиваемость».
        if (resistance >= 1f)
            return;

        direction.y = 0f;

        if (direction.sqrMagnitude <= 0.0001f)
            return;

        knockbackVelocity +=
            direction.normalized *
            force *
            (1f - resistance);

        // Потолок держит залп дробовика: десяток пуль за кадр
        // складывается в скорость, уносящую моб через полкарты.
        float maxSpeed =
            Mathf.Max(knockbackMaxSpeed, 0.01f);

        if (knockbackVelocity.sqrMagnitude > maxSpeed * maxSpeed)
            knockbackVelocity =
                knockbackVelocity.normalized * maxSpeed;

        // Минимум, а не присваивание: пока моб не разогнался
        // обратно, новое попадание не должно его разгонять.
        knockbackSpeedScale =
            Mathf.Min(
                knockbackSpeedScale,
                1f - (1f - resistance) * knockbackSlowdown
            );
    }

    /// <summary>
    /// Сильная разовая отдача мимо общего потолка knockbackMaxSpeed:
    /// волна прибоя должна реально сносить мобов, а не двигать их на
    /// пару десятков сантиметров. Направление и скорость задаёт
    /// вызывающий, скорость затухает тем же knockbackDamping.
    /// </summary>
    public void ApplyShove(Vector3 velocity)
    {
        if (IsDead)
            return;

        velocity.y = 0f;

        if (velocity.sqrMagnitude <= 0.0001f)
            return;

        knockbackVelocity = velocity;

        knockbackSpeedScale =
            Mathf.Min(knockbackSpeedScale, 1f);
    }

    // Погашение отдачи и возврат разгона. Идёт после поведения,
    // но до разрешения пересечений и скольжения по игроку —
    // тогда оба доезжают поверх отдачи, а не срезают её.
    private void ApplyKnockbackMotion()
    {
        float deltaTime = Time.deltaTime;

        if (knockbackSpeedScale < 1f)
        {
            // Экспонента, а не линейный возврат: разгон
            // набирается мягко, без рывка на последнем кадре.
            knockbackSpeedScale = Mathf.Lerp(
                knockbackSpeedScale,
                1f,
                1f - Mathf.Exp(-knockbackRecovery * deltaTime)
            );

            if (knockbackSpeedScale > 0.999f)
                knockbackSpeedScale = 1f;
        }

        if (knockbackVelocity.sqrMagnitude <= 0.000001f)
        {
            knockbackVelocity = Vector3.zero;
            return;
        }

        transform.position +=
            knockbackVelocity *
            deltaTime;

        knockbackVelocity = Vector3.Lerp(
            knockbackVelocity,
            Vector3.zero,
            1f - Mathf.Exp(-knockbackDamping * deltaTime)
        );
    }

    // Без данных считаем моба неотталкиваемым: дефолт должен
    // быть безопасным, а не «сдвинуть не на что».
    private float GetKnockbackResistance()
    {
        return enemyData != null
            ? enemyData.KnockbackResistance
            : 1f;
    }


    // =========================================================
    // OBSTACLE AVOIDANCE
    // =========================================================

    private Vector3 AvoidObstacles(Vector3 desired)
    {
        Vector3 origin =
            transform.position +
            Vector3.up * rayHeight;

        float probeDistance =
            obstacleProbeDistance +
            obstaclePadding;

        if (TryGetProbeHit(
            origin,
            desired,
            probeDistance,
            out RaycastHit forwardHit))
        {
            // Путь перекрыт: фиксируем сторону обхода и идём вдоль стены.
            clearFrames = 0;

            if (avoidSideTimer <= 0f)
                avoidSide =
                    ChooseAvoidSide(
                        origin,
                        desired,
                        probeDistance
                    );

            avoidSideTimer =
                sideMemoryTime;

            if (avoidSide != 0)
                return ComputeAvoidDirection(
                    desired,
                    forwardHit,
                    avoidSide
                );

            // Свободного места нет ни с одной стороны — отступаем.
            return Vector3.Slerp(
                desired,
                -desired,
                0.85f
            ).normalized;
        }

        // Путь свободен. Не выходим из обхода мгновенно,
        // чтобы моб плавно довернул за угол и не дёргался у кромки.
        if (avoidSide != 0)
        {
            if (clearFrames < clearFramesToExit)
            {
                clearFrames++;

                return Vector3.Slerp(
                    desired,
                    GetLateral(desired, avoidSide),
                    0.35f
                ).normalized;
            }

            clearFrames = 0;
            avoidSide = 0;
            avoidSideTimer = 0f;
        }

        return desired;
    }

    // Выбираем сторону обхода: по бокам меряем свободное
    // расстояние и идём туда, где больше места.
    private int ChooseAvoidSide(
        Vector3 origin,
        Vector3 desired,
        float probeDistance)
    {
        Vector3 left =
            GetLateral(desired, -1);

        Vector3 right =
            GetLateral(desired, 1);

        float leftClearance =
            GetClearance(origin, left);

        float rightClearance =
            GetClearance(origin, right);

        bool leftOpen =
            leftClearance >
            obstaclePadding;

        bool rightOpen =
            rightClearance >
            obstaclePadding;

        if (!leftOpen && !rightOpen)
            return 0;

        if (leftOpen && !rightOpen)
            return -1;

        if (rightOpen && !leftOpen)
            return 1;

        return rightClearance > leftClearance
            ? 1
            : -1;
    }

    // Ведём моба вдоль стены (по касательной к грани), а не просто
    // поперёк желаемого направления. Так он не врезается в кромку,
    // плавно обходит угол и не скользит вдоль блока до бесконечности.
    private Vector3 ComputeAvoidDirection(
        Vector3 desired,
        RaycastHit hit,
        int side)
    {
        Vector3 wallNormal =
            new Vector3(
                hit.normal.x,
                0f,
                hit.normal.z
            );

        Vector3 tangent;

        if (wallNormal.sqrMagnitude > 0.0001f)
        {
            tangent =
                Vector3.Cross(
                    wallNormal.normalized,
                    Vector3.up
                );
        }
        else
        {
            tangent =
                GetLateral(desired, side);
        }

        Vector3 lateral =
            GetLateral(desired, side);

        if (Vector3.Dot(tangent, lateral) < 0f)
            tangent = -tangent;

        tangent.y = 0f;
        tangent.Normalize();

        // Доворачиваем к игроку, чтобы после прохода угла
        // сразу вернуться на прямой курс.
        return Vector3.Slerp(
            tangent,
            desired,
            1f - dodgeSteer
        ).normalized;
    }

    private Vector3 GetLateral(
        Vector3 forward,
        int side)
    {
        Vector3 lateral =
            side < 0
                ? Vector3.Cross(
                    Vector3.up,
                    forward
                )
                : -Vector3.Cross(
                    Vector3.up,
                    forward
                );

        lateral.y = 0f;

        return lateral.normalized;
    }

    private float GetClearance(
        Vector3 origin,
        Vector3 direction)
    {
        if (Physics.Raycast(
            origin,
            direction.normalized,
            out RaycastHit hit,
            clearanceProbeDistance))
        {
            if (StructureQuery.IsWorldStructure(hit.collider))
                return hit.distance;
        }

        return clearanceProbeDistance;
    }

    // Выталкиваем врага из стен, игрока и других врагов.
    // Все тела kinematic — физика сама их не расталкивает,
    // поэтому пересечения решаются вручную.
    private void ResolveStructureOverlap()
    {
        if (selfCollider == null)
            return;

        Vector3 position =
            transform.position;

        Vector3 size =
            selfCollider.bounds.size;

        float checkRadius =
            Mathf.Max(
                size.x,
                Mathf.Max(size.y, size.z)
            ) *
            0.5f +
            obstaclePadding;

        Collider[] nearbyColliders =
            StructureQuery.OverlapSphere(
                selfCollider.bounds.center,
                checkRadius,
                out int nearbyCount
            );

        for (int i = 0; i < nearbyCount; i++)
        {
            Collider nearby = nearbyColliders[i];

            if (nearby == null ||
                nearby == selfCollider)
            {
                continue;
            }

            switch (ColliderKindQuery.GetKind(nearby))
            {
                case ColliderKind.WorldStructure:
                    ResolvePenetration(ref position, nearby, 1f);
                    break;

                // Игрок не должен толкаться врагами — выталкивается только враг.
                case ColliderKind.Player:
                    ResolvePenetration(ref position, nearby, 1f);
                    break;

                // Другой враг — расталкиваемся пополам:
                // сосед тоже выталкивает себя своей половиной.
                case ColliderKind.Enemy:
                    ResolvePenetration(ref position, nearby, 0.5f);
                    break;
            }
        }

        if ((position - transform.position).sqrMagnitude > 0.0001f)
        {
            resolveSlideTarget = position;
            hasResolveSlideTarget = true;
        }
    }

    private void ResolvePenetration(
        ref Vector3 position,
        Collider other,
        float pushFactor)
    {
        if (!Physics.ComputePenetration(
            selfCollider,
            position,
            transform.rotation,
            other,
            other.transform.position,
            other.transform.rotation,
            out Vector3 direction,
            out float distance))
        {
            return;
        }

        if (distance <= 0.01f)
            return;

        // ComputePenetration may choose the vertical axis for tightly
        // overlapping cubes. Transform movement bypasses Rigidbody Y
        // constraints, so that used to push mobs through the floor/KillZone.
        direction = PlanarSeparationDirection(direction, position, other.bounds.center);
        position +=
            direction *
            (distance * pushFactor + 0.005f);
    }

    private static Vector3 PlanarSeparationDirection(Vector3 direction, Vector3 position, Vector3 obstacleCenter)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
        {
            direction = position - obstacleCenter;
            direction.y = 0f;
        }
        return direction.sqrMagnitude > 0.0001f ? direction.normalized : Vector3.right;
    }

    // Плавный «досъезд» к точке выталкивания вместо жёсткого
    // телепорта — убирает скачки, когда разрешение пересечений
    // происходит раз в 0.02–0.10с.
    private void ApplyResolveSlide()
    {
        if (!hasResolveSlideTarget)
            return;

        transform.position = Vector3.MoveTowards(
            transform.position,
            resolveSlideTarget,
            resolveSlideSpeed * Time.deltaTime
        );

        if (Vector3.Distance(
                transform.position,
                resolveSlideTarget
            ) <= 0.01f)
        {
            transform.position = resolveSlideTarget;
            hasResolveSlideTarget = false;
        }
    }

    // Превентивное скольжение по игроку: составляющая движения,
    // ведущая внутрь игрока, гасится до того, как враг в него
    // зашёл. Игрок ведёт себя как стена — враг упирается и
    // скользит вокруг, не проседая внутрь и не отдёргиваясь.
    private void ApplyPreventivePlayerSlide(
        Vector3 startPosition)
    {
        if (selfCollider == null ||
            playerCollider == null ||
            player == null)
        {
            return;
        }

        Vector3 toPlayer =
            player.position - transform.position;

        toPlayer.y = 0f;

        // Быстрый ранний выход: большинство врагов далеко от игрока.
        if (toPlayer.sqrMagnitude > 64f)
            return;

        Vector3 delta =
            transform.position - startPosition;

        if (delta.sqrMagnitude <= 0.0001f)
            return;

        Vector3 result = delta;

        for (int i = 0; i < 3; i++)
        {
            if (!PenetratesPlayer(
                startPosition + result,
                out Vector3 normal))
            {
                break;
            }

            result -=
                normal *
                Vector3.Dot(result, normal);

            if (result.sqrMagnitude <= 0.0001f)
                break;
        }

        transform.position =
            startPosition + result;
    }

    private bool PenetratesPlayer(
        Vector3 position,
        out Vector3 normal)
    {
        normal = Vector3.zero;

        if (selfCollider == null ||
            playerCollider == null)
        {
            return false;
        }

        if (Physics.ComputePenetration(
            selfCollider,
            position,
            transform.rotation,
            playerCollider,
            playerCollider.transform.position,
            playerCollider.transform.rotation,
            out Vector3 direction,
            out float distance))
        {
            if (distance > 0.0005f)
            {
                normal = PlanarSeparationDirection(direction, position, playerCollider.bounds.center);
                return true;
            }
        }

        return false;
    }

    // Контактный урон по близости: kinematic-тела не шлют
    // OnCollisionStay, поэтому проверяем дистанцию напрямую.
    private void TryApplyContactDamage()
    {
        if (IsDead || RamStunned ||
            player == null ||
            contactDamageTimer > 0f)
        {
            return;
        }

        Vector3 toPlayer =
            player.position - transform.position;

        toPlayer.y = 0f;

        float contactRange =
            GetContactRange();

        if (toPlayer.sqrMagnitude >
            contactRange * contactRange)
        {
            return;
        }

        PlayerHealth health = playerHealth;

        if (health == null)
        {
            health =
                player.GetComponentInChildren<PlayerHealth>();

            if (health == null)
                return;

            playerHealth = health;
        }

        float damage = 1f;

        if (enemyData != null)
            damage =
                enemyData.ContactDamage;

        if (isBoss &&
            bossData != null)
        {
            damage =
                bossData.ContactDamage;

            if (BossPhase == 3)
            {
                damage *=
                    bossData.Phase3DamageMultiplier;
            }
        }

        damage *= scaledDamageMultiplier;

        health.TakeDamage(damage);

        float cooldown =
            enemyData != null
                ? enemyData.DamageCooldown
                : 1f;

        contactDamageTimer = cooldown;
    }

    private float GetContactRange()
    {
        float selfRadius =
            selfCollider != null
                ? selfCollider.bounds.extents.magnitude
                : 1f;

        float playerRadius =
            playerCollider != null
                ? playerCollider.bounds.extents.magnitude
                : 0.5f;

        return selfRadius + playerRadius + 0.15f;
    }

    private bool TryGetProbeHit(
        Vector3 origin,
        Vector3 direction,
        float distance,
        out RaycastHit hit)
    {
        if (direction.sqrMagnitude <= 0.0001f)
        {
            hit = default;
            return false;
        }

        if (Physics.Raycast(
            origin,
            direction.normalized,
            out hit,
            distance))
        {
            if (StructureQuery.IsWorldStructure(hit.collider))
                return true;
        }

        hit = default;
        return false;
    }

    private bool HasStructureBlocking(
        Vector3 origin,
        Vector3 direction,
        float distance)
    {
        return TryGetProbeHit(
            origin,
            direction,
            distance,
            out _
        );
    }

    private bool HasLineOfSightToPlayer()
    {
        if (player == null)
            return false;

        Vector3 origin =
            transform.position +
            Vector3.up * rayHeight;

        Vector3 target =
            player.position +
            Vector3.up * rayHeight;

        Vector3 direction =
            target - origin;

        float distance =
            direction.magnitude;

        if (distance <= 0.01f)
            return true;

        return !HasStructureBlocking(
            origin,
            direction,
            distance
        );
    }


}
