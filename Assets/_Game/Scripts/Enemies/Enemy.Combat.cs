using UnityEngine;
using System.Collections.Generic;

public partial class Enemy
{
    // =========================================================
    // DAMAGE
    // =========================================================

    public void TakeDamage(
        float damage,
        bool isCritical = false,
        DamageSource source = DamageSource.Unknown,
        int sourceEventId = 0,
        string weaponId = null,
        bool secondary = false)
    {
        if (IsDead)
            return;

        if (damage <= 0f)
            return;

        HasTakenDamage = true;

        lastDamageSource = source;
        lastDamageEventId = sourceEventId;
        lastDamageWeaponId = weaponId ?? string.Empty;
        suppressDeathSynergy = secondary;

        if (IsWet && source == DamageSource.ChainLightning)
            damage *= MapCombatRules.WetLightningMultiplier;
        bool hadIce = iceHealth > 0f;
        float iceBeforeHit = iceHealth;
        damage = MapCombatRules.ResolveIceDamage(damage, source == DamageSource.Burn,
            ref iceHealth);
        float iceDamage = iceBeforeHit - iceHealth;
        if (hadIce && iceHealth <= 0f)
        {
            MapMechanicManager.AnnounceInteraction(false);
            GameplayJourney.Instance?.RecordIce();
            VfxFactory.TrySpawnExplosion(transform.position, 0.75f, new Color(0.65f, 0.95f, 1));
        }
        if (RamStunned) damage *= 1.5f;
        currentHealth -= damage;

        SpawnDamageNumber(
            damage + iceDamage,
            isCritical
        );

        PlayEnemyHitSound();

        if (currentHealth > 0f && source != DamageSource.Weapon &&
            source != DamageSource.Unknown && source != DamageSource.Burn && source != DamageSource.Bleed)
            TracerBatcher.EmitImpact(transform.position + Vector3.up * .3f,
                ShotVisualTheme.ForDamage(source, weaponId), isCritical);

        if (isBoss &&
            bossData != null)
        {
            UpdateBossPhase();
        }

        if (currentHealth <= 0f)
        {
            currentHealth = 0f;
            Die();
        }
        JourneyHit(damage, isCritical, source, weaponId, secondary);
    }

    private void PlayEnemyHitSound()
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx = AudioManager.Instance.SFXLibrary;

        if (sfx != null)
            AudioManager.Instance.PlaySFXVariationAt(
                sfx.ImpactSound(lastDamageSource, lastDamageWeaponId),
                transform.position,
                priority: SfxPriority.Low
            );
    }


    // =========================================================
    // BURN
    // =========================================================

    public void ApplyBurn(
        float damagePerSecond,
        float duration,
        float tickInterval,
        string weaponId = null)
    {
        if (IsDead)
            return;

        if (damagePerSecond <= 0f ||
            duration <= 0f)
            return;

        tickInterval =
            Mathf.Max(
                tickInterval,
                0.05f
            );

        // A weaker proc must neither replace a stronger burn nor keep that
        // stronger burn alive indefinitely. Once it expires, weaker burns
        // can apply normally. Equal strength may refresh the remaining time.
        if (burnActive && burnRemainingTime > 0f)
        {
            float currentDamagePerSecond = burnDamagePerTick / burnTickInterval;
            if (damagePerSecond < currentDamagePerSecond &&
                !Mathf.Approximately(damagePerSecond, currentDamagePerSecond))
                return;

            if (Mathf.Approximately(damagePerSecond, currentDamagePerSecond))
                duration = Mathf.Max(duration, burnRemainingTime);
        }

        burnDamagePerTick =
            damagePerSecond * tickInterval;
        burnRemainingTime = duration;
        burnTickInterval = tickInterval;

        // Таймер тика сбрасывается только при первом поджоге.
        // Раньше он обнулялся на каждом попадании, и оружие с
        // частой стрельбой (выстрел каждые 0.18 с против тика в
        // 0.5 с) перезаписывало таймер быстрее, чем тот успевал
        // дойти до нуля: горение висело, а урона не наносило.
        if (!burnActive)
        {
            burnTickTimer = tickInterval;
            var audio = AudioManager.Instance;
            if (audio != null && audio.SFXLibrary != null)
                audio.PlaySFXVariationAt(audio.SFXLibrary.CombatClip("fire_ignition"), transform.position, .40f, SfxPriority.Low);
        }

        burnActive = true;
        burnWeaponId = weaponId ?? string.Empty;
    }


    // =========================================================
    // BLEEDING
    // =========================================================

    public void ApplyBleeding(
        float damagePerSecond,
        float duration,
        float tickInterval,
        string weaponId = null)
    {
        if (IsDead)
            return;

        if (damagePerSecond <= 0f ||
            duration <= 0f)
            return;

        tickInterval =
            Mathf.Max(
                tickInterval,
                0.05f
            );

        // Кровотечение копится, а не перезаписывается: серия
        // попаданий складывает урон, иначе оно было бы обычным
        // вторым горением. Потолок не даёт стаку DoT уйти в
        // бесконечность на дробнозарядном оружии.
        if (bleedStacks < MaxBleedStacks)
            bleedStacks++;

        bleedDamagePerTick =
            damagePerSecond * tickInterval * bleedStacks;
        bleedRemainingTime = duration;
        bleedTickInterval = tickInterval;

        // Как и с горением, таймер тика сбрасывается только при
        // первом наложении, иначе быстрая стрельба гасит урон.
        if (!bleedActive)
            bleedTickTimer = tickInterval;

        bleedActive = true;
        inheritedBleeding = false;
        bleedWeaponId = weaponId ?? string.Empty;
    }


    // =========================================================
    // LIGHTNING
    // =========================================================

    public void TriggerLightning(
        float damage,
        int targetCount,
        float range,
        string weaponId = null)
    {
        // The originating bullet may have killed this enemy just before
        // triggering the discharge. Secondary targets are still checked alive.
        if (damage <= 0f ||
            range <= 0f)
            return;

        targetCount =
            Mathf.Max(
                targetCount,
                1
            );

        bool wetOrigin = IsWet;
        if (wetOrigin) targetCount += 2;
        float effectiveRange = MapCombatRules.LightningRange(range, wetOrigin);
        using var overlap = StructureQuery.RentOverlapSphere(
            transform.position, effectiveRange, out Collider[] nearbyColliders, out int colliderCount);

        // Один идентификатор на весь разряд: если молния убивает
        // несколько врагов, достижения считают это одним событием
        // (условие "убить N одной цепной реакцией").
        int lightningEventId = DamageEventId.Next();

        int targetsHit = 0;

        for (int i = 0; i < colliderCount; i++)
        {
            if (targetsHit >= targetCount)
                break;

            Enemy target =
                ColliderKindQuery.GetEnemy(nearbyColliders[i]);

            if (target == null ||
                target == this ||
                target.IsDead)
            {
                continue;
            }

            target.TakeDamage(
                damage,
                false,
                DamageSource.ChainLightning,
                lightningEventId,
                weaponId
            );

            targetsHit++;
        }

        if (wetOrigin && targetsHit > 0)
            MapMechanicManager.AnnounceInteraction(true);
    }


    // =========================================================
    // CONTACT DAMAGE
    // =========================================================

    private void OnCollisionStay(
        Collision collision)
    {
        if (IsDead || RamStunned)
            return;

        if (!collision.gameObject.CompareTag("Player"))
            return;

        if (contactDamageTimer > 0f)
            return;

        PlayerHealth health =
            collision.gameObject.GetComponent<PlayerHealth>();

        if (health == null)
            return;

        float damage = 1f;

        if (enemyData != null)
        {
            damage =
                enemyData.ContactDamage;
        }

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

        contactDamageTimer =
            cooldown;
    }


    // =========================================================
    // DAMAGE NUMBER
    // =========================================================

    private void SpawnDamageNumber(
        float damage,
        bool isCritical)
    {
        // Разброс остаётся здесь: это "где именно попало", то есть
        // правила боя. Всё остальное (общий канвас, пул, подъём и
        // размер) делает DamageNumberSystem.
        Vector3 randomOffset =
            new Vector3(
                Random.Range(-0.5f, 0.5f),
                Random.Range(0.8f, 1.4f),
                Random.Range(-0.5f, 0.5f)
            );

        DamageNumberSystem.Spawn(
            transform.position + randomOffset,
            damage,
            isCritical,
            damageNumberPrefab);
    }


    // =========================================================
    // DEATH
    // =========================================================

    public void Kill()
    {
        Die(false);
    }

    private void Die(bool countForCinematic = true)
    {
        if (IsDead)
            return;

        IsDead = true;
        UnregisterAlive();
        JourneyDeath();
        string deathSound = TracerBatcher.EmitDeathBody(variantRenderer,
            player != null ? transform.position - player.position : transform.forward, lastDamageSource, isBoss, DeathSkinColor());
        TracerBatcher.EmitDeath(transform.position, ShotVisualTheme.ForDamage(lastDamageSource, lastDamageWeaponId), isBoss);
        if (countForCinematic) MassKillMoment.ReportKill(transform.position, lastDamageSource);

        // Босс в список павших не идёт: его смерть и так
        // заканчивает волну, и трогать его поведение не нужно.
        if (!isBoss)
            RegisterFallenAlly(transform.position, cachedEnemyType);

        // Фугас не взрывается осколками, как танк: его смерть — это
        // сам подрыв, поэтому осколочный взрыв ему не нужен (иначе
        // двойной шум и двойной урон на одном месте).
        bool isBomber =
            enemyData != null &&
            cachedEnemyType == EnemyType.Bomber;

        if (!isBomber)
            SpawnDeathExplosion();

        SpawnBloodPool();
        SpawnLoot();

        // Горение переносится на соседей до сброса флагов: это
        // единственная награда за то, что врага убили огнём, и она
        // отличает горение от кровотечения, которое просто тикает.
        if (burnActive)
            RunUpgrades.Instance?.SpreadBurn(transform.position);

        PlayEnemyDeathSound(deathSound);

        burnActive = false;
        bleedActive = false;
        bleedStacks = 0;

        // Сам подрыв фугаса после смерти: удар и по игроку, и по
        // окрестным врагам. Радиус и урон берутся из его EnemyData.
        if (isBomber)
        {
            MapStrikeZone.Strike(
                transform.position,
                blastRadius,
                blastDamage,
                damagesEnemies: true,
                knockback: 6f,
                screenShake: 0.55f,
                MapMechanicManager.BomberBlastColor
            );
        }

        // ============================================
        // LEADERBOARD METRICS
        // ============================================

        float scoreValue = 0f;

        if (enemyData != null &&
            isBoss &&
            bossData != null)
        {
            scoreValue = bossData.ScoreValue;
        }
        else if (enemyData != null)
        {
            scoreValue = enemyData.ScoreValue;
        }

        float scoreMultiplier =
            1f + (currentWave - 1) * GetWaveScorePercent();

        float baseScore = scoreValue * scoreMultiplier;

        // Комбо считаем ДО начисления очков: убийство само повышает
        // множитель, и очки за него должны учитывать новое значение.
        // Раньше вызов жил внутри проверки метрик, из-за чего без
        // RunMetrics комбо не работало вовсе.
        ComboSystem combo = ComboSystem.Instance;

        if (combo != null)
            combo.OnEnemyKilled();

        if (ScoreManager.Instance != null)
        {
            ScoreManager.Instance.IncrementKills();
            ScoreManager.Instance.AddScore(
                Mathf.RoundToInt(baseScore), Lang.Get("bonus.enemy_kill")
            );
        }

        // Отправляем метрику в RunMetrics
        RunMetrics metrics = RunMetrics.Instance;

        if (metrics != null)
        {
            metrics.OnEnemyDied(
                this,
                baseScore,
                false
            );
        }

        if (enemyData != null &&
            cachedEnemyType == EnemyType.Boss)
        {
            Debug.Log(
                $"========== BOSS '{name}' DEFEATED =========="
            );
        }

        // Сообщаем системам достижений, кого и чем убили. Источник
        // урона хранится в lastDamageSource и заполняется в TakeDamage.
        AchievementEvents.RaiseEnemyKilled(new EnemyKillInfo
        {
            enemy = this,
            isBoss = isBoss,
            bossId = BossId,
            source = lastDamageSource,
            sourceEventId = lastDamageEventId,
            weaponId = lastDamageWeaponId
        });

        OnEnemyKilled?.Invoke(this);

        Destroy(gameObject);
    }

    public void ApplyHuntMercy(float healthMultiplier, float damageMultiplier)
    {
        if (IsDead || !IsElite)
            return;

        scaledMaxHealth *= Mathf.Clamp(healthMultiplier, 0.1f, 1f);
        currentHealth = Mathf.Min(currentHealth, scaledMaxHealth);
        iceHealth = Mathf.Min(iceHealth * Mathf.Clamp(healthMultiplier, 0.1f, 1f), currentHealth);
        initialIceHealth *= Mathf.Clamp(healthMultiplier, 0.1f, 1f);
        scaledDamageMultiplier *= Mathf.Clamp(damageMultiplier, 0.1f, 1f);
    }

    private void PlayEnemyDeathSound(string deathSound)
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx = AudioManager.Instance.SFXLibrary;

        if (sfx == null)
            return;

        if (enemyData != null &&
            cachedEnemyType == EnemyType.Boss)
        {
            AudioClip bossDie = sfx.BossDie;

            AudioManager.Instance.PlaySFXAt(
                bossDie != null
                    ? bossDie
                    : sfx.EnemyDie,
                transform.position,
                priority: SfxPriority.High
            );
        }
        else
        {
            AudioManager.Instance.PlaySFXVariationAt(
                sfx.CombatClip(deathSound, sfx.EnemyDie),
                transform.position,
                priority: SfxPriority.Low
            );
        }
    }

    // Замах фугаса: тот же звук-предупреждение, что у опасных зон —
    // игрок уже выучен на него реагировать.
    private void PlayBombFuseSound()
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx =
            AudioManager.Instance.SFXLibrary;

        if (sfx != null)
            AudioManager.Instance.PlaySFXAt(
                sfx.BossAbility,
                transform.position,
                priority: SfxPriority.Medium
            );
    }


    // =========================================================
    // LOOT
    // =========================================================

    private void SpawnLoot()
    {
        if (enemyData == null)
            return;

        Vector3 position =
            transform.position;

        if (isBoss)
        {
            if (liftArena != null) position = liftArena.Landing;
            LootPickup.SpawnHealth(position, 0.35f);
            LootPickup.SpawnCoin(position, GameBalance.BossLootCoins);

            return;
        }

        if (Random.value < GameBalance.HealthDropChance)
        {
            LootPickup.SpawnHealth(
                position,
                GameBalance.HealthDropFraction
            );
        }

        if (Random.value < GameBalance.CoinDropChance)
        {
            int coins = Random.value < GameBalance.LargeCoinChance ? 2 : 1;

            LootPickup.SpawnCoin(
                position,
                coins
            );
        }
    }

    // =========================================================
    // BLOOD POOL
    // =========================================================

    private void SpawnBloodPool()
    {
        float poolSize = 1.2f;
        int splatters = 4;
        float maxOffset = 1.1f;

        if (enemyData != null)
        {
            switch (cachedEnemyType)
            {
                case EnemyType.Tank:
                case EnemyType.Elite:
                    poolSize = 1.9f;
                    splatters = 7;
                    maxOffset = 1.6f;
                    break;

                case EnemyType.Boss:
                    poolSize = 4f;
                    splatters = 10;
                    maxOffset = 3f;
                    break;
            }
        }

        BloodPool.SpawnAt(
            transform.position,
            poolSize,
            splatters,
            maxOffset
        );
    }

    // =========================================================
    // DEATH EXPLOSION
    // =========================================================

    // Танк при смерти разлетается веером снарядов — «не стой рядом,
    // чтобы зачистить жирную тушу». Урон снарядов едет от масштаба волны.
    private void SpawnDeathExplosion()
    {
        if (cachedEnemyType != EnemyType.Tank)
            return;

        if (enemyData == null ||
            enemyProjectilePrefab == null)
        {
            return;
        }

        int projectileCount =
            enemyData.DeathExplosionProjectileCount;

        if (projectileCount <= 0)
            return;

        float damage =
            enemyData.DeathExplosionDamage *
            scaledDamageMultiplier;

        float projectileSpeed =
            enemyData.DeathExplosionProjectileSpeed;

        Vector3 origin = transform.position;
        if (PlayerHealth.Instance != null)
            origin.y = PlayerHealth.Instance.transform.position.y;

        for (int i = 0; i < projectileCount; i++)
        {
            float angle =
                (float)i / projectileCount *
                360f +
                Random.Range(-6f, 6f);

            Vector3 direction =
                new Vector3(
                    Mathf.Cos(angle * Mathf.Deg2Rad),
                    0f,
                    Mathf.Sin(angle * Mathf.Deg2Rad)
                );

            direction.Normalize();

            EnemyProjectile projectile =
                EnemyProjectilePool.Spawn(
                    enemyProjectilePrefab,
                    origin,
                    Quaternion.LookRotation(direction)
                );

            if (projectile != null)
            {
                projectile.Initialize(
                    direction,
                    damage,
                    projectileSpeed
                );
            }
        }

        PlayTankExplosionSound();
    }

    private void PlayTankExplosionSound()
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx =
            AudioManager.Instance.SFXLibrary;

        if (sfx != null)
            AudioManager.Instance.PlaySFXAt(
                sfx.BossAoeExplode,
                transform.position,
                priority: SfxPriority.High
            );
    }


}
