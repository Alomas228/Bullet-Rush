using UnityEngine;
using System.Collections.Generic;

public partial class Enemy
{
    // =========================================================
    // BOSS PHASES
    // =========================================================

    private void UpdateBossPhase()
    {
        if (bossData == null)
            return;

        float healthPercent =
            currentHealth /
            scaledMaxHealth;

        int newPhase;

        if (healthPercent <= bossData.Phase3HealthPercent)
        {
            newPhase = 3;
        }
        else if (healthPercent <= bossData.Phase2HealthPercent)
        {
            newPhase = 2;
        }
        else
        {
            newPhase = 1;
        }

        if (newPhase == BossPhase)
            return;

        BossPhase = newPhase;
        AudioManager.Instance?.SetCombatIntensity(0.35f + BossPhase * 0.2f);

        // Смена фазы сама по себе не опасна: новые кулдауны не должны
        // срабатывать в тот же кадр, в который фаза сменилась, иначе
        // ускорение читается как удар из ниоткуда. Даём короткую
        // паузу, равную новому кулдауну способности фазы.
        abilityTimer = Mathf.Max(
            abilityTimer,
            GetBossAbilityCooldown()
        );

        summonTimer = Mathf.Max(
            summonTimer,
            GetBossSummonCooldown()
        );

        PlayBossPhaseChangeSound();

        Debug.Log(
            $"BOSS '{name}' entered PHASE {BossPhase}!"
        );
    }

    private void PlayBossPhaseChangeSound()
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx = AudioManager.Instance.SFXLibrary;

        if (sfx != null)
            AudioManager.Instance.PlaySFX(
                sfx.BossPhaseChange,
                priority: SfxPriority.High
            );
    }

    private void PlayBossAbilitySound()
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx = AudioManager.Instance.SFXLibrary;

        if (sfx != null)
            AudioManager.Instance.PlaySFX(
                sfx.BossAbility,
                priority: SfxPriority.High
            );
    }


    // Проверяет, сможет ли игрок выйти из круга до срабатывания зоны,
    // не упираясь в структуру арены.
    private bool HasEscapeRouteFromPlayer(
        Vector3 zoneCenter,
        float radius)
    {
        if (player == null)
            return false;

        float distanceToZoneCenter =
            Vector3.Distance(player.position, zoneCenter);

        if (distanceToZoneCenter >= radius)
            return true;

        const int directions = 12;

        float checkDistance =
            Mathf.Max(radius - distanceToZoneCenter, 0.5f) + 0.5f;

        Vector3 origin =
            player.position +
            Vector3.up * rayHeight;

        for (int i = 0; i < directions; i++)
        {
            float angle =
                (float)i / directions * 360f;

            Vector3 direction =
                new Vector3(
                    Mathf.Cos(angle * Mathf.Deg2Rad),
                    0f,
                    Mathf.Sin(angle * Mathf.Deg2Rad)
                );

            if (!HasStructureBlocking(
                    origin,
                    direction,
                    checkDistance))
            {
                return true;
            }
        }

        return false;
    }


    // =========================================================
    // BOSS BEHAVIOUR
    // =========================================================

    private void HandleBossBehaviour()
    {
        if (bossData == null)
            return;

        if (Time.time < signatureWindupUntil) return;

        if (bossDashing)
        {
            ApplyBossDash();
            return;
        }

        if (bossDashWindup)
        {
            RotateTowards(bossDashDirection);
            return;
        }

        if (bossFanWindup)
        {
            if (player != null)
                RotateTowards(player.position - transform.position);

            return;
        }

        Vector3 direction =
            player.position - transform.position;

        direction.y = 0f;

        float distance =
            direction.magnitude;

        if (lineOfSightTimer <= 0f)
        {
            cachedLineOfSight =
                HasLineOfSightToPlayer();
            lineOfSightTimer =
                Mathf.Max(lineOfSightCheckInterval, 0.05f);
        }

        if (distance > bossData.AttackRange ||
            !cachedLineOfSight)
        {
            MoveBossTowardsPlayer();
        }
        else if (preferredDistance > 0f &&
                 distance < preferredDistance)
        {
            MoveBossAwayFromPlayer(direction);
        }
        else
        {
            if (direction.sqrMagnitude > 0.01f)
            {
                direction.Normalize();

                RotateTowards(direction);
            }

            bool fanStarting =
                bossData.AbilityPattern == BossAbilityPattern.ProjectileFan &&
                abilityTimer <= 0f;

            if (!bossFanWindup &&
                bossData.UsesBasicRangedAttack &&
                !fanStarting &&
                attackTimer <= 0f)
            {
                ShootAtPlayer(
                    GetBossProjectileDamage(),
                    bossData.ProjectileSpeed
                );

                attackTimer =
                    GetBossAttackInterval();
            }
        }

        bool startedAbility = false;

        if (abilityTimer <= 0f)
        {
            if (bossData.AbilityPattern == BossAbilityPattern.ProjectileFan)
                BeginBossFan();
            else
                BossAbility();

            startedAbility = true;

            abilityTimer =
                GetBossAbilityCooldown();
        }

        if (!startedAbility &&
            !bossDashWindup &&
            !bossFanWindup &&
            !bossDashing &&
            bossData.CanDash &&
            bossDashTimer <= 0f &&
            distance >= GetContactRange() * 1.5f &&
            distance <= bossData.DashRange)
        {
            BeginBossDash(direction);
        }

        if (summonTimer <= 0f && bossData.UsesPassiveSummons)
        {
            SummonEnemies();

            summonTimer =
                GetBossSummonCooldown();
        }
    }


    // =========================================================
    // BOSS MOVEMENT
    // =========================================================

    private void MoveBossTowardsPlayer()
    {
        if (player == null ||
            bossData == null)
            return;

        Vector3 desired =
            player.position - transform.position;

        desired.y = 0f;

        if (desired.sqrMagnitude <= 0.01f)
            return;

        desired.Normalize();

        float speed =
            GetBossMoveSpeed() *
            knockbackSpeedScale;

        Vector3 moveDirection;

        if (!hasCachedMoveDirection || navigationTimer <= 0f)
        {
            moveDirection = AvoidObstacles(desired);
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

    private void MoveBossAwayFromPlayer(Vector3 directionToPlayer)
    {
        directionToPlayer.y = 0f;
        if (directionToPlayer.sqrMagnitude <= 0.01f)
            return;

        Vector3 moveDirection =
            AvoidObstacles(-directionToPlayer.normalized);

        transform.position +=
            moveDirection *
            GetBossMoveSpeed() *
            knockbackSpeedScale *
            Time.deltaTime;

        if (structureResolveTimer <= 0f)
        {
            ResolveStructureOverlap();
            structureResolveTimer = Mathf.Max(structureResolveInterval, 0.02f);
        }

        RotateTowards(directionToPlayer);
    }

    private float GetBossMoveSpeed()
    {
        switch (BossPhase)
        {
            case 2:
                return bossData.MoveSpeed *
                       bossData.Phase2MoveSpeedMultiplier;

            case 3:
                return bossData.MoveSpeed *
                       bossData.Phase3MoveSpeedMultiplier;

            default:
                return bossData.MoveSpeed;
        }
    }


    // =========================================================
    // BOSS RANGED ATTACK
    // =========================================================

    private float GetBossAttackInterval()
    {
        float multiplier = 1f;

        switch (BossPhase)
        {
            case 2:
                multiplier =
                    bossData.Phase2AttackIntervalMultiplier;
                break;

            case 3:
                multiplier =
                    bossData.Phase3AttackIntervalMultiplier;
                break;
        }

        return Mathf.Max(
            bossData.AttackInterval * multiplier,
            0.1f
        );
    }

    private float GetBossProjectileDamage()
    {
        float damage =
            bossData.ProjectileDamage;

        if (BossPhase == 3)
        {
            damage *=
                bossData.Phase3DamageMultiplier;
        }

        return damage * scaledDamageMultiplier;
    }


    // =========================================================
    // BOSS ABILITY PARAMETERS
    // =========================================================

    private float GetBossAbilityCooldown()
    {
        switch (BossPhase)
        {
            case 2:
                return bossData.Phase2AbilityCooldown;

            case 3:
                return bossData.Phase3AbilityCooldown;

            default:
                return bossData.Phase1AbilityCooldown;
        }
    }

    private float GetBossAbilityDamage()
    {
        float damage;

        switch (BossPhase)
        {
            case 2:
                damage =
                    bossData.Phase2AbilityDamage;

                break;

            case 3:
                damage =
                    bossData.Phase3AbilityDamage;

                break;

            default:
                damage =
                    bossData.Phase1AbilityDamage;

                break;
        }

        // Способность босса по номеру волны не масштабируется — так
        // было и раньше, и менять это здесь нельзя, волны бы поехали.
        // А вот уровень «лёгкая / сложная» к ней применяется: иначе на
        // лёгкой волне ударная зона осталась бы ровно такой же дорогой,
        // как контактный урон, и половина ритма развалилась бы — игрок
        // получил бы передышку по мобам и мгновенную смерть от способности.
        return damage *
            WaveDifficulty.GetDamageMultiplier(
                currentWave,
                true
            );
    }

    private float GetBossAbilityRadius()
    {
        switch (BossPhase)
        {
            case 2:
                return bossData.Phase2AbilityRadius;

            case 3:
                return bossData.Phase3AbilityRadius;

            default:
                return bossData.Phase1AbilityRadius;
        }
    }

    private float GetBossAbilityWarningDuration()
    {
        switch (BossPhase)
        {
            case 2:
                return bossData.Phase2AbilityWarningDuration;

            case 3:
                return bossData.Phase3AbilityWarningDuration;

            default:
                return bossData.Phase1AbilityWarningDuration;
        }
    }


    // =========================================================
    // BOSS ABILITY
    // =========================================================

    private void BossAbility()
    {
        if (bossData == null)
            return;

        if (UseCampaignBossAbility())
            return;

        switch (bossData.AbilityPattern)
        {
            case BossAbilityPattern.Shockwave:
                SpawnBossAttackZone(transform.position);
                return;

            case BossAbilityPattern.ProjectileFan:
                ShootProjectileFan(
                    bossFanDamage,
                    bossData.ProjectileSpeed,
                    bossFanProjectileCount,
                    bossFanSpread,
                    bossFanDirection
                );
                PlayBossAbilitySound();
                return;
        }

        SpawnBossAttackZone(player.position);
    }

    private void BeginBossFan()
    {
        if (player == null || bossFanWindup)
            return;

        bossFanWindup = true;

        Vector3 baseDirection =
            player.position - attackPoint.position;

        baseDirection.y = 0f;

        if (baseDirection.sqrMagnitude <= 0.01f)
        {
            bossFanWindup = false;
            return;
        }

        baseDirection.Normalize();
        bossFanDirection = baseDirection;

        int count = GetBossFanCount();
        float spread = GetBossFanSpread();
        float warning = GetBossAbilityWarningDuration();
        bossFanProjectileCount = count;
        bossFanSpread = spread;
        bossFanDamage = GetBossAbilityDamage();

        for (int i = 0; i < count; i++)
        {
            float t = count <= 1 ? 0.5f : (float)i / (count - 1f);
            float angle = Mathf.Lerp(-spread * 0.5f, spread * 0.5f, t);
            Vector3 direction =
                Quaternion.Euler(0f, angle, 0f) * baseDirection;

            Vector3 end =
                attackPoint.position +
                direction * GetBossFanTelegraphRange();

            if (i == 0)
            {
                BossLineTelegraph.Spawn(
                    attackPoint.position,
                    end,
                    warning,
                    bossData.AbilityColor,
                    CompleteBossFan
                );
            }
            else
            {
                BossLineTelegraph.Spawn(
                    attackPoint.position,
                    end,
                    warning,
                    bossData.AbilityColor,
                    null
                );
            }
        }

        attackTimer = GetBossAttackInterval();
    }

    private void CompleteBossFan()
    {
        bossFanWindup = false;

        if (IsDead || player == null)
            return;

        attackTimer = GetBossAttackInterval();
        BossAbility();
    }

    private void BeginBossDash(Vector3 direction)
    {
        if (bossData == null || bossDashWindup)
            return;

        direction.y = 0f;

        if (direction.sqrMagnitude <= 0.01f)
            return;

        direction.Normalize();

        float distance = Mathf.Min(
            bossData.DashRange,
            Vector3.Distance(transform.position, player.position) + 1.5f);

        if (liftArena != null)
        {
            distance = liftArena.ChargeDistance(transform.position, direction, bossData.DashRange);
        }
        else if (HasStructureBlocking(
                transform.position + Vector3.up * rayHeight,
                direction,
                distance))
        {
            bossDashTimer = 1f;
            return;
        }

        bossDashWindup = true;
        bossDashDirection = direction;
        bossDashTargetDistance = distance;

        BossLineTelegraph.Spawn(
            transform.position,
            transform.position + direction * distance,
            bossData.DashWarningDuration,
            bossData.AbilityColor,
            CompleteBossDash,
            liftArena != null ? GetContactRange() : 0f
        );
    }

    private void CompleteBossDash()
    {
        bossDashWindup = false;

        if (this == null || IsDead)
            return;

        bossDashing = true;
        bossDashRemainingDistance = bossDashTargetDistance;
        bossDashRemainingTime =
            Mathf.Max(
                bossData.DashDuration *
                    (BossPhase == 3 ? 1.2f : 1f),
                bossData.DashRange /
                    Mathf.Max(GetBossDashSpeed(), 0.01f) + 0.05f);
        bossDashTimer = GetBossDashCooldown();
    }

    private void ApplyBossDash()
    {
        float step = Mathf.Min(
            GetBossDashSpeed() * Time.deltaTime,
            bossDashRemainingDistance);

        if (liftArena != null)
        {
            float sweep = step + 0.015f;
            BoxCollider post = liftArena.FirstPost(transform.position, bossDashDirection, ref sweep);
            if (post != null)
            {
                transform.position += bossDashDirection * Mathf.Max(0f, sweep - 0.01f);
                bossDashing = false;
                followupCharge = false;
                ramStunnedUntil = Time.time + 2f;
                liftArena.HitPost(post, BossPhase >= 2);
                GameplayJourney.Instance?.Notify(GameplayJourney.T("Таран оглушён! Урон ×1,5",
                    "Ram stunned! Damage ×1.5", "Koç sersemledi! Hasar ×1,5"));
                return;
            }
        }
        else if (HasStructureBlocking(
                transform.position + Vector3.up * rayHeight,
                bossDashDirection,
                step + obstaclePadding))
        {
            bossDashRemainingDistance = 0f;
            bossDashing = false;
            return;
        }

        transform.position +=
            bossDashDirection *
            step;

        bossDashRemainingDistance -= step;

        if (bossDashRemainingDistance <= 0.001f)
        {
            bossDashing = false;
            if (liftArena != null && BossPhase == 3 && !followupCharge && player != null)
            {
                followupCharge = true;
                BeginBossDash(player.position - transform.position);
            }
            else followupCharge = false;
            return;
        }

        if (structureResolveTimer <= 0f)
        {
            ResolveStructureOverlap();
            structureResolveTimer = Mathf.Max(structureResolveInterval, 0.02f);
        }

        RotateTowards(bossDashDirection);
    }

    private int GetBossFanCount()
    {
        int count = bossData.ProjectileFanCount;

        return BossPhase == 3
            ? Mathf.Min(count + 2, 9)
            : count;
    }

    private float GetBossFanSpread()
    {
        float spread = bossData.ProjectileFanSpread;

        return BossPhase == 3
            ? Mathf.Min(spread + 12f, 160f)
            : spread;
    }

    private float GetBossDashSpeed()
    {
        return bossData.DashSpeed *
            (BossPhase == 3 ? 1.2f : 1f) *
            knockbackSpeedScale;
    }

    private float GetBossDashCooldown()
    {
        return bossData.DashCooldown *
            (BossPhase == 3 ? 0.65f : 1f);
    }

    private float GetBossFanTelegraphRange()
    {
        return Mathf.Max(
            bossData.AttackRange + 8f,
            bossData.ProjectileSpeed * 3f);
    }

    private void SpawnBossAttackZone(Vector3 position)
    {
        if (bossAttackZonePrefab == null)
        {
            Debug.LogWarning(
                "Boss: Boss Attack Zone Prefab is not assigned."
            );

            return;
        }

        float zoneRadius = GetBossAbilityRadius();

        // Атака не применяется, если геометрия арены не оставляет
        // возможности выйти из телеграфа до его срабатывания.
        if (!HasEscapeRouteFromPlayer(position, zoneRadius))
        {
            Debug.Log(
                $"BOSS '{name}' skipped AoE: player has " +
                $"no escape route within {zoneRadius:F1}."
            );

            return;
        }

        Vector3 zonePosition = position;

        zonePosition.y = RamLiftArena.FloorY + 0.005f;

        GameObject zoneObject =
            Instantiate(
                bossAttackZonePrefab,
                zonePosition,
                Quaternion.identity
            );

        BossAttackZone attackZone =
            zoneObject.GetComponent<BossAttackZone>();
        if (liftArena != null)
            zoneObject.transform.SetParent(liftArena.transform, true);

        if (attackZone != null)
        {
            attackZone.Initialize(
                GetBossAbilityDamage(),
                zoneRadius,
                GetBossAbilityWarningDuration(),
                bossData.AbilityColor
            );
        }

        PlayBossAbilitySound();

        Debug.Log(
            $"BOSS '{name}' used AoE ability! " +
            $"Phase: {BossPhase}"
        );
    }


    // =========================================================
    // BOSS SUMMON PARAMETERS
    // =========================================================

    private float GetBossSummonCooldown()
    {
        switch (BossPhase)
        {
            case 2:
                return bossData.Phase2SummonCooldown;

            case 3:
                return bossData.Phase3SummonCooldown;

            default:
                return bossData.Phase1SummonCooldown;
        }
    }

    private int GetBossSummonCount()
    {
        switch (BossPhase)
        {
            case 2:
                return bossData.Phase2SummonCount;

            case 3:
                return bossData.Phase3SummonCount;

            default:
                return bossData.Phase1SummonCount;
        }
    }


    // =========================================================
    // BOSS SUMMON
    // =========================================================

    private void SummonEnemies()
    {
        if (enemySpawner == null)
        {
            Debug.LogWarning(
                "Boss: EnemySpawner not found."
            );

            return;
        }

        if (bossData == null)
            return;

        int wantedCount =
            GetBossSummonCount();

        // Призыв идёт мимо очереди спавнера, поэтому потолок живых
        // врагов его не касается. Без этой проверки третья фаза
        // добавляет врагов быстрее, чем игрок успевает их убивать, и
        // бой превращается в очередь, которая не заканчивается.
        int room =
            enemySpawner.MaxAliveEnemies -
            Enemy.AliveCount;

        int summonCount =
            Mathf.Min(
                Mathf.Max(wantedCount, 0),
                Mathf.Max(room, 0)
            );

        if (summonCount <= 0)
        {
            Debug.Log(
                $"Boss summon skipped: field is full " +
                $"({Enemy.AliveCount}/" +
                $"{enemySpawner.MaxAliveEnemies}). " +
                $"Phase: {BossPhase}"
            );

            return;
        }

        for (int i = 0;
             i < summonCount;
             i++)
        {
            Vector2 randomOffset =
                Random.insideUnitCircle * 3f;

            Vector3 spawnPosition =
                transform.position +
                new Vector3(
                    randomOffset.x,
                    0f,
                    randomOffset.y
                );

            enemySpawner.SpawnEnemyAtPosition(
                bossData.AbilityPattern == BossAbilityPattern.SummoningRitual
                    ? (BossPhase == 3 && i == 0 ? EnemyType.Tank
                        : BossPhase >= 2 && i % 3 == 0 ? EnemyType.Ranged : EnemyType.Fast)
                    : bossData.SummonType,
                spawnPosition
            );
        }

        Debug.Log(
            $"Boss summoned {summonCount} of {wantedCount} " +
            $"enemies. Phase: {BossPhase}"
        );
    }


    // =========================================================
    // SHOOTING
    // =========================================================

    private void ShootAtPlayer(
        float damage,
        float projectileSpeed)
    {
        if (enemyProjectilePrefab == null)
        {
            Debug.LogWarning(
                $"Enemy '{name}' has no projectile prefab."
            );

            return;
        }

        Vector3 direction =
            player.position -
            attackPoint.position;

        if (direction.sqrMagnitude <= 0.01f)
            return;

        direction.Normalize();

        Vector3? visualMuzzle = GetEnemyWeaponMuzzle(direction);
        SpawnEnemyProjectile(
            direction,
            damage,
            projectileSpeed,
            visualMuzzle,
            visualMuzzle.HasValue
        );
    }

    // Веер дальника: несколько снарядов с равномерным разлётом
    // вокруг прицела. Одиночная пуля стала слишком легко уворачиваемой.
    private void ShootFanAtPlayer(
        float damage,
        float projectileSpeed)
    {
        if (enemyProjectilePrefab == null)
        {
            Debug.LogWarning(
                $"Enemy '{name}' has no projectile prefab."
            );

            return;
        }

        int projectileCount =
            enemyData != null
                ? enemyData.FanProjectileCount
                : 1;

        float spread =
            enemyData != null
                ? enemyData.FanSpreadDegrees
                : 0f;

        ShootProjectileFan(
            damage,
            projectileSpeed,
            projectileCount,
            spread
        );
    }

    private void ShootProjectileFan(
        float damage,
        float projectileSpeed,
        int projectileCount,
        float spread,
        Vector3 baseDirectionOverride = default)
    {
        if (enemyProjectilePrefab == null || player == null)
            return;

        Vector3 baseDirection = baseDirectionOverride;

        if (baseDirection.sqrMagnitude <= 0.01f)
        {
            baseDirection = player.position - attackPoint.position;
            baseDirection.y = 0f;
        }

        if (baseDirection.sqrMagnitude <= 0.01f)
            return;

        baseDirection.Normalize();
        projectileCount = Mathf.Clamp(projectileCount, 1, 9);
        Vector3? visualMuzzle = GetEnemyWeaponMuzzle(baseDirection);

        for (int i = 0; i < projectileCount; i++)
        {
            float t =
                projectileCount <= 1
                    ? 0f
                    : (float)i / (projectileCount - 1f);

            float angleOffset =
                Mathf.Lerp(
                    -spread * 0.5f,
                    spread * 0.5f,
                    t
                );

            Vector3 direction =
                Quaternion.Euler(
                    0f,
                    angleOffset,
                    0f
                ) *
                baseDirection;

            SpawnEnemyProjectile(
                direction,
                damage,
                projectileSpeed,
                visualMuzzle,
                visualMuzzle.HasValue && i == 0
            );
        }
    }

    private void SpawnEnemyProjectile(
        Vector3 direction,
        float damage,
        float projectileSpeed,
        Vector3? visualMuzzle = null,
        bool muzzleFlash = false)
    {
        if (enemyProjectilePrefab == null)
            return;

        EnemyProjectile projectile =
            EnemyProjectilePool.Spawn(
                enemyProjectilePrefab,
                attackPoint.position,
                Quaternion.LookRotation(direction)
            );

        if (projectile != null)
        {
            projectile.Initialize(
                direction,
                damage,
                projectileSpeed,
                visualMuzzle,
                muzzleFlash
            );

            PlayEnemyShotSound();
        }
    }

    private void PlayEnemyShotSound()
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx =
            AudioManager.Instance.SFXLibrary;

        if (sfx != null)
            AudioManager.Instance.PlaySFXVariationAt(
                sfx.EnemyShot,
                transform.position,
                priority: SfxPriority.Low
            );
    }


}
