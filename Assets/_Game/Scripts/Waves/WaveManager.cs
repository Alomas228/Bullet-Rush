using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public enum WaveGoal
{
    Survival,
    Horde,
    Hunt,
    Coordinator,
    Boss
}

public partial class WaveManager : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private EnemySpawner enemySpawner;
    [SerializeField] private WaveUI waveUI;
    [SerializeField] private UpgradeUI upgradeUI;
    [SerializeField] private WorldStructureGenerator worldGenerator;
    [Tooltip("События посреди волны. Если не назначен — создаётся на этом объекте.")]
    [SerializeField] private WaveEventDirector eventDirector;
    [Tooltip("Источник урона игрока для правила «идеальная волна». Если не назначен — ищется в сцене.")]
    [SerializeField] private PlayerHealth playerHealth;

    [Header("Wave Settings")]
    [Tooltip("Общий множитель количества противников во всех волнах. Умножается последним, поверх сжатия, высоты слота и надбавки, поэтому кривая остаётся той же — растёт только количество. 1 — без изменений, 2 — вдвое больше.")]
    [SerializeField] private float enemyCountMultiplier = 2f;
    [SerializeField] private int startingEnemies = 5;
    [SerializeField] private int enemiesAddedPerWave = 3;

    [Header("Intensity Curve")]
    [Tooltip("Мягкий потолок размера волны. Сырой рост «+N за волну» сжимается к этому потолку: короткие волны почти не меняются, длинные упираются в него и растут всё медленнее. Без этого волна 30 — это девяносто мобов разом.")]
    [SerializeField] private float enemyCountCeiling = 85f;
    [Tooltip("Жёсткий потолок: больше этого врагов в одну волну не выпускается никогда. Страховка от бесконечной волны, если потолок сжатия выставлен неверно.")]
    [SerializeField] private int maxEnemiesPerWave = 110;
    [Tooltip("Дополнительный линейный множитель размера с номером волны. Нужен потому, что здоровье врагов растёт на фиксированный процент за волну и никогда не останавливается, а количество упирается в потолок сжатия. Без этого множителя после ~20 волны сложность держалась бы только на HP, и волны переставали бы отличаться друг от друга.")]
    [SerializeField] private float countRampPerWave = 0.008f;

    [Header("Timed Waves")]
    [SerializeField, Min(1f)] private float openingWaveDuration = 30f;
    [SerializeField, Min(1f)] private float lateWaveDuration = 45f;
    [SerializeField, Min(1)] private int durationRampWaves = 15;
    [SerializeField, Min(0f)] private float hordeExtraDuration = 5f;
    [SerializeField, Min(0f)] private float finalSpawnQuietTime = 3f;
    [SerializeField, Min(1)] private int huntTargetMinimum = 2;
    [SerializeField, Min(1)] private int huntTargetMaximum = 3;

    [Header("Wave Modifiers")]
    [Tooltip("С какой волны включаются модификаторы. Раньше игрок ещё не знает базовые типы врагов — акценты только мешают учиться.")]
    [SerializeField] private int minModifierWave = 5;
    [Tooltip("Шанс, что «спокойный» слот цикла получит модификатор. Ниже 0.5 — чтобы больше половины волн оставались обычными.")]
    [Range(0f, 1f)]
    [SerializeField] private float extraModifierChance = 0.35f;
    [Tooltip("Сколько последних акцентов помнить, чтобы не ставить тот же дважды подряд и не повторять слишком часто. 2-4 — компромисс: узнаваемый шаблон ломается, но игрок всё ещё ждёт акцент на «тяжёлых» слотах.")]
    [Range(1, 6)]
    [SerializeField] private int modifierMemoryLength = 3;
    [Tooltip("Минимальный зазор (в волнах) между тяжёлыми акцентами — «охота на элиту», «мины» и «последний рубеж». Не даёт двум самым дорогим ситуациям идти одна за другой.")]
    [Range(1, 5)]
    [SerializeField] private int heavyModifierCooldown = 2;

    [Header("Boss Spawning")]
    [Tooltip("Пять профилей: волны 10, 20, 30, 40, 50. Без повторной ротации.")]
    [SerializeField] private List<BossData> bossRotation =
        new List<BossData>();
    [Tooltip("Пауза между выходом босса и его прислугой.")]
    [SerializeField] private float bossMinionDelay = 1.2f;
    [Tooltip("Сколько прислуги выходит вместе с боссом.")]
    [SerializeField] private int bossMinionCount = 5;
    [Tooltip("Длительность «материализации» босса (окно неуязвимости и интро).")]
    [SerializeField] private float bossSpawnInDuration = 1.2f;

    [Header("Timing")]
    [Tooltip("Баннер «WAVE N» обычной волны. Короткий: за ним сразу идёт бой, без «подготовки» и отсчёта.")]
    [SerializeField] private float waveDisplayTime = 0.75f;
    [Tooltip("Заставка первой волны — вступление в забег, поэтому чуть дольше обычного.")]
    [SerializeField] private float firstWaveDisplayTime = 1f;
    [Tooltip("Заставка перед боссом. Должна ощущаться как отдельный момент.")]
    [SerializeField] private float bossWaveDisplayTime = 1.6f;
    [Tooltip("Экран «ПОДГОТОВКА». Показывается только на первой волне и перед боссом.")]
    [SerializeField] private float prepareTime = 0.5f;
    [Tooltip("Длительность одной цифры отсчёта. Тоже только первая волна и босс.")]
    [SerializeField] private float countdownStepTime = 0.6f;
    [Tooltip("Пауза между «WAVE COMPLETE» и окном выбора улучшения.")]
    [SerializeField] private float waveCompleteDisplayTime = 0.6f;
    [Tooltip("Та же пауза после победы над боссом — кульминация забега, её можно подержать дольше.")]
    [SerializeField] private float bossWaveCompleteDisplayTime = 1.4f;
    [Tooltip("Пауза после выбора улучшения перед началом следующей волны.")]
    [SerializeField] private float postUpgradeDelay = 0.35f;
    [Tooltip("Сколько ждать перестройки арены между волнами, прежде чем начать спавн врагов. Время уходит на исчезновение старых блоков и вырастание новых — без него игрок увидел бы пустую площадку.")]
    [SerializeField] private float structureTransitionWait = 1.2f;
    [Tooltip("Потолок ожидания перестройки. Страховка: если генерация зависнет, волна всё равно начнётся.")]
    [SerializeField] private float structureTransitionTimeout = 4f;

    public int CurrentWave { get; private set; }
    public bool IsWaveActive => waveActive && !waitingForNextWave;
    public EnemySpawner Spawner => enemySpawner;
    public int BossesDefeated { get; private set; }
    public bool CampaignCompleted { get; private set; }
    public bool EndlessMode { get; private set; }
    public bool AwaitingContinuationChoice { get; private set; }
    public WaveGoal CurrentGoal { get; private set; }
    public float WaveDuration { get; private set; }
    public float WaveTimeRemaining { get; private set; }
    public int HuntTargetsRemaining { get; private set; }
    public bool IsWaveComplete => waitingForNextWave;
    public bool IsTimedWave => CurrentGoal == WaveGoal.Survival || CurrentGoal == WaveGoal.Horde;
    [SerializeField, Min(1f)] private float cleanupEnemyDistance = 11f;
    [SerializeField, Min(2f)] private float cleanupTimeLimit = 7f;
    public bool IsFinishingWave { get; private set; }
    public int CleanupEnemiesRemaining => cleanupEnemies.Count;
    private readonly List<Enemy> cleanupEnemies = new List<Enemy>();
    private float cleanupElapsed;
    private readonly HashSet<Enemy> huntTargets = new HashSet<Enemy>();
    private bool coordinatorDefeated;
    private bool bossDefeated;
    private CampaignCompletionUI completionChoice;
    private ArenaDynamics arenaDynamics;
    private Enemy objectiveCoordinator;
    private readonly List<Enemy> escort = new List<Enemy>(4);
    private RamLiftArena ramLift;
    public bool HasCoordinatorObjective => objectiveCoordinator != null && !objectiveCoordinator.IsDead;

    private bool IsRamDuel => CurrentWave == BossCampaign.Interval &&
        GetBossForWave(CurrentWave) != null && GetBossForWave(CurrentWave).CanDash;

    /// <summary>
    /// Сколько врагов ещё предстоит увидеть: живые на поле плюс те,
    /// кого спавнер ещё выпустит (включая отложенную элиту и
    /// финальную пачку «последнего рубежа»). Нужен игроку, чтобы
    /// понимать, когда волна действительно закончится, а не когда
    /// на экране временно опустело.
    /// </summary>
    public int EnemiesLeft
    {
        get
        {
            int pending =
                enemySpawner != null
                    ? enemySpawner.PendingSpawnCount
                    : 0;

            return pending + Enemy.AliveCount;
        }
    }

    // Последние выданные акценты. Нужны, чтобы не повторять один и
    // тот же акцент и не ставить тяжёлые ситуации впритык.
    private readonly List<WaveModifier> recentModifiers =
        new List<WaveModifier>();

    // Номер волны, на которой последний раз выдался тяжёлый акцент.
    // Память акцентов хранит только сами акценты, а для передышки
    // между тяжёлыми нужен ещё и порядковый номер волны.
    private int lastHeavyModifierWave = int.MinValue;

    private WaveArchetype currentArchetype =
        WaveArchetype.Standard;

    private WaveModifier currentModifier =
        WaveModifier.None;

    private WaveApproach currentApproach =
        WaveApproach.Surround;
    private WaveApproach lastWaveApproach =
        WaveApproach.Surround;

    private bool waveActive;
    private bool waitingForNextWave;
    private bool gameStarted;
    private bool waveCompleteShown;
    private bool initialized;

    // Для какой волны арена уже собрана. Нужна, чтобы не перестраивать
    // мир повторно на первой волне после анимированной подготовки
    // обучения (та же раскладка, только уже выросшая).
    private int generatedWorldWave = -1;
    private GameMap preparedWorldMap;

    private EnvironmentController cachedEnvironment;

    public bool IsPreparingSelectedMap =>
        worldGenerator != null && worldGenerator.IsGenerating;

    // Получал ли игрок урон в текущей волне. Лечение до максимума
    // больше не выдаёт волну за идеальную, как делала проверка
    // CurrentHealth >= MaxHealth.
    private bool tookDamageThisWave;

    private void Awake()
    {
        // The profile and journal belong to both menus, even when PvE waves are disabled.
        gameObject.AddComponent<GameplayJourney>().Bind(this);
    }

    private void Start()
    {
        InitializeForPve();
    }

    public void ActivateForPve()
    {
        enabled = true;
        InitializeForPve();

        if (initialized && !GameModeManager.IsPvp &&
            GameStateManager.Instance != null &&
            GameStateManager.Instance.CurrentState == GameState.Playing &&
            !gameStarted)
        {
            gameStarted = true;
            BeginRun();
        }
    }

    public void DeactivateForPvp()
    {
        ClearEncounter();
        gameStarted = false;
        waveActive = false;
        waitingForNextWave = false;
        waveCompleteShown = false;
        generatedWorldWave = -1;
        preparedWorldMap = null;
        StopAllCoroutines();

        if (enemySpawner != null)
            enemySpawner.StopSpawnQueue();

        using var snapshot = Enemy.RentAliveSnapshot(out var enemies);
        for (int i = 0; i < enemies.Count; i++)
        {
            if (enemies[i] != null)
            {
                enemies[i].gameObject.SetActive(false);
                Destroy(enemies[i].gameObject);
            }
        }

        EnemyProjectile[] projectiles = FindObjectsByType<EnemyProjectile>(
            FindObjectsInactive.Include
        );
        for (int i = 0; i < projectiles.Length; i++)
        {
            if (projectiles[i] != null && projectiles[i].gameObject.activeInHierarchy)
                projectiles[i].ReturnToPool();
        }

        if (waveUI != null)
            waveUI.Hide();
    }

    private void InitializeForPve()
    {
        if (initialized || GameModeManager.IsPvp)
        {
            if (GameModeManager.IsPvp)
                enabled = false;
            return;
        }

        initialized = true;
        Enemy.OnEnemyKilled += HandleCampaignBossKilled;
        gameObject.AddComponent<BossCampaignProgressUI>().Bind(this);

        if (waveUI != null)
            waveUI.Hide();

        if (upgradeUI == null)
            upgradeUI = FindAnyObjectByType<UpgradeUI>();

        if (eventDirector == null)
            eventDirector =
                gameObject.AddComponent<WaveEventDirector>();

        eventDirector.Initialize(enemySpawner, waveUI);

        cachedEnvironment =
            FindAnyObjectByType<EnvironmentController>();

        if (worldGenerator == null)
            worldGenerator = FindAnyObjectByType<WorldStructureGenerator>();

        if (cachedEnvironment != null)
            cachedEnvironment.OnMapChanged += HandleMapChanged;

        if (playerHealth == null)
            playerHealth = FindAnyObjectByType<PlayerHealth>();

        if (playerHealth != null)
            playerHealth.OnDamaged += HandlePlayerDamaged;

        if (GameStateManager.Instance != null)
        {
            GameStateManager.Instance.OnGameStateChanged += HandleStateChanged;

            if (GameStateManager.Instance.CurrentState == GameState.Playing && !gameStarted)
            {
                gameStarted = true;
                BeginRun();
            }
        }

        if (!gameStarted)
            PrepareSelectedMapWorld();
    }

    private void OnDestroy()
    {
        ClearEncounter();
        Enemy.OnEnemyKilled -= HandleCampaignBossKilled;
        if (GameStateManager.Instance != null)
            GameStateManager.Instance.OnGameStateChanged -= HandleStateChanged;

        if (cachedEnvironment != null)
            cachedEnvironment.OnMapChanged -= HandleMapChanged;

        if (playerHealth != null)
            playerHealth.OnDamaged -= HandlePlayerDamaged;
    }

    private void HandlePlayerDamaged(float damage)
    {
        tookDamageThisWave = true;
    }

    private void HandleStateChanged(GameState state)
    {
        if (state == GameState.Playing && !gameStarted)
        {
            if (GameModeManager.IsPvp)
                return;

            gameStarted = true;

            BeginRun();
        }
        else if (state == GameState.Menu)
        {
            ClearEncounter();
            CurrentWave = 0;
            CurrentGoal = WaveGoal.Survival;
            WaveDuration = WaveTimeRemaining = 0f;
            BossesDefeated = 0;
            CampaignCompleted = false;
            EndlessMode = false;
            tookDamageThisWave = false;
            AwaitingContinuationChoice = false;
            if (completionChoice != null) completionChoice.Hide();
            gameStarted = false;
            waveActive = false;
            waitingForNextWave = false;
            waveCompleteShown = false;
            generatedWorldWave = -1;
            preparedWorldMap = null;
            currentModifier = WaveModifier.None;

            // Память акцентов обнуляется вместе с забегом: иначе
            // второй забег начинался бы с запретов, оставшихся от
            // первого, и первые волны шли без акцентов.
            recentModifiers.Clear();
            lastHeavyModifierWave = int.MinValue;

            StopAllCoroutines();

            if (eventDirector != null)
                eventDirector.ResetRun();

            if (RunModifierManager.Instance != null)
                RunModifierManager.Instance.ResetRun();

            if (MapMechanicManager.Instance != null)
                MapMechanicManager.Instance.ResetRun();

            if (enemySpawner != null)
                enemySpawner.StopSpawnQueue();

            if (waveUI != null)
                waveUI.Hide();

            if (upgradeUI != null)
                upgradeUI.Hide();
        }
    }

    private void Update()
    {
        if (!waveActive || waitingForNextWave || Time.timeScale <= 0f)
            return;

        if (GameStateManager.Instance != null
            && GameStateManager.Instance.CurrentState != GameState.Playing)
            return;

        // Волна считается пройденной только когда исчерпана очередь спавна
        // И все заспавненные враги мертвы. При растянутом спавне нельзя
        // полагаться только на счётчик живых.
        bool spawnerBusy =
            enemySpawner != null &&
            (enemySpawner.IsSpawning || enemySpawner.HasPendingReinforcements);

        if (IsTimedWave)
        {
            WaveTimeRemaining = Mathf.Max(0f, WaveTimeRemaining - Time.deltaTime);
            if (WaveTimeRemaining > 0f) return;
            if (!IsFinishingWave)
                BeginTimedWaveCleanup();
            cleanupElapsed += Time.deltaTime;
            cleanupEnemies.RemoveAll(enemy => enemy == null || enemy.IsDead);
            if (cleanupElapsed < 1.7f ||
                (cleanupEnemies.Count > 0 && cleanupElapsed < Mathf.Max(1.7f, cleanupTimeLimit)))
                return;
        }
        else if (CurrentGoal == WaveGoal.Hunt)
        {
            if (spawnerBusy || HuntTargetsRemaining > 0) return;
        }
        else if (CurrentGoal == WaveGoal.Coordinator)
        {
            if (spawnerBusy || !coordinatorDefeated) return;
        }
        else if (CurrentGoal == WaveGoal.Boss)
        {
            if (!bossDefeated || ramLift != null || spawnerBusy) return;
        }

        {
            waitingForNextWave = true;
            waveActive = false;
            if (!IsFinishingWave)
            {
                arenaDynamics?.ClearWave();
                enemySpawner?.EndWaveSpawning();
                eventDirector?.OnWaveEnded();
            }
            IsFinishingWave = false;
            cleanupEnemies.Clear();

            RetreatRemainingEnemies();

            if (waveCompleteShown)
                return;

            waveCompleteShown = true;

            PlayWaveCompleteSound();

            // ============================================
            // LEADERBOARD METRICS
            // ============================================
            // Идеальная волна — та, в которой игрок не получил урона.
            // Проверка по текущему здоровью ошибочно засчитывала волну
            // после лечения регеном или подбора.
            bool wasPerfect =
                playerHealth == null || !tookDamageThisWave;

            RunMetrics metrics =
                FindAnyObjectByType<RunMetrics>();
            if (metrics != null)
            {
                metrics.OnWaveCleared(wasPerfect);
            }

            // Той же волной кормятся достижения: номер волны и признак
            // Perfect Wave. Событие шлём независимо от RunMetrics, чтобы
            // достижения не зависели от наличия метрик в сцене.
            AchievementEvents.RaiseWaveCleared(CurrentWave, wasPerfect);

            if (BossCampaign.ShouldOfferContinuation(CurrentWave, BossesDefeated, CampaignCompleted))
            {
                CampaignCompleted = true;
                if (PauseManager.Instance != null && PauseManager.Instance.IsPaused)
                    PauseManager.Instance.ResumeGame();
                AwaitingContinuationChoice = true;
                Time.timeScale = 0f;
                if (completionChoice == null)
                    completionChoice = gameObject.AddComponent<CampaignCompletionUI>();
                completionChoice.Show(this);
                return;
            }

            if (waveUI != null)
            {
                waveUI.ShowWaveComplete(IsBossWave(CurrentWave) ? bossWaveCompleteDisplayTime : waveCompleteDisplayTime);

                StartCoroutine(ShowUpgradeAfterWaveComplete());
            }
            else if (upgradeUI != null)
            {
                upgradeUI.Show(CurrentWave, IsBossWave(CurrentWave));
                if (!upgradeUI.IsShowing) ContinueAfterUpgrade();
            }
            else
            {
                Debug.LogWarning(
                    "WaveManager: UpgradeUI is not assigned."
                );

                ContinueAfterUpgrade();
            }
        }
    }

    private IEnumerator ShowUpgradeAfterWaveComplete()
    {
        yield return new WaitForSeconds(
            IsBossWave(CurrentWave)
                ? bossWaveCompleteDisplayTime
                : waveCompleteDisplayTime
        );

        if (waveUI != null)
            waveUI.Hide();

        if (upgradeUI != null)
        {
            upgradeUI.Show(CurrentWave, IsBossWave(CurrentWave));
            if (!upgradeUI.IsShowing) ContinueAfterUpgrade();
        }
        else
        {
            Debug.LogWarning(
                "WaveManager: UpgradeUI is not assigned."
            );

            ContinueAfterUpgrade();
        }
    }

    // =========================================================
    // RUN / TUTORIAL ENTRY POINTS
    // =========================================================

    // Первый запуск забега: сброс статистики и старт первой волны —
    // либо сразу, либо через обучение, если оно ещё не пройдено.
    private void BeginRun()
    {
        if (GameOverManager.Instance != null)
            GameOverManager.Instance.ResetForNewRun();
        // Ачивки сбрасывают внутризабеговый прогресс на старте.
        AchievementManager.EnsureExists();
        AchievementEvents.RaiseRunStarted();

        CurrentWave = 0;
        BossesDefeated = 0;
        CampaignCompleted = false;
        EndlessMode = false;
        AwaitingContinuationChoice = false;
        if (completionChoice != null) completionChoice.Hide();

        if (ScoreManager.Instance != null)
        {
            ScoreManager.Instance.ResetRunStats();
        }

        // Тема забега разыгрывается на его старте, до первой волны и
        // до спавна врагов, чтобы все успели прочитать множители.
        RunModifierManager.EnsureExists().RollForRun();

        // Механика карты — детерминирована выбранной локацией. Ставится
        // здесь же, чтобы враги и спавнер видели её с первой волны.
        MapMechanicManager.EnsureExists().BeginRun(GetCurrentMap());
            
        // LEADERBOARD: сброс и старт метрик
        RunMetrics metrics = FindAnyObjectByType<RunMetrics>();
        if (metrics != null)
        {
            metrics.ResetAll();
            metrics.StartRun();
        }

        // Обучение перехватывает запуск: волна стартует сама,
        // когда игрок дошёл до конца туториала (StartFirstWave).
        if (TutorialManager.Instance != null &&
            TutorialManager.Instance.BeginTutorial())
        {
            return;
        }

        StartCoroutine(StartWaveSequence());
    }

    /// <summary>
    /// Запускает первую волну после завершения обучения.
    /// </summary>
    public void StartFirstWave()
    {
        if (CurrentWave != 0)
            return;

        // Если мы вышли в меню и вернулись (обучение повторно не запускается),
        // тоже стартуем забег для достижений.
        AchievementManager.EnsureExists();
        AchievementEvents.RaiseRunStarted();

        // Статистика обнуляется заново: убийства во время
        // обучения не должны идти в счёт забега.
        if (ScoreManager.Instance != null){
            ScoreManager.Instance.ResetRunStats();
        }

        // LEADERBOARD: старт метрик после обучения
        RunMetrics metrics = FindAnyObjectByType<RunMetrics>();
        if (metrics != null)
        {
            metrics.StartRun();
        }

        StartCoroutine(StartWaveSequence());
    }

    /// <summary>
    /// Строит арену для первой волны заранее — во время обучения,
    /// чтобы игрок сражался не на пустом поле. Geометрия привязана
    /// к текущей карте и номеру первой волны, поэтому пересборка
    /// на старте забега даёт ту же раскладку.
    /// </summary>
    public void PrepareTutorialWorld()
    {
        if (worldGenerator == null)
            return;

        if (generatedWorldWave == 1)
            return;

        int mapSeed = GetCurrentMapSeed();

        // Здесь анимация нужна: игрок ещё в обучении, блоки
        // появляются цепочкой и показывают, что арена живая.
        // Seed совпадает с формулой RebuildForWave, поэтому на
        // первой волне раскладка не перестроится.
        worldGenerator.GenerateAnimated(mapSeed, 1);
        generatedWorldWave = 1;
    }

    public void PrepareSelectedMapWorld()
    {
        if (GameModeManager.IsPvp ||
            GameStateManager.Instance == null ||
            GameStateManager.Instance.CurrentState != GameState.Menu ||
            cachedEnvironment == null ||
            cachedEnvironment.IsTransitioning ||
            cachedEnvironment.IsRestoringRuntimeMap)
        {
            return;
        }

        if (worldGenerator == null)
            worldGenerator = FindAnyObjectByType<WorldStructureGenerator>();

        if (worldGenerator == null || cachedEnvironment.CurrentMap == null)
            return;

        GameMap map = cachedEnvironment.CurrentMap;
        worldGenerator.ApplyTheme(map);

        if (cachedEnvironment.IsMenuWorldPrepared(map))
        {
            preparedWorldMap = map;
            generatedWorldWave = 1;
            return;
        }

        if (worldGenerator.TryRestoreSceneReloadSnapshot(map))
        {
            preparedWorldMap = map;
            generatedWorldWave = 1;
            return;
        }

        if (preparedWorldMap == map)
        {
            if (!worldGenerator.IsGenerating)
                generatedWorldWave = 1;
            return;
        }

        worldGenerator.GenerateAnimated(map.layoutSeed, 1);
        preparedWorldMap = map;
        generatedWorldWave = 1;
    }

    private void HandleMapChanged(GameMap map)
    {
        if (cachedEnvironment != null && cachedEnvironment.IsMenuWorldPrepared(map))
        {
            preparedWorldMap = map;
            generatedWorldWave = 1;
            return;
        }

        preparedWorldMap = null;

        if (map != null && worldGenerator != null)
            worldGenerator.ApplyTheme(map);

        PrepareSelectedMapWorld();
    }

    // Seed геометрии арены берётся из текущей карты: у каждого
    // биома своя конфигурация блоков. Номер волны добавляется
    // поверх, поэтому внутри карты раскладка меняется.
    private int GetCurrentMapSeed()
    {
        if (cachedEnvironment == null)
            cachedEnvironment =
                FindAnyObjectByType<EnvironmentController>();

        if (cachedEnvironment != null &&
            cachedEnvironment.CurrentMap != null)
        {
            return cachedEnvironment.CurrentMap.layoutSeed;
        }

        return worldGenerator != null
            ? worldGenerator.BaseSeed
            : -1;
    }

    /// <summary>Карта, выбранная в данный момент на панели «Карты».</summary>
    private GameMap GetCurrentMap()
    {
        if (cachedEnvironment == null)
            cachedEnvironment =
                FindAnyObjectByType<EnvironmentController>();

        return cachedEnvironment != null
            ? cachedEnvironment.CurrentMap
            : null;
    }

}
