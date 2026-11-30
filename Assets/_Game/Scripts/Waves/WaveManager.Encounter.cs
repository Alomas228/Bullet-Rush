using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public partial class WaveManager
{
    private IEnumerator StartWaveSequence()
    {
        if (AwaitingContinuationChoice || !BossCampaign.CanAdvance(CurrentWave, EndlessMode)) yield break;
        CurrentWave++;
        IsFinishingWave = false;
        cleanupEnemies.Clear();
        GameplayJourney.Instance?.WaveStarted(CurrentWave);
        waveActive = false;
        waitingForNextWave = false;
        waveCompleteShown = false;
        tookDamageThisWave = false;

        currentArchetype =
            GetArchetypeForWave(CurrentWave);

        // Босс-волна играет по своим правилам (прислуга, способности),
        // поэтому акцент слота на ней не назначается: подпись вроде
        // «НАЛЁТ» над боссом обещала бы волну быстрых врагов, которой
        // на босс-волне нет.
        currentModifier =
            IsBossWave(CurrentWave)
                ? WaveModifier.None
                : GetModifierForWave(CurrentWave);

        CurrentGoal = PickWaveGoal(CurrentWave);
        if (CurrentGoal == WaveGoal.Hunt)
        {
            currentArchetype = WaveArchetype.Hunt;
            currentModifier = WaveModifier.EliteHunt;
        }
        else if (CurrentGoal == WaveGoal.Coordinator)
            currentModifier = WaveModifier.None;

        coordinatorDefeated = false;
        bossDefeated = false;
        huntTargets.Clear();
        HuntTargetsRemaining = CurrentGoal == WaveGoal.Hunt ? GetHuntTargetCount() : 0;
        WaveDuration = IsTimedWave ? GetTimedWaveDuration() : 0f;
        WaveTimeRemaining = WaveDuration;

        currentApproach = IsBossWave(CurrentWave)
            ? WaveApproach.Surround
            : GetApproachForWave(CurrentWave, currentModifier);

        // Акцент попадает в память и на босс-волне — как «пустой»:
        // иначе после босса слот сразу выдаст тот же акцент, который
        // шёл до него, и у босса появится дубль.
        if (IsBossWave(CurrentWave))
            recentModifiers.Add(WaveModifier.None);
        else
            RememberModifier(currentModifier, CurrentWave);

        SwitchToMainMusic();

        // Арена перестраивается каждую волну, но мгновенно: новая
        // раскладка блоков готова до спавна врагов, поэтому лишней
        // паузы между волнами не появляется. На первой волне мир
        // уже собран обучением — перестраивать в ту же раскладку
        // незачем.
        //
        // При стабильной раскладке (StableLayout) геометрия держится
        // весь забег: пересборка не просто даёт ту же карту, а зря
        // тратит кадры на fade-in блоков — поэтому пропускается.
        if (worldGenerator != null &&
            generatedWorldWave != CurrentWave &&
            (!worldGenerator.StableLayout || generatedWorldWave < 0))
        {
            worldGenerator.RebuildForWave(
                GetCurrentMapSeed(),
                CurrentWave
            );

            generatedWorldWave = CurrentWave;
        }

        // Отсчёт 3-2-1 и «подготовка» нужны только там, где игрок
        // ждёт начала забега или готовится к боссу. Обычная волна
        // получает короткий баннер и стартует сразу.
        bool isFirstWave = CurrentWave <= 1;
        bool isBossWave = IsBossWave(CurrentWave);

        // Заставка первой волны заодно объявляет тему забега: игрок
        // должен понимать, чем этот забег отличается от прошлого, до
        // первого выстрела, а не догадываться по поведению врагов.
        string subtitle =
            GetWaveSubtitle(
                currentArchetype,
                currentModifier
            );

        if (isBossWave)
        {
            BossData bossProfile = GetBossForWave(CurrentWave);
            if (bossProfile != null)
                subtitle = bossProfile.BossName;
        }

        if (CurrentGoal == WaveGoal.Coordinator)
            subtitle = CoordinatorObjectiveText();
        else if (CurrentGoal == WaveGoal.Hunt)
            subtitle = GameplayJourney.T("Уничтожь элитных врагов", "Eliminate the elites", "Elit dusmanlari yok et");
        else if (IsTimedWave)
        {
            int seconds = Mathf.RoundToInt(WaveDuration);
            subtitle = GameplayJourney.T($"Продержись {seconds} сек.", $"Survive {seconds}s", $"{seconds} sn hayatta kal") +
                (string.IsNullOrEmpty(subtitle) ? "" : " · " + subtitle);
        }

        if (isFirstWave &&
            RunModifierManager.Instance != null &&
            RunModifierManager.Instance.HasAny)
        {
            subtitle = RunModifierManager.Instance.ShortName;
        }

        bool shortIntro = !isFirstWave && (!isBossWave || IsRamDuel);
        if (waveUI != null)
            waveUI.ShowWave(CurrentWave, subtitle, shortIntro ? waveDisplayTime :
                isBossWave ? bossWaveDisplayTime : firstWaveDisplayTime);

        if (shortIntro)
        {
            yield return new WaitForSeconds(
                waveDisplayTime
            );

            if (waveUI != null)
                waveUI.Hide();

            yield return WaitForWorldReady();

            SpawnCurrentWave();

            waveActive = true;

            yield break;
        }

        yield return new WaitForSeconds(
            isBossWave
                ? bossWaveDisplayTime
                : firstWaveDisplayTime
        );

        if (waveUI != null)
            waveUI.ShowPrepare(prepareTime);

        yield return new WaitForSeconds(prepareTime);

        if (waveUI != null)
            waveUI.ShowCountdown(3, countdownStepTime);

        PlayCountdownSound();

        yield return new WaitForSeconds(countdownStepTime);

        if (waveUI != null)
            waveUI.ShowCountdown(2, countdownStepTime);

        PlayCountdownSound();

        yield return new WaitForSeconds(countdownStepTime);

        if (waveUI != null)
            waveUI.ShowCountdown(1, countdownStepTime);

        PlayCountdownSound();

        yield return new WaitForSeconds(countdownStepTime);

        if (waveUI != null)
            waveUI.Hide();

        yield return WaitForWorldReady();

        SpawnCurrentWave();

        waveActive = true;
    }

    // Ждать нужно только анимированную генерацию (смена карты,
    // ждём и сам переход: пока блоки исчезают и вырастают, на поле
    // нет ни старой, ни новой раскладки, и враги спавнились бы в
    // пустое место. Лимит нужен, чтобы зависшая генерация не
    // заблокировала начало волны навсегда.
    private IEnumerator WaitForWorldReady()
    {
        if (worldGenerator == null)
            yield break;

        float timeout = structureTransitionTimeout;

        while (worldGenerator.IsGenerating && timeout > 0f)
        {
            timeout -= Time.unscaledDeltaTime;

            yield return null;
        }

        // Минимальная пауза нужна даже когда перестройка не запускалась
        // (первая волна после обучения): баннер волны и доска улучшений
        // должны успеть уйти, прежде чем на поле придут враги.
        yield return new WaitForSeconds(
            Mathf.Max(structureTransitionWait, 0f)
        );
    }

    public bool IsBossWave(int wave)
    {
        return BossCampaign.IsBossWave(wave, EndlessMode);
    }

    private void HandleCampaignBossKilled(Enemy enemy)
    {
        if (objectiveCoordinator != null && enemy == objectiveCoordinator)
            coordinatorDefeated = true;
        if (huntTargets.Remove(enemy))
            HuntTargetsRemaining = Mathf.Max(0, HuntTargetsRemaining - 1);
        if (!IsBossWave(CurrentWave) || enemy == null || enemy.GetEnemyData() == null ||
            enemy.GetEnemyData().EnemyType != EnemyType.Boss) return;
        bossDefeated = true;
        BossesDefeated = Mathf.Max(BossesDefeated, BossCampaign.IndexForWave(CurrentWave) + 1);
    }

    private IEnumerator StartNextWaveAfterDelay()
    {
        if (AwaitingContinuationChoice || !BossCampaign.CanAdvance(CurrentWave, EndlessMode)) yield break;
        yield return new WaitForSeconds(postUpgradeDelay);

        StartCoroutine(StartWaveSequence());
    }

    private void SpawnCurrentWave()
    {
        int enemyCount =
            GetEnemyCountForWave(CurrentWave);

        Debug.Log(
            $"WAVE {CurrentWave} START " +
            $"({currentArchetype}" +
            $"{DescribeModifier(currentModifier)}" +
            $", enemies: {enemyCount})"
        );

        PlayWaveStartSound();

        if (enemySpawner == null)
            return;

        enemySpawner.CurrentWave = CurrentWave;

        if (CurrentGoal == WaveGoal.Coordinator)
        {
            eventDirector?.OnWaveStarted(CurrentWave, false);
            enemySpawner.SetManualSpawning(true);
            StartCoroutine(SpawnCoordinatorSquad());
            return;
        }

        if (CurrentGoal == WaveGoal.Hunt)
        {
            eventDirector?.OnWaveStarted(CurrentWave, true, currentModifier);
            enemySpawner.SetManualSpawning(true, WaveModifier.EliteHunt);
            StartCoroutine(SpawnHuntSquad());
            return;
        }

        // Босс-волна начинает «материализацию» сразу после каунтдауна.
        // События посреди босс-волны не запускаем — у босса и так
        // есть прислуга и способности.
        if (CurrentGoal == WaveGoal.Boss)
        {
            SpawnBossWave();

            if (eventDirector != null)
                eventDirector.OnWaveStarted(
                    CurrentWave,
                    false,
                    currentModifier
                );

            return;
        }

        if (eventDirector != null)
            eventDirector.OnWaveStarted(
                CurrentWave,
                AllowsMidWaveEvent(currentModifier),
                currentModifier
            );

        // Start the director first so it can observe modifier-driven
        // enemies initialized synchronously by the spawn coroutine.
        enemySpawner.SpawnTimedWave(
            enemyCount,
            CurrentWave,
            WaveDuration,
            Mathf.Clamp(finalSpawnQuietTime, 0f, WaveDuration - 1f),
            currentArchetype,
            currentModifier,
            currentApproach,
            CurrentGoal == WaveGoal.Horde
        );
        if (arenaDynamics == null) arenaDynamics = gameObject.AddComponent<ArenaDynamics>();
        arenaDynamics.StartWave(this, worldGenerator, CurrentWave);
    }

    private WaveGoal PickWaveGoal(int wave)
    {
        if (IsBossWave(wave)) return WaveGoal.Boss;
        if (wave % BossCampaign.Interval == 3) return WaveGoal.Coordinator;
        if (wave >= 7 && (currentArchetype == WaveArchetype.Hunt ||
            currentModifier.Has(WaveModifier.EliteHunt))) return WaveGoal.Hunt;
        return currentArchetype == WaveArchetype.Swarm ? WaveGoal.Horde : WaveGoal.Survival;
    }

    private float GetTimedWaveDuration()
    {
        float maxDuration = Mathf.Max(openingWaveDuration, lateWaveDuration);
        float t = Mathf.Clamp01((CurrentWave - 1f) / Mathf.Max(1, durationRampWaves - 1));
        float duration = Mathf.Lerp(openingWaveDuration, maxDuration, t);
        if (CurrentGoal == WaveGoal.Horde)
            duration += hordeExtraDuration;
        return Mathf.Round(Mathf.Clamp(duration, 1f, maxDuration));
    }

    private int GetHuntTargetCount() => Mathf.Clamp(huntTargetMinimum +
        Mathf.Max(0, CurrentWave - 7) / 12, 1, Mathf.Max(1, huntTargetMaximum));

    private IEnumerator SpawnHuntSquad()
    {
        int planned = HuntTargetsRemaining;
        int spawnedCount = 0;
        for (int i = 0; i < planned; i++)
        {
            Enemy target = null;
            for (int attempt = 0; attempt < 8 && target == null; attempt++)
            {
                target = enemySpawner.SpawnEnemyAtPosition(EnemyType.Elite,
                    enemySpawner.GetPlayerRingSpawnPosition(), 0.65f);
                if (target == null) yield return new WaitForSeconds(0.15f);
            }

            if (target != null)
            {
                huntTargets.Add(target);
                spawnedCount++;
            }
            else
                HuntTargetsRemaining = Mathf.Max(0, HuntTargetsRemaining - 1);
        }

        if (spawnedCount == 0)
        {
            // An entirely failed objective spawn must not block the run.
            StartFallbackSurvival();
            yield break;
        }

        int guards = Mathf.Min(8, 3 + planned * 2);
        for (int i = 0; i < guards && HuntTargetsRemaining > 0; i++)
            enemySpawner.SpawnEnemyAtPosition(i % 3 == 0 ? EnemyType.Fast : EnemyType.Normal,
                enemySpawner.GetPlayerRingSpawnPosition(), 0.45f);
        enemySpawner.SetManualSpawning(false);
    }

    private void StartFallbackSurvival()
    {
        CurrentGoal = WaveGoal.Survival;
        currentArchetype = WaveArchetype.Standard;
        currentModifier = WaveModifier.None;
        HuntTargetsRemaining = 0;
        WaveDuration = GetTimedWaveDuration();
        WaveTimeRemaining = WaveDuration;
        enemySpawner.SetManualSpawning(false);
        SpawnCurrentWave();
    }

    // Акцент волны больше не запрещает событие целиком. Раньше волны
    // с акцентом просто не получали событий, а волны без акцента
    // получали их всегда — и «опасные зоны» выпадали из забега
    // целиком, хотя ничто не мешало им сочетаться с обычным
    // событием. Теперь несовместимость решается по типу события
    // внутри WaveEventDirector, а не запретом волны.
    private bool AllowsMidWaveEvent(
        WaveModifier modifier)
    {
        return true;
    }

    private string DescribeModifier(
        WaveModifier modifier)
    {
        return modifier == WaveModifier.None
            ? string.Empty
            : $" + {modifier}";
    }

    // Размер волны. Сырой рост «+N за волну» задаёт длину забега,
    // но сам по себе превращает волну 30 в девяносто мобов и волну
    // 50 в полторы сотни. Поэтому линейный рост сжимается к
    // потолку: короткие волны почти не меняются, длинные упираются
    // в потолок и растут всё медленнее. Поверх сжатия идёт высота
    // слота — так появляются спады и пики, а не ровный поток.
    private int GetEnemyCountForWave(int wave)
    {
        // Общий множитель и тема «Орда» поднимают и потолок сжатия,
        // и сам линейный рост. Равномерное масштабирование обоих
        // сохраняет форму кривой и увеличивает число врагов на волне.
        float multiplier =
            Mathf.Max(enemyCountMultiplier, 0f) *
            Mathf.Max(RunModifierManager.EnemyCountScale, 0f);

        float ceiling =
            Mathf.Max(enemyCountCeiling, 1f) * multiplier;

        float raw =
            (startingEnemies +
            (wave - 1) * enemiesAddedPerWave) * multiplier;

        float compressed =
            ceiling *
            (1f - Mathf.Exp(-raw / ceiling));

        // Линейная надбавка поверх сжатия. Нужна потому, что сжатие
        // почти останавливает рост к потолку, а здоровье врагов
        // продолжает расти на фиксированный процент каждую волну.
        // Без этой надбавки после потолка волны отличались бы только
        // множителем HP, а не размером.
        float ramp =
            1f +
            Mathf.Max(countRampPerWave, 0f) *
            (wave - 1);

        float scaled =
            compressed *
            GetWaveIntensity(wave) *
            WaveDifficulty.GetCountMultiplier(wave) *
            MapMechanicManager.EnemyCountScale *
            ramp;

        // Keep the existing campaign/modifiers, but give the opening waves a
        // denser baseline. Special encounters still use their own spawn rules.
        float openingFloor = 10f + Mathf.Min(Mathf.Max(wave - 1, 0), 4) * 5f +
            Mathf.Min(Mathf.Max(wave - 5, 0) * 1.5f, 14f);
        scaled = Mathf.Max(scaled, openingFloor * Mathf.Max(RunModifierManager.EnemyCountScale, 0f) *
            Mathf.Max(MapMechanicManager.EnemyCountScale, 0f));

        return Mathf.Clamp(
            Mathf.RoundToInt(scaled),
            1,
            Mathf.Max(Mathf.RoundToInt(maxEnemiesPerWave * multiplier), 1)
        );
    }

    private void SpawnBossWave()
    {
        Debug.Log(
            $"========== BOSS WAVE {CurrentWave} =========="
        );

        PlayBossSpawnSound();

        SwitchToBossMusic();

        if (enemySpawner == null)
            return;

        BossData bossProfile = GetBossForWave(CurrentWave);

        // Волна активна, пока босс материализуется и подтягивается прислуга.
        enemySpawner.SetManualSpawning(true);
        StartCoroutine(BossWaveRoutine(bossProfile));
    }

    private IEnumerator BossWaveRoutine(BossData bossProfile)
    {
        if (IsRamDuel && playerHealth != null)
        {
            ramLift = RamLiftArena.Create(playerHealth.transform);
            yield return ramLift.Raise();
            Enemy ram = enemySpawner.SpawnLiftBoss(ramLift.BossStart, bossSpawnInDuration, bossProfile);
            bool spawned = ram != null;
            if (spawned)
            {
                ram.JoinLiftDuel(ramLift);
                ramLift.SetOpponent(ram);
                GameplayJourney.Instance?.Notify(GameplayJourney.T("Направь рывок Тарана в жёлтую опору",
                    "Bait the Ram into a yellow post", "Koçu sarı direğe yönlendir"));
                while (ram != null && !ram.IsDead) yield return null;
            }
            yield return ramLift.Lower();
            ramLift.Close();
            ramLift = null;
            if (spawned)
            {
                enemySpawner.SetManualSpawning(false);
                yield break;
            }
        }

        Vector3 bossPosition = Vector3.zero;
        Enemy boss = null;
        for (int attempt = 0; boss == null; attempt++)
        {
            bossPosition = enemySpawner.GetPlayerRingSpawnPosition();
            boss = enemySpawner.SpawnEnemyAtPosition(EnemyType.Boss, bossPosition,
                bossSpawnInDuration, bossProfile);
            if (boss == null)
            {
                if (attempt == 7) Debug.LogWarning("Boss spawn blocked; retrying until a free position is found.");
                yield return new WaitForSeconds(0.35f);
            }
        }

        // Пауза: игрок видит «ритуал» появления босса, потом выходит прислуга.
        yield return new WaitForSeconds(bossMinionDelay);

        int minionCount =
            Mathf.RoundToInt(
                bossMinionCount *
                Mathf.Max(enemyCountMultiplier, 0f) *
                Mathf.Max(RunModifierManager.EnemyCountScale, 0f)
            );

        for (int i = 0; i < minionCount; i++)
        {
            if (bossDefeated) break;
            enemySpawner.SpawnEnemyAtPosition(
                EnemyType.Normal,
                GetMinionPositionAround(bossPosition)
            );
        }

        enemySpawner.SetManualSpawning(false);
    }

    public BossData GetBossForWave(int wave)
    {
        if (bossRotation == null || bossRotation.Count == 0)
            return null;

        int index = BossCampaign.IndexForWave(wave, EndlessMode);
        return index < bossRotation.Count ? bossRotation[index] : null;
    }

    private static string CoordinatorObjectiveText() => GameplayJourney.T(
        "Уничтожь координатора с золотым камнем в короне", "Eliminate the coordinator with the gold crown jewel",
        "Tacında altın taş olan koordinatörü yok et");

    private IEnumerator SpawnCoordinatorSquad()
    {
        for (int attempt = 0; attempt < 6 && objectiveCoordinator == null; attempt++)
        {
            objectiveCoordinator = enemySpawner.SpawnEnemyAtPosition(EnemyType.Normal,
                enemySpawner.GetPlayerRingSpawnPosition(), 0.6f);
            if (objectiveCoordinator == null) yield return null;
        }
        if (objectiveCoordinator == null)
        {
            StartFallbackSurvival();
            yield break;
        }
        objectiveCoordinator.AssignCoordinator(objective: true);
        Vector3 center = objectiveCoordinator.transform.position;
        for (int i = 0; i < 4; i++)
        {
            Vector3 offset = Quaternion.Euler(0f, i * 90f + 45f, 0f) * Vector3.forward * 3.5f;
            Enemy guard = enemySpawner.SpawnEnemyAtPosition(EnemyType.Normal, center + offset, 0.6f);
            if (guard != null) escort.Add(guard);
        }
        enemySpawner.SetManualSpawning(false);
        GameplayJourney.Instance?.Notify(CoordinatorObjectiveText());
    }

    private void ReleaseEscort()
    {
        objectiveCoordinator = null;
        foreach (Enemy guard in escort)
            if (guard != null) guard.Retreat();
        escort.Clear();
    }

    private void BeginTimedWaveCleanup()
    {
        IsFinishingWave = true;
        cleanupElapsed = 0f;
        cleanupEnemies.Clear();
        enemySpawner?.EndWaveSpawning();
        eventDirector?.OnWaveEnded();
        arenaDynamics?.ClearWave();

        using var snapshot = Enemy.RentAliveSnapshot(out var enemies);
        foreach (Enemy enemy in enemies)
        {
            if (enemy == null || enemy.IsDead) continue;
            if (playerHealth != null && enemy.HasDirectCleanupPath(playerHealth.transform.position, cleanupEnemyDistance))
                cleanupEnemies.Add(enemy);
            else
                enemy.Retreat(animate: true);
        }
    }

    private void RetreatRemainingEnemies()
    {
        using var snapshot = Enemy.RentAliveSnapshot(out var enemies);
        foreach (Enemy enemy in enemies)
            if (enemy != null) enemy.Retreat(animate: true);
        objectiveCoordinator = null;
        escort.Clear();
        huntTargets.Clear();
        HuntTargetsRemaining = 0;

        // A completed objective must not leave stray hostile shots hitting the
        // player during the transition or immediately after the next choice.
        foreach (EnemyProjectile projectile in FindObjectsByType<EnemyProjectile>())
            if (projectile != null) projectile.ReturnToPool();
        foreach (BossAttackZone zone in FindObjectsByType<BossAttackZone>())
            if (zone != null) Destroy(zone.gameObject);
        foreach (MapStrikeZone zone in FindObjectsByType<MapStrikeZone>())
            if (zone != null) Destroy(zone.gameObject);
        foreach (MapLaneSweep zone in FindObjectsByType<MapLaneSweep>())
            if (zone != null) Destroy(zone.gameObject);
        foreach (MapGravityCrater zone in FindObjectsByType<MapGravityCrater>())
            if (zone != null) Destroy(zone.gameObject);
    }

    private void ClearEncounter()
    {
        IsFinishingWave = false;
        cleanupEnemies.Clear();
        arenaDynamics?.ClearWave();
        huntTargets.Clear();
        HuntTargetsRemaining = 0;
        if (objectiveCoordinator != null) objectiveCoordinator.Retreat();
        ReleaseEscort();
        if (ramLift != null) ramLift.Close();
        ramLift = null;
    }

    private Vector3 GetMinionPositionAround(
        Vector3 center)
    {
        Vector2 randomOffset =
            Random.insideUnitCircle * 2.5f;

        return
            center +
            new Vector3(
                randomOffset.x,
                0f,
                randomOffset.y
            );
    }

    public void ContinueAfterUpgrade()
    {
        if (!waitingForNextWave || AwaitingContinuationChoice || !BossCampaign.CanAdvance(CurrentWave, EndlessMode))
            return;
        if (GameplayJourney.Instance != null && GameplayJourney.Instance.ConsumeCacheReward() && upgradeUI != null)
        {
            upgradeUI.Show();
            if (upgradeUI.IsShowing) return;
        }

        Time.timeScale = 1f;

        if (upgradeUI != null)
            upgradeUI.Hide();

        var journey = GameplayJourney.Instance;
        if (journey != null && EndlessMode && JourneyRules.NeedsEndlessChoice(CurrentWave + 1, journey.EndlessThrough))
        {
            int next = CurrentWave + 1;
            var baseBias = RunModifierManager.SpawnBiasType;
            var first = baseBias == RunSpawnBias.Fast ? RunSpawnBias.Tank : RunSpawnBias.Fast;
            var second = baseBias == RunSpawnBias.Ranged ? RunSpawnBias.Tank : RunSpawnBias.Ranged;
            journey.UI.ShowChoice(GameplayJourney.T("НОВЫЙ РУБЕЖ", "NEXT FRONTIER", "YENİ SINIR"),
                GameplayJourney.T("Выбери состав подкреплений на следующие 10 волн. Бонус очков +15%. Условие заменяет предыдущее.",
                    "Choose reinforcements for the next 10 waves. +15% score. This condition replaces the previous one.",
                    "Sonraki 10 dalga için takviyeyi seç. +%15 puan. Bu koşul öncekinin yerini alır."),
                new[] { JourneyUI.BiasName(first), JourneyUI.BiasName(second) },
                choice => { journey.SetEndless(choice == 0 ? first : second, next); ContinueAfterUpgrade(); });
            return;
        }

        waitingForNextWave = false;
        waveCompleteShown = false;

        StartCoroutine(StartNextWaveAfterDelay());
    }

    public void ResolveCampaignChoice(bool continueForRecord)
    {
        if (!AwaitingContinuationChoice || !CampaignCompleted ||
            GameStateManager.Instance == null || GameStateManager.Instance.CurrentState != GameState.Playing)
            return;

        AwaitingContinuationChoice = false;
        if (completionChoice != null) completionChoice.Hide();
        if (continueForRecord)
        {
            EndlessMode = true;
            Time.timeScale = 1f;
            // Keep the normal post-wave upgrade before proceeding to wave 51.
            StartCoroutine(ShowUpgradeAfterWaveComplete());
        }
        else
        {
            GameOverManager results = GameOverManager.Instance;
            if (results == null) results = new GameObject("GameOverManager").AddComponent<GameOverManager>();
            results.WinRun();
        }
    }

}
