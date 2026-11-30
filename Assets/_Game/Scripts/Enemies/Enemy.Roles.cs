using UnityEngine;
using System.Collections.Generic;

public partial class Enemy
{
    // =========================================================
    // TARGET PRIORITY
    // =========================================================

    // Павший моб запоминает точку своей смерти. Список короткий и
    // чистится по времени прямо во время обхода, поэтому он не
    // растёт и не требует отдельного прохода.
    private static void RegisterFallenAlly(
        Vector3 position,
        EnemyType type)
    {
        fallenEnemies.Add(
            new FallenAlly
            {
                position = position,
                time = Time.time,
                type = type
            }
        );
    }

    // Проверка идёт на тех же тиках, что и поиск живого союзника:
    // 2 Гц у танка, 4 Гц у дальника. Перебора по кадру нет.
    private void CheckFallenRoleAlly()
    {
        if (!hasRoleAllyType ||
            allyRevengeRadius <= 0.1f ||
            revengeTimer > 0f)
        {
            return;
        }

        if (!TryFindFallenRoleAlly(out Vector3 position))
            return;

        revengePosition = position;

        revengeTimer = allyRevengeTime;

        // Пока моб шёл на точку, кэш направления мог остаться от
        // прежней задачи (экран/дистанция).
        hasCachedMoveDirection = false;
    }

    private bool TryFindFallenRoleAlly(
        out Vector3 position)
    {
        position = transform.position;

        Vector3 origin = transform.position;

        float limit = allyRevengeRadius * allyRevengeRadius;

        float now = Time.time;

        bool found = false;

        for (int i = fallenEnemies.Count - 1; i >= 0; i--)
        {
            FallenAlly fallen = fallenEnemies[i];

            // Обход с конца: устаревшие записи сразу удаляются,
            // и индексы при удалении не «уезжают».
            if (now - fallen.time > fallenMemoryTime)
            {
                fallenEnemies.RemoveAt(i);
                continue;
            }

            if (fallen.type != roleAllyType)
                continue;

            Vector3 offset = fallen.position - origin;

            offset.y = 0f;

            float sqr = offset.sqrMagnitude;

            if (sqr > limit)
                continue;

            position = fallen.position;
            limit = sqr;

            found = true;
        }

        return found;
    }

    // Пока идёт «добивание», обычная роль молчит: упора нет,
    // дистанции нет, перестановки нет, выстрела нет. Это и есть
    // плата за потерянного союзника — позиция была дороже, чем
    // труп, и теперь игрок может её отыграть.
    private void HandleRoleRevenge()
    {
        Vector3 toPosition = revengePosition - transform.position;

        toPosition.y = 0f;

        if (toPosition.sqrMagnitude > 0.09f)
        {
            MoveInDirection(
                toPosition.normalized,
                1f
            );

            return;
        }

        // Дошли — и сразу обратно в роль.
        revengeTimer = 0f;

        hasCachedMoveDirection = false;
    }


    // =========================================================
    // RANGED
    // =========================================================

    // Дальник больше не «встал и стреляет». Он держит дистанцию,
    // отходит, если к нему подошли, переставляется по кругу, когда
    // ему удобно стоять, и телеграфирует каждый выстрел. Всё решает
    // позиция, а не урон: цифры у него прежние.
    private void HandleRangedBehaviour()
    {
        Vector3 direction =
            player.position - transform.position;

        direction.y = 0f;

        float distance =
            direction.magnitude;

        if (distance <= 0.01f)
            return;

        direction.Normalize();

        UpdateCachedLineOfSight();

        UpdateSupportContext();

        // Приоритет цели важнее роли: упал танк — дистанция
        // забыта, идём туда. Заодно это единственное окно, когда
        // дальник не стреляет.
        if (revengeTimer > 0f)
        {
            HandleRoleRevenge();
            return;
        }

        // Замах: стоим, целимся, не двигаемся. Это и есть окно,
        // в котором игрок успевает разорвать линию огня.
        if (attackTelegraphActive)
        {
            RotateTowards(direction);

            HandleAttackTelegraph();

            return;
        }

        if (attackTimer <= 0f &&
            cachedLineOfSight &&
            distance <= enemyData.AttackRange &&
            distance >= retreatDistance)
        {
            StartAttackTelegraph();

            return;
        }

        HandleRangedPositioning(direction, distance);
    }

    private void UpdateCachedLineOfSight()
    {
        if (lineOfSightTimer > 0f)
            return;

        cachedLineOfSight = HasLineOfSightToPlayer();

        lineOfSightTimer =
            Mathf.Max(lineOfSightCheckInterval, 0.05f);
    }

    private void StartAttackTelegraph()
    {
        float telegraph = enemyData.AttackTelegraph;

        attackTelegraphActive = true;

        attackTelegraphTotalTime = telegraph;

        attackTelegraphRemainingTime = telegraph;

        if (telegraph <= 0f)
            HandleAttackTelegraph();
    }

    private void HandleAttackTelegraph()
    {
        if (attackTelegraphTotalTime > 0f)
        {
            attackTelegraphRemainingTime -= Time.deltaTime;

            ApplyCrouchPose(
                attackTelegraphRemainingTime,
                attackTelegraphTotalTime,
                attackTelegraphCrouch
            );

            if (attackTelegraphRemainingTime > 0f)
                return;
        }

        attackTelegraphActive = false;

        transform.localScale = baseScale;

        ShootFanAtPlayer(
            enemyData.ProjectileDamage * scaledDamageMultiplier,
            enemyData.ProjectileSpeed
        );

        attackTimer = GetRangedAttackInterval();

        // После выстрела обязательно переставляемся: иначе
        // дальник превращается в стационарную мишень, в которую
        // просто вбивают издалека.
        repositionTimer = Mathf.Max(repositionInterval, 0.2f);

        hasRepositionTarget = false;
    }

    // Порядок именно такой: безопасность (не подпускать вплотную)
    // важнее перестановки, поэтому отход и сближение отменяют
    // начатую перестановку, а не ждут её конца.
    private void HandleRangedPositioning(
        Vector3 direction,
        float distance)
    {
        if (!cachedLineOfSight)
        {
            // Стена между врагом и игроком: подходим, пока не
            // откроется линия огня. Иначе он просто стоит за
            // препятствием и ждёт, когда игрок сам подойдёт.
            ClearReposition();
            MoveTowardsPlayer();

            return;
        }

        if (distance < retreatDistance)
        {
            ClearReposition();

            MoveInDirection(
                -direction,
                retreatSpeedScale
            );

            // Отступая, держим моб развёрнутым к игроку: иначе
            // он выглядит как убегающий, а не отступающий с
            // оружием наготове.
            RotateTowards(direction);

            return;
        }

        if (distance > preferredDistance)
        {
            ClearReposition();

            MoveInDirection(direction, 1f);

            return;
        }

        if (hasRepositionTarget)
        {
            Vector3 toTarget =
                repositionTarget - transform.position;

            toTarget.y = 0f;

            if (toTarget.sqrMagnitude > 0.25f)
            {
                MoveInDirection(
                    toTarget.normalized,
                    1f
                );

                return;
            }

            hasRepositionTarget = false;
        }

        if (repositionTimer <= 0f)
            StartReposition(direction);
    }


    private void ClearReposition()
    {
        if (!hasRepositionTarget &&
            repositionTimer <= 0f)
        {
            return;
        }

        hasRepositionTarget = false;

        repositionTimer = 0f;

        hasCachedMoveDirection = false;
    }

    // Перестановка = точка на кольце вокруг игрока. Сторона и дуга
    // случайны, поэтому два дальника не встают в одну точку. Одна
    // проверка луча отсекает вариант «упереться в стену».
    private void StartReposition(Vector3 toPlayer)
    {
        hasRepositionTarget = false;
        hasCachedMoveDirection = false;

        if (player == null)
            return;

        int side = Random.value < 0.5f ? -1 : 1;

        Vector3 target = GetRepositionTarget(
            toPlayer,
            side
        );

        if (IsRepositionBlocked(target))
        {
            target = GetRepositionTarget(
                toPlayer,
                -side
            );
        }

        if (IsRepositionBlocked(target))
            return;

        repositionTarget = target;
        hasRepositionTarget = true;

        repositionTimer = Mathf.Max(repositionInterval, 0.2f);
    }

    private Vector3 GetRepositionTarget(
        Vector3 toPlayer,
        int side)
    {
        Vector3 lateral = GetLateral(toPlayer, side);

        // Дуга между «назад от игрока» и «вбок»: чем больше угол,
        // тем дальше уход в сторону, тем меньше моб стоит спиной.
        Vector3 arcDirection = Vector3.Slerp(
            -toPlayer,
            lateral,
            Mathf.Clamp01(
                repositionArcDegrees / 90f
            )
        );

        Vector3 target =
            player.position +
            arcDirection * preferredDistance;

        target.y = transform.position.y;

        return target;
    }

    private bool IsRepositionBlocked(Vector3 target)
    {
        Vector3 toTarget =
            target - transform.position;

        toTarget.y = 0f;

        float distance = toTarget.magnitude;

        if (distance <= 0.01f)
            return false;

        Vector3 origin =
            transform.position +
            Vector3.up * rayHeight;

        return HasStructureBlocking(
            origin,
            toTarget / distance,
            distance
        );
    }

    // Танк рядом = дальник опаснее: тот же урон, но окно между
    // выстрелами меньше. Проверка кэшируется, обход списка живых
    // врагов идёт 4 раза в секунду, а не каждый кадр.
    private float GetRangedAttackInterval()
    {
        float interval =
            enemyData.AttackRate *
            rangedAttackRateMultiplier;

        if (HasNearbyTankSupport())
        {
            interval *= tankSupportAttackRateMultiplier;
        }

        return Mathf.Max(interval, 0.4f);
    }

    // Контекст связки дальника: есть ли рядом танк и не упал ли
    // тот, кто его прикрывал. Общий тик 4 Гц на оба вопроса, и
    // он не зависит от того, успел ли дальник выстрелить.
    private void UpdateSupportContext()
    {
        if (supportCheckTimer > 0f)
            return;

        supportCheckTimer =
            Mathf.Max(supportCheckInterval, 0.05f);

        hasTankSupport = false;
        tankSupportAttackRateMultiplier = 1f;

        CheckFallenRoleAlly();

        if (player == null)
            return;

        Vector3 origin = transform.position;

        for (int i = 0; i < aliveEnemies.Count; i++)
        {
            Enemy ally = aliveEnemies[i];

            if (ally == null ||
                ally.IsDead ||
                ally == this)
            {
                continue;
            }

            if (ally.cachedEnemyType != EnemyType.Tank)
                continue;

            float radius = ally.EffectiveSupportRadius;

            if (radius <= 0.05f)
                continue;

            Vector3 offset =
                ally.transform.position - origin;

            offset.y = 0f;

            if (offset.sqrMagnitude > radius * radius)
                continue;

            hasTankSupport = true;

            tankSupportAttackRateMultiplier =
                ally.enemyData != null
                    ? ally.enemyData.SupportAttackRateMultiplier
                    : 1f;

            break;
        }
    }

    private bool HasNearbyTankSupport()
    {
        return hasTankSupport;
    }


    // =========================================================
    // TANK
    // =========================================================

    // Танк больше не идёт «просто в лоб». Он выбирает, кого
    // экранировать, и встаёт между игроком и ближайшим дальником.
    // Там, где экранировать некого и игрок подошёл вплотную, он
    // упирается на месте и давит контактом. Это и есть тактическая
    // задача: либо сначала убрать танка, либо пробиться к дальнику
    // через его корпус.
    private void HandleTankBehaviour()
    {
        Vector3 direction =
            player.position - transform.position;

        direction.y = 0f;

        float distance =
            direction.magnitude;

        if (distance <= 0.01f)
            return;

        direction.Normalize();

        // Приоритет цели важнее роли: упал дальник — экран забыт.
        if (revengeTimer > 0f)
        {
            HandleRoleRevenge();
            return;
        }

        // Упёрся: не протискивается вплотную, но и не отступает.
        // Останавливается на braceStopRange, который по построению
        // меньше его собственной дальности урона, поэтому бьёт сам,
        // без всякой подсказки игроку «подойди поближе».
        if (braceStopRange > 0.01f && distance <= braceStopRange)
        {
            hasCachedMoveDirection = false;

            RotateTowards(direction);

            return;
        }

        Vector3 target = GetTankTarget();

        Vector3 toTarget = target - transform.position;

        toTarget.y = 0f;

        if (toTarget.sqrMagnitude <= 0.04f)
        {
            hasCachedMoveDirection = false;

            RotateTowards(direction);

            return;
        }

        MoveInDirection(
            toTarget.normalized,
            1f
        );
    }

    private Vector3 GetTankTarget()
    {
        if (player == null)
            return transform.position;

        if (braceRange <= 0.1f)
            return player.position;
        if (allySearchTimer <= 0f)
        {
            allySearchTimer =
                Mathf.Max(allySearchInterval, 0.05f);

            escortedAlly = FindAllyToScreen();

            CheckFallenRoleAlly();
        }

        if (escortedAlly == null ||
            escortedAlly.IsDead)
        {
            escortedAlly = null;

            return player.position;
        }

        // Точка перед союзником на линии «союзник — игрок».
        // Танк встаёт туда и закрывает дальника корпусом.
        Vector3 toPlayer =
            player.position -
            escortedAlly.transform.position;

        toPlayer.y = 0f;

        if (toPlayer.sqrMagnitude <= 0.01f)
            return player.position;

        return escortedAlly.transform.position +
            toPlayer.normalized * braceRange;
    }

    private Enemy FindAllyToScreen()
    {
        if (supportRadius <= 0.1f)
            return null;

        Vector3 origin = transform.position;

        float bestSqr = supportRadius * supportRadius;

        Enemy best = null;

        for (int i = 0; i < aliveEnemies.Count; i++)
        {
            Enemy ally = aliveEnemies[i];

            if (ally == null ||
                ally == this ||
                ally.IsDead)
            {
                continue;
            }

            if (ally.cachedEnemyType != EnemyType.Ranged)
                continue;

            Vector3 offset =
                ally.transform.position - origin;

            offset.y = 0f;

            float sqr = offset.sqrMagnitude;

            if (sqr >= bestSqr)
                continue;

            bestSqr = sqr;
            best = ally;
        }

        return best;
    }

    // Радиус, который дальник видит снаружи: уже с учётом варианта.
    internal float EffectiveSupportRadius =>
        supportRadius;


    // =========================================================
    // ELITE
    // =========================================================

    private void HandleEliteBehaviour()
    {
        MoveTowardsPlayer();

        if (abilityTimer > 0f)
            return;

        EliteAbility();

        abilityTimer =
            enemyData.AbilityCooldown *
            abilityCooldownMultiplier;
    }

    // Базовая элита бьёт зоной вокруг себя: это честно для
    // ближнего боя и заставляет держать дистанцию. Агрессивный
    // вариант ставит зону туда, где игрок был в момент каста —
    // с тем же предупреждением, но теперь от неё нужно уходить
    // каждый каст, а не только в первый.
    private void EliteAbility()
    {
        if (enemyData == null)
            return;

        Vector3 center =
            abilityTargetsPlayerPosition && player != null
                ? player.position
                : transform.position;

        GameObject zoneObject =
            new GameObject("Elite_Shockwave");

        zoneObject.transform.position = center;

        zoneObject.transform.rotation =
            Quaternion.identity;

        HazardZone zone =
            zoneObject.AddComponent<HazardZone>();

        zone.Initialize(
            enemyData.AbilityWarning,
            enemyData.AbilityRadius,
            enemyData.AbilityDps * abilityDpsMultiplier,
            enemyData.AbilityDuration,
            1.35f
        );

        PlayEliteAbilitySound();

        Debug.Log(
            $"Elite '{name}' cast a shockwave zone."
        );
    }

    private void PlayEliteAbilitySound()
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx =
            AudioManager.Instance.SFXLibrary;

        if (sfx != null)
            AudioManager.Instance.PlaySFX(
                sfx.BossAbility,
                priority: SfxPriority.High
            );
    }


}
