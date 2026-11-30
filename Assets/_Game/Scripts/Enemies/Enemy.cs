using UnityEngine;
using System.Collections.Generic;

public partial class Enemy : MonoBehaviour
{
    [Header("Enemy Data")]
    [SerializeField] private EnemyData enemyData;

    [Header("Boss Data")]
    [SerializeField] private BossData bossData;

    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private GameObject enemyProjectilePrefab;
    [SerializeField] private Transform attackPoint;
    [SerializeField] private EnemySpawner enemySpawner;
    [SerializeField] private GameObject bossAttackZonePrefab;

    [Header("Damage Numbers")]
    [Tooltip("Префаб числа урона. Сам объект больше не инстанцируется на каждое попадание: DamageNumberSystem берёт его как образец вида и держит пул таких же под общим экранным канвасом.")]
    [SerializeField] private GameObject damageNumberPrefab;

    [Header("HP Bar")]
    [Tooltip("Вид полосы HP над мобом. Появляется после первого урона и держится до смерти моба. Настройки свои у каждого префаба.")]
    [SerializeField] private EnemyHealthBarSettings healthBar = new EnemyHealthBarSettings();

    [Header("Navigation")]
    [Tooltip("Дальность проверки препятствия перед движением.")]
    [SerializeField] private float obstacleProbeDistance = 1.2f;
    [Tooltip("Минимальный запас до стены при обходе.")]
    [SerializeField] private float obstaclePadding = 0.75f;
    [Tooltip("Подъём точки, из которой пускаются лучи (чтобы не цеплять собственный коллайдер).")]
    [SerializeField] private float rayHeight = 0.5f;
    [Tooltip("Скорость поворота (градусов в секунду).")]
    [SerializeField] private float rotationSpeed = 360f;
    [Tooltip("Как далеко смотрим по бокам, чтобы выбрать сторону обхода с большим зазором.")]
    [SerializeField] private float clearanceProbeDistance = 4f;
    [Tooltip("Насколько движение при обходе идёт вдоль стены (касательная), а не поперёк желаемого направления.")]
    [SerializeField] private float dodgeSteer = 0.85f;
    [Tooltip("Сколько секунд держим выбранную сторону обхода, чтобы не дёргаться от стены к стене.")]
    [SerializeField] private float sideMemoryTime = 0.4f;
    [Tooltip("Сколько кадров подряд путь должен быть свободен, чтобы выйти из обхода и довернуть за угол.")]
    [SerializeField] private int clearFramesToExit = 3;

    [Header("Knockback")]
    [Tooltip("Насколько попадание сбивает моба с разгона: 0 — не сбивает совсем, 1 — почти полная остановка. Действует в связке с сопротивлением из EnemyData.")]
    [Range(0f, 1f)]
    [SerializeField] private float knockbackSlowdown = 0.75f;
    [Tooltip("С какой скоростью моб возвращается к обычному бегу после попадания. Больше — разгоняется быстрее.")]
    [SerializeField] private float knockbackRecovery = 6f;
    [Tooltip("Как быстро гаснет сама отдача. Больше — короче откат назад, меньше — длиннее и мягче.")]
    [SerializeField] private float knockbackDamping = 9f;
    [Tooltip("Потолок скорости отдачи: залп из десятка пуль не должен уносить моба через полкарты.")]
    [SerializeField] private float knockbackMaxSpeed = 3f;

    [Header("Performance")]
    [Tooltip("Как часто обновлять дорогую проверку обхода препятствий.")]
    [SerializeField] private float navigationUpdateInterval = 0.05f;
    [Tooltip("Как часто проверять пересечение врага со структурами и игроком.")]
    [SerializeField] private float structureResolveInterval = 0.04f;
    [Tooltip("Скорость плавного досъезда к точке выталкивания — убирает скачки при редком разрешении пересечений.")]
    [SerializeField] private float resolveSlideSpeed = 6f;
    [Tooltip("Как часто проверять линию огня у дальних врагов.")]
    [SerializeField] private float lineOfSightCheckInterval = 0.10f;
    [Tooltip("Как часто дальник пересматривает, есть ли рядом танк, который его прикрывает.")]
    [SerializeField] private float supportCheckInterval = 0.25f;

    private float currentHealth;

    private int currentWave = 1;
    private float scaledMaxHealth;
    private float scaledDamageMultiplier = 1f;

    // Множители темы забега (RunModifier). Кэшируются один раз при
    // спавне: за жизнь моба тема не меняется, а спрашивать менеджер
    // каждый кадр в движении дороже.
    private float runHealthMultiplier = 1f;
    private float runDamageMultiplier = 1f;
    private float runSpeedMultiplier = 1f;

    private float contactDamageTimer;
    private float attackTimer;
    private float abilityTimer;
    private float summonTimer;

    // Boss signature attacks use a visible windup rather than firing on
    // the same frame their cooldown expires.
    private float bossDashTimer;
    private bool bossDashWindup;
    private bool bossDashing;
    private RamLiftArena liftArena;
    private float ramStunnedUntil;
    private bool followupCharge;
    private bool RamStunned => liftArena != null && Time.time < ramStunnedUntil;

    internal void JoinLiftDuel(RamLiftArena arena)
    {
        liftArena = arena;
        bossDashTimer = 0.35f;
    }
    private float bossDashRemainingTime;
    private float bossDashRemainingDistance;
    private float bossDashTargetDistance;
    private Vector3 bossDashDirection;
    private bool bossFanWindup;
    private Vector3 bossFanDirection;
    private int bossFanProjectileCount;
    private float bossFanSpread;
    private float bossFanDamage;

    // Состояние рывка быстрых врагов.
    private bool isDashing;
    private float dashTimer;
    private float dashRemainingTime;
    private Vector3 dashDirection;

    // Замах перед рывком. Без него быстрый враг просто разгоняется
    // без предупреждения, и реакция выглядит как «моб сам по себе
    // ускорился». Здесь это честное окно, за которое игрок успевает
    // отойти или поставить между собой препятствие.
    private bool dashWindup;
    private float dashWindupRemainingTime;
    private float dashWindupTotalTime;
    private Vector3 dashWindupDirection;

    // Фугас. Вся жизнь — приближение → замах → детонация. Замах обязан
    // читаться: фугас замирает и светится, иначе взрыв из-за угла
    // выглядел бы случайной смертью.
    private bool bombFuseActive;
    private float bombFuseRemainingTime;
    private float bombFuseTotalTime;
    private float blastRadius = 4f;
    private float blastDamage = 60f;
    private float blastWarning = 0.7f;

    // Роль и редкий вариант. Сами роли не хранятся в ассете: это
    // честные множители поверх EnemyData, которые двигают поведение,
    // а не характеристики (никакой накрутки HP).
    private EnemyVariant variant = EnemyVariant.None;
    private float moveSpeedMultiplier = 1f;
    private float flankAngle;
    private float flankRetargetInterval = 1.6f;
    private float interceptLead;
    private float maxInterceptDistance;
    private float flankTimer;
    private int flankSide = 1;
    private float flankAmount = 1f;
    private float dashCooldownMultiplier = 1f;
    private float dashRange = 6f;
    private float dashWindupSpeedScale = 0.25f;
    private float dashTelegraphCrouch = 0.3f;

    // Дальник: держит дистанцию, отходит, переставляется, телеграфирует выстрел.
    private float preferredDistance;
    private float retreatDistance;
    private float retreatSpeedScale = 0.9f;
    private float repositionInterval = 2.2f;
    private float repositionArcDegrees = 60f;
    private float attackTelegraphCrouch = 0.18f;
    private float rangedAttackRateMultiplier = 1f;
    private float repositionTimer;
    private Vector3 repositionTarget;
    private bool hasRepositionTarget;
    private bool attackTelegraphActive;
    private float attackTelegraphRemainingTime;
    private float attackTelegraphTotalTime;
    private float supportCheckTimer;
    private bool hasTankSupport;
    private float tankSupportAttackRateMultiplier = 1f;

    // Танк: ищет ближайшего дальника и встаёт между ним и игроком.
    private float supportRadius;

    // Два разных расстояния, и их важно не путать:
    // braceRange — насколько далеко перед СОЮЗНИКОМ встать (экран);
    // braceStopRange — на каком расстоянии от ИГРОКА остановиться.
    private float braceRange;
    private float braceStopRange;
    private float allySearchInterval = 0.5f;
    private float allySearchTimer;
    private Enemy escortedAlly;

    // Приоритет цели. В игре с одним игроком выбирать «кого бить»
    // не из чего, поэтому приоритет выражен иначе: моб, у которого
    // есть роль в связке, на гибели союзника по этой роли бросает
    // свою позицию и идёт в ту точку. Это единственный выбор цели,
    // который тут вообще возможен, и он честно читается: убили
    // дальника — танк отошёл от экрана и пошёл туда.
    private float allyRevengeRadius;
    private float allyRevengeTime = 2.5f;
    private float revengeTimer;
    private Vector3 revengePosition;
    private EnemyType roleAllyType = EnemyType.Boss;
    private bool hasRoleAllyType;

    // Элита: базовая волна уходит от игрока, агрессивный вариант — под него.
    private float abilityCooldownMultiplier = 1f;
    private float abilityDpsMultiplier = 1f;
    private bool abilityTargetsPlayerPosition;

    private PlayerController playerController;

    // Живые враги одним списком. Нужен дальникам и танкам, чтобы
    // находить друг друга (экран и поддержка), и не делает лишних
    // FindObject каждый кадр. Обход идёт раз в 0.2-0.5 секунды.
    private static readonly List<Enemy> aliveEnemies =
        new List<Enemy>(128);

    // Павшие мобы. Живой реестр выше нужен, чтобы найти союзника,
    // а этот — чтобы узнать, что союзника только что убили. И то и
    // другое держится на тех же тиках, что уже были (2-4 Гц), без
    // нового поиска по сцене.
    private struct FallenAlly
    {
        public Vector3 position;
        public float time;
        public EnemyType type;
    }

        private static readonly List<FallenAlly> fallenEnemies =
        new List<FallenAlly>(32);

    // Сколько секунд павший союзник ещё «значим» для мобов, которые
    // на него реагируют. Дольше держать не нужно: за это время
    // волна всё равно дойдёт до следующей точки, и моб вернётся
    // в роль раньше, чем список успит заполниться.
    private const float fallenMemoryTime = 3f;

    // Подкраска варианта идёт через копию материала, а не через
    // MaterialPropertyBlock. Любой PropertyBlock выводит рендерер
    // из SRP Batcher, а у мобов он один на весь объект: 38 живых
    // мобов в поле — это 38 отдельных draw call вместо одного
    // батча на тип. Копий мало и они общие: по одной на пару
    // (материал префаба, вариант), всего 5 типов × 5 вариантов.
    private static readonly int BaseColorId =
        Shader.PropertyToID("_BaseColor");

    private static readonly int LegacyColorId =
        Shader.PropertyToID("_Color");

    // material.GetInstanceID() + вариант. Вариант нужен в ключе,
    // иначе первая же подкраска закэширует цвет для всех.
    private static readonly Dictionary<(Material material, EnemyVariant variant, MapMechanic mechanic, Color tint), Material> variantMaterialCache = new(32);

    private int aliveRegistryIndex = -1;
    private static EnemySpawner cachedSpawner;

    private Vector3 baseScale = Vector3.one;
    private Renderer variantRenderer;
    private Material baseVariantMaterial;

    // Отдача от попадания. Это не смещение и не импульс физики,
    // а скорость, которую каждый кадр добавляем к позиции и
    // экспоненциально гасим. Разгон при этом умножается на
    // knockbackSpeedScale, поэтому моб не улетает, а сначала
    // сбавляет, потом снова разгоняется к игроку.
    private Vector3 knockbackVelocity;
    private float knockbackSpeedScale = 1f;

    private Collider selfCollider;
    private Rigidbody cachedRigidbody;
    private PlayerHealth playerHealth;

    // Точка плавного выталкивания, к которой враг досъезжает каждый кадр.
    private Vector3 resolveSlideTarget;
    private bool hasResolveSlideTarget;
    private Collider playerCollider;

    private EnemyType cachedEnemyType;
    private bool isBoss;

    // Поиск игрока (страховка) идёт не чаще раза в это время.
    private float nextPlayerSearchTime;

    // Состояние обхода препятствий.
    private int avoidSide;
    private float avoidSideTimer;
    private int clearFrames;

    // Expensive physics checks are rate-limited; movement still runs every frame.
    private float navigationTimer;
    private float structureResolveTimer;
    private float lineOfSightTimer;
    private Vector3 cachedMoveDirection = Vector3.forward;
    private bool hasCachedMoveDirection;
    private bool cachedLineOfSight;

    // Состояние периодического урона (burn/bleed). Без корутин,
    // чтобы не аллоцировать WaitForSeconds и машины состояний.
    private bool burnActive;
    private float burnDamagePerTick;
    private float burnRemainingTime;
    private float burnTickInterval;
    private float burnTickTimer;

    // Предыдущее состояние горения: нужно, чтобы поймать
    // переход и зажечь огонь один раз, а не каждый кадр.
    private bool wasBurning;

    private bool bleedActive;
    private float bleedDamagePerTick;
    private float bleedRemainingTime;
    private float bleedTickInterval;
    private float bleedTickTimer;
    private int bleedStacks;

    /// <summary>
    /// Сколько раз кровотечение складывается на одном враге.
    /// Без потолка быстрая стрельба разгоняла бы DoT в
    /// произвольные значения.
    /// </summary>
    private const int MaxBleedStacks = 4;

    // Источник последнего урона: нужен, чтобы при смерти сообщить
    // достижениям, чем именно добили врага (оружие, огонь, взрыв...).
    private DamageSource lastDamageSource = DamageSource.Unknown;
    private int lastDamageEventId;
    private string lastDamageWeaponId = string.Empty;
    private string burnWeaponId = string.Empty;
    private string bleedWeaponId = string.Empty;

    // Количество живых врагов в сцене. Позволяет волновому
    // менеджеру обходиться без FindGameObjectsWithTag каждый кадр.
    public static int AliveCount => aliveEnemies.Count;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStaticState()
    {
        cachedSpawner = null;
        if (aliveEnemies != null)
            aliveEnemies.Clear();

        if (fallenEnemies != null)
            fallenEnemies.Clear();
    }

    private void OnDestroy()
    {
        UnregisterAlive();

        ColliderKindQuery.UnregisterEnemy(transform);
        EnemyHealthBarSystem.Unregister(this);
    }

    public bool IsDead { get; private set; }

    public bool IsElite => cachedEnemyType == EnemyType.Elite;

    public WaveModifier CurrentWaveModifier { get; private set; }

    public static event System.Action<Enemy> OnEnemyKilled;
    public static event System.Action<Enemy> OnEliteHuntTargetSpawned;

    /// <summary>
    /// Горит ли моб сейчас. Читает BurnFlameEffect, чтобы огонь
    /// сам знал, когда погаснуть.
    /// </summary>
    public bool IsBurning => burnActive;
    public bool IsBleeding => bleedActive;

    public float CurrentHealth => currentHealth;

    public EnemyData GetEnemyData()
    {
        return enemyData;
    }

    public float MaxHealth => scaledMaxHealth;

    public int SpawnWave => currentWave;

    public int BossPhase { get; private set; } = 1;

    /// <summary>
    /// Имя босса из его ассета BossData. Пустое у обычных мобов.
    /// </summary>
    public string BossDisplayName =>
        bossData != null
            ? bossData.BossName
            : string.Empty;

    public Color BossDisplayColor =>
        bossData != null
            ? bossData.BossTint
            : Color.white;

    /// <summary>
    /// Стабильный идентификатор босса для достижений. Пусто у обычных
    /// мобов. Отличается от отображаемого имени: имя может меняться
    /// при локализации, а ID — нет.
    /// </summary>
    public string BossId =>
        bossData != null
            ? bossData.BossId
            : string.Empty;

    /// <summary>
    /// Редкий вариант этого моба. None — обычный моб без выкрутки.
    /// </summary>
    public EnemyVariant Variant => variant;

    /// <summary>
    /// Полоса HP этого моба. Вид задаётся на префабе, сама
    /// система полос читает настройки отсюда.
    /// </summary>
    public EnemyHealthBarSettings HealthBarSettings => healthBar;

    /// <summary>
    /// Полоса HP появляется после первого урона и не прячется до
    /// смерти моба.
    ///
    /// Именно флаг, а не сравнение CurrentHealth == MaxHealth:
    /// при частом уроне (миниган, горение) здоровье на кадр
    /// успевает вернуться к полному, и полоса мигала бы.
    /// </summary>
    public bool HasTakenDamage { get; private set; }

    /// <summary>Последний источник урона. Используется обучением для проверки убийства игроком.</summary>
    public DamageSource LastDamageSource => lastDamageSource;

    // Служебное: связь с EnemyHealthBarSystem - индекс в реестре
    // мобов и привязанная полоса. Руками не трогать.
    internal int HealthBarRegistryIndex = -1;
    internal EnemyHealthBarView HealthBarView;


    // =========================================================
    // INITIALIZATION
    // =========================================================

    private void Awake()
    {
        FindPlayer();

        selfCollider = GetComponent<Collider>();
        cachedRigidbody = GetComponent<Rigidbody>();

        ColliderKindQuery.RegisterEnemy(transform);

        cachedEnemyType = enemyData != null ? enemyData.EnemyType : EnemyType.Normal;
        isBoss = enemyData != null && cachedEnemyType == EnemyType.Boss;

        scaledMaxHealth = GetBaseMaxHealth();
        currentHealth = scaledMaxHealth;

        if (attackPoint == null)
            attackPoint = transform;

        if (enemySpawner == null)
        {
            if (cachedSpawner == null || !cachedSpawner.isActiveAndEnabled)
                cachedSpawner = FindAnyObjectByType<EnemySpawner>();
            enemySpawner = cachedSpawner;
        }

        EnemyHealthBarSystem.Register(this);

        LockVerticalRigidbody();

        CacheVisualSetup();
    }

    // Всё, что нужно поведению, но не характеристики: базовый
    // масштаб (телеграфы приседают и возвращают его назад), рендерер
    // для подкраски редкого варианта и контроллер игрока для перехвата.
    private void CacheVisualSetup()
    {
        baseScale = transform.localScale;

        variantRenderer = GetComponentInChildren<MeshRenderer>();
        ApplyBodySkin();

        // Тинт карты применяется сразу: даже моб без варианта обязан
        // читаться как «местный».
        ApplyVariantTint();
        if (!isBoss) BattleMeshBatcher.Register(variantRenderer as MeshRenderer);

        if (player == null)
            return;

        playerController =
            player.GetComponentInParent<PlayerController>();
    }

    private void RegisterAlive()
    {
        if (aliveRegistryIndex >= 0 && aliveRegistryIndex < aliveEnemies.Count && aliveEnemies[aliveRegistryIndex] == this)
            return;

        aliveRegistryIndex = aliveEnemies.Count;

        aliveEnemies.Add(this);
    }

    // Удаление свапом с последним элементом: список живых врагов
    // может перебирать кто угодно в этом же кадре, поэтому список
    // не должен «съезжать» и оставлять пустые элементы.
    private void UnregisterAlive()
    {
        int index = aliveRegistryIndex;

        if (index < 0)
            return;

        aliveRegistryIndex = -1;

        int lastIndex = aliveEnemies.Count - 1;
        if (index > lastIndex || aliveEnemies[index] != this)
            return;

        if (index < lastIndex)
        {
            Enemy moved = aliveEnemies[lastIndex];

            aliveEnemies[index] = moved;
            moved.aliveRegistryIndex = index;
        }

        aliveEnemies.RemoveAt(lastIndex);
    }

    /// <summary>
    /// Снимок живых мобов для разовых проверок (взрывы карты, волны
    /// прибоя). Копия страхует от мутации списка во время обхода:
    /// урон может убить моба, а UnregisterAlive делает swap-remove.
    /// </summary>
    public static void CopyAliveTo(List<Enemy> destination)
    {
        destination.Clear();
        destination.AddRange(aliveEnemies);
    }

    // Each caller gets its own snapshot: damage callbacks may kill enemies and
    // recursively start another area effect while this list is being traversed.
    // Unity's list pool preserves capacity and avoids an array allocation per hit.
    public static UnityEngine.Pool.PooledObject<List<Enemy>> RentAliveSnapshot(out List<Enemy> snapshot)
    {
        var lease = UnityEngine.Pool.ListPool<Enemy>.Get(out snapshot);
        CopyAliveTo(snapshot);
        return lease;
    }

    public static Enemy FindAliveOfType(EnemyType type)
    {
        foreach (Enemy enemy in aliveEnemies)
            if (enemy != null && !enemy.IsDead && enemy.isActiveAndEnabled && enemy.cachedEnemyType == type)
                return enemy;
        return null;
    }

    public static int CountAliveOfType(EnemyType type)
    {
        int count = 0;
        foreach (Enemy enemy in aliveEnemies)
            if (enemy != null && !enemy.IsDead && enemy.cachedEnemyType == type)
                count++;
        return count;
    }

    // Враги двигаются через transform (скрипт), а не через физику.
    // Некинематическое тело с нулевым damping подхватывает скорость от
    // толчков (игрок/соседний моб), она никогда не гаснет, и враг начинает
    // бесконечно скользить в одну сторону. Кинематическое тело убирает
    // это: солвер не пишет ему скорость, а триггеры (пули, KillZone) и
    // контактный урон с динамическим игроком продолжают работать.
    private void LockVerticalRigidbody()
    {
        if (cachedRigidbody == null)
            return;

        cachedRigidbody.isKinematic = true;

        cachedRigidbody.constraints |=
            RigidbodyConstraints.FreezePositionY;
    }

    // Страховка от остаточной скорости, записанной до перевода в
    // кинематический режим.
    private void FixedUpdate()
    {
        if (cachedRigidbody == null)
            return;

        if (cachedRigidbody.linearVelocity.sqrMagnitude > 0f)
            cachedRigidbody.linearVelocity = Vector3.zero;

        if (cachedRigidbody.angularVelocity.sqrMagnitude > 0f)
            cachedRigidbody.angularVelocity = Vector3.zero;
    }

    /// <summary>
    /// Спавн моба. Модификатор волны приходит сюда только как
    /// контекст: сама система волн не трогается, моб лишь усиливает
    /// уже существующую роль в рамках уже существующего модификатора.
    /// </summary>
    public void Initialize(
        int wave,
        WaveModifier modifier = WaveModifier.None,
        BossData selectedBossData = null)
    {
        ResetMapStatuses();
        signatureSequence = 0;
        signatureWindupUntil = 0f;
        if (cachedEnemyType == EnemyType.Boss &&
            selectedBossData != null)
        {
            bossData = selectedBossData;
            BossPhase = 1;
            CacheVisualSetup();
        }

        currentWave = Mathf.Max(wave, 1);
        CurrentWaveModifier = modifier;

        CacheRoleParameters();

        RollVariant();

        ApplyVariantTuning();

        ApplyModifierRoleContext(modifier);

        CacheRunModifierScaling();

        ApplyWaveScaling();

        InitializeMapStatuses();
        InitializeTactics();
        InitializeWeaponVisual();

        if (isBoss && bossData != null)
        {
            Transform previousSignature = transform.Find("BossIdentity");
            if (previousSignature != null)
            {
                previousSignature.gameObject.SetActive(false);
                Destroy(previousSignature.gameObject);
            }
            var signature = new GameObject("BossIdentity");
            signature.transform.SetParent(transform, false);
            signature.AddComponent<BossIdentityVisual>().Build(bossData);
        }

        CacheRoleAllyType();

        ApplyFirstCastGrace();

        if (IsElite && modifier.Has(WaveModifier.EliteHunt))
            OnEliteHuntTargetSpawned?.Invoke(this);
    }

    // Копия нужных ролевых чисел в поля моба. EnemyData — общий
    // ассет, поэтому множить и менять его нельзя: так вариант или
    // модификатор волны изменили бы всех мобов этого типа сразу.
    private void CacheRoleParameters()
    {
        moveSpeedMultiplier = 1f;
        flankAngle = 0f;
        interceptLead = 0f;
        maxInterceptDistance = 0f;
        dashCooldownMultiplier = 1f;
        dashRange = 6f;
        dashWindupSpeedScale = 0.25f;
        dashTelegraphCrouch = 0.3f;

        preferredDistance = 0f;
        retreatDistance = 0f;
        retreatSpeedScale = 0.9f;
        repositionInterval = 2.2f;
        repositionArcDegrees = 60f;
        attackTelegraphCrouch = 0.18f;
        rangedAttackRateMultiplier = 1f;

        supportRadius = 0f;
        braceRange = 0f;
        braceStopRange = 0f;
        allySearchInterval = 0.5f;
        allyRevengeRadius = 0f;
        allyRevengeTime = 2.5f;
        revengeTimer = 0f;

        abilityCooldownMultiplier = 1f;
        abilityDpsMultiplier = 1f;
        abilityTargetsPlayerPosition = false;

        bombFuseActive = false;
        bombFuseRemainingTime = 0f;
        blastRadius = 4f;
        blastDamage = 60f;
        blastWarning = 0.7f;

        supportCheckTimer = 0f;
        hasTankSupport = false;
        tankSupportAttackRateMultiplier = 1f;

        hasRepositionTarget = false;
        attackTelegraphActive = false;
        dashWindup = false;
        bossDashWindup = false;
        bossDashing = false;
        bossDashTimer = 0f;
        bossDashRemainingTime = 0f;
        bossDashRemainingDistance = 0f;
        bossDashTargetDistance = 0f;
        bossFanWindup = false;
        bossFanDirection = Vector3.zero;
        bossFanProjectileCount = 0;
        bossFanSpread = 0f;
        bossFanDamage = 0f;
        bombFuseActive = false;
        bombFuseRemainingTime = 0f;

        if (enemyData == null)
            return;

        flankAngle = enemyData.FlankAngle;
        flankRetargetInterval = enemyData.FlankRetargetInterval;
        interceptLead = enemyData.InterceptLead;
        maxInterceptDistance = enemyData.MaxInterceptDistance;

        dashRange = enemyData.DashRange;
        dashWindupSpeedScale = enemyData.DashWindupSpeedScale;
        dashTelegraphCrouch = enemyData.DashTelegraphCrouch;

        preferredDistance = enemyData.PreferredDistance;
        retreatDistance = enemyData.RetreatDistance;
        retreatSpeedScale = enemyData.RetreatSpeedScale;
        repositionInterval = enemyData.RepositionInterval;
        repositionArcDegrees = enemyData.RepositionArcDegrees;
        attackTelegraphCrouch = enemyData.AttackTelegraphCrouch;

        supportRadius = enemyData.SupportRadius;
        braceRange = enemyData.BraceRange;

        // Остановка выводится из собственной дальности урона танка,
        // а не задаётся в метрах. Раньше тут стояли 3.4 м, а контактный
        // урон танка достаёт до 2.06 м: танк останавливался дальше
        // собственного радиуса и становился безобидным, пока игрок
        // сам не подходил. Доля от GetContactRange() исключает такую
        // рассинхронизацию по построению.
        braceStopRange =
            GetContactRange() * enemyData.BraceStopScale;

        blastRadius = enemyData.BlastRadius;
        blastDamage = enemyData.BlastDamage;
        blastWarning = enemyData.BlastWarning;

        allySearchInterval = enemyData.AllySearchInterval;

        allyRevengeRadius = enemyData.AllyRevengeRadius;
        allyRevengeTime = enemyData.AllyRevengeTime;

        abilityDpsMultiplier = enemyData.AbilityDpsMultiplier;

        if (cachedEnemyType == EnemyType.Boss && bossData != null)
            preferredDistance = bossData.PreferredDistance;
    }

    // У кого есть «свой» союзник по роли, тот на его гибель
    // реагирует. Танк держит экран для дальника — значит и потеря
    // дальника его касается. Дальник прячется за танком — тоже.
    // Остальным типам (Normal, Fast, Elite, Boss) союзника по роли
    // нет, поэтому и приоритета цели у них нет.
    private void CacheRoleAllyType()
    {
        hasRoleAllyType = true;

        switch (cachedEnemyType)
        {
            case EnemyType.Tank:
                roleAllyType = EnemyType.Ranged;
                break;

            case EnemyType.Ranged:
                roleAllyType = EnemyType.Tank;
                break;

            default:
                hasRoleAllyType = false;
                break;
        }
    }

    // Вариант один раз за жизнь моба. Шанс и минимальную волну
    // берём из его же EnemyData, боссу варианты не выпадают.
    private void RollVariant()
    {
        variant = EnemyVariant.None;

        if (enemyData == null || isBoss)
            return;

        if (enemyData.VariantChance <= 0f)
            return;

        if (currentWave < enemyData.VariantMinWave)
            return;

        if (Random.value > enemyData.VariantChance)
            return;

        switch (cachedEnemyType)
        {
            case EnemyType.Fast:
                variant = EnemyVariant.Charger;
                break;

            case EnemyType.Ranged:
                variant = EnemyVariant.Mobile;
                break;

            case EnemyType.Tank:
                variant = EnemyVariant.Bulwark;
                break;

            case EnemyType.Elite:
                variant = EnemyVariant.Aggressive;
                break;

            default:
                return;
        }

        ApplyVariantTint();
    }

    // Вариант меняет поведение теми же ручками, что и обычный моб:
    // тот же рывок, та же дистанция, та же зона. Ни одна из них не
    // трогает HP, поэтому «страшный» враг остаётся честно убиваемым.
    private void ApplyVariantTuning()
    {
        switch (variant)
        {
            case EnemyVariant.Charger:
                // Рывок с более длинным разбегом, но и с более
                // коротким замахом: чаще, но всё ещё читаемо.
                dashRange *= 1.3f;
                dashCooldownMultiplier *= 0.55f;
                dashWindupSpeedScale *= 0.6f;
                interceptLead *= 1.25f;
                flankAngle = Mathf.Max(flankAngle, 18f);
                break;

            case EnemyVariant.Mobile:
                // Держится ближе и ходит по кругу шире.
                preferredDistance *= 0.8f;
                retreatDistance *= 0.8f;
                repositionInterval *= 0.55f;
                repositionArcDegrees *= 1.5f;
                rangedAttackRateMultiplier *= 0.85f;
                break;

            case EnemyVariant.Bulwark:
                // Шире экран и встаёт насмерть, а не продавливает.
                // Умножается именно экран (дистанция до игрока
                // остаётся собственной дальностью урона), иначе
                // вариант снова встал бы вне своего радиуса.
                supportRadius *= 1.5f;
                braceRange *= 1.3f;
                break;

            case EnemyVariant.Aggressive:
                // Зона уходит под игрока, каст чаще, сам быстрее.
                abilityTargetsPlayerPosition = true;
                abilityCooldownMultiplier *= 0.7f;
                abilityDpsMultiplier *= 1.2f;
                moveSpeedMultiplier *= 1.25f;
                break;
        }
    }

    // Редкий вариант должен читаться до того, как игрок поймёт по
    // поведению, что моб особенный. Подкраска идёт через общий
    // кэшированный материал варианта, а не через PropertyBlock:
    // PropertyBlock выводит рендерер из SRP Batcher, а у моба он
    // один на весь объект — 38 живых мобов стали бы 38 draw call.
    // Обычные мобы (без варианта) работают на материале префаба
    // и не создают вообще ничего.
    private void ApplyVariantTint()
    {
        if (variantRenderer == null)
            return;

        // Ключ и базовый цвет всегда берём у материала префаба,
        // а не у текущего sharedMaterial: иначе повторный вызов
        // красил бы уже подкрашенную копию и гонял свет в два раза.
        Material baseMaterial = baseVariantMaterial;

        if (baseMaterial == null)
        {
            baseMaterial = variantRenderer.sharedMaterial;

            if (baseMaterial == null)
                return;

            baseVariantMaterial = baseMaterial;
        }

        // Копия материала берётся всегда: через один и тот же кэш
        // подкрашивается и редкий вариант, и тинт текущей карты.
        // У варианта материал копится на пару (материал, вариант,
        // механика карты), у обычного моба — на пару без варианта,
        // поэтому дорогая копия лишь одна на сочетание, а не на моба.
        variantRenderer.sharedMaterial =
            GetVariantMaterial(
                baseMaterial,
                variant,
                isBoss && bossData != null
                    ? bossData.BossTint
                    : Color.white
            );
    }

    // Копия материала на тройку (материал, вариант, механика карты),
    // общая для всех мобов этого сочетания. Копий получается
    // 5 материалов × (варианты + None) × (механик карты) за забег,
    // а не по одной на каждого моба.
    private static Material GetVariantMaterial(
        Material material,
        EnemyVariant target,
        Color bossTint)
    {
        var key = (material, target, MapMechanicManager.CurrentMechanic, bossTint);

        if (variantMaterialCache.TryGetValue(key, out Material cached) &&
            cached != null)
        {
            return cached;
        }

        Color baseColor = Color.white;

        if (material.HasProperty(BaseColorId))
            baseColor = material.GetColor(BaseColorId);
        else if (material.HasProperty(LegacyColorId))
            baseColor = material.GetColor(LegacyColorId);

        // Тинт карты перемножается на тинт варианта: вариант обязан
        // оставаться узнаваемым поверх местного окраса.
        Color tint = new Color(
            GetVariantTint(target).r *
                MapMechanicManager.EnemyTintColor.r * bossTint.r,
            GetVariantTint(target).g *
                MapMechanicManager.EnemyTintColor.g * bossTint.g,
            GetVariantTint(target).b *
                MapMechanicManager.EnemyTintColor.b * bossTint.b,
            1f
        );

        Color tinted = new Color(
            baseColor.r * tint.r,
            baseColor.g * tint.g,
            baseColor.b * tint.b,
            baseColor.a
        );

        Material tintedCopy = new Material(material)
        {
            name = material.name + " (" + target + ")"
        };

        if (tintedCopy.HasProperty(BaseColorId))
            tintedCopy.SetColor(BaseColorId, tinted);
        if (tintedCopy.HasProperty(LegacyColorId))
            tintedCopy.SetColor(LegacyColorId, tinted);

        // Копия обязана оставаться инстансируемой, иначе подкрашенный
        // вариант выпадает из общего батча не хуже, чем PropertyBlock.
        tintedCopy.enableInstancing = true;

        variantMaterialCache[key] = tintedCopy;

        return tintedCopy;
    }

    private static Color GetVariantTint(EnemyVariant target)
    {
        switch (target)
        {
            case EnemyVariant.Charger:
                return new Color(1.3f, 0.82f, 0.55f);

            case EnemyVariant.Mobile:
                return new Color(0.7f, 1.1f, 1.3f);

            case EnemyVariant.Bulwark:
                return new Color(0.78f, 0.88f, 1.35f);

            case EnemyVariant.Aggressive:
                return new Color(1.4f, 0.6f, 0.55f);

            default:
                return Color.white;
        }
    }

    // Модификаторы волн уже есть и уже выбирают, кого и сколько
    // ставить. Здесь они только усиливают роль, чтобы волна
    // «Рывок» реально читалась как быстрые, «Засада» — как заход
    // с флангов, а «Стальная стена» — как плотная связка танка и
    // дальника. Новых модификаторов и составов не добавляется.
    private void ApplyModifierRoleContext(WaveModifier modifier)
    {
        if (!modifier.Has(WaveModifier.FastAssault) &&
            !modifier.Has(WaveModifier.RangedAssault) &&
            !modifier.Has(WaveModifier.Ambush) &&
            !modifier.Has(WaveModifier.DangerZone) &&
            !modifier.Has(WaveModifier.EliteHunt) &&
            !modifier.Has(WaveModifier.LastStand))
        {
            return;
        }

        switch (cachedEnemyType)
        {
            case EnemyType.Fast:
                if (modifier.Has(WaveModifier.FastAssault))
                {
                    dashCooldownMultiplier *= 0.8f;
                    interceptLead *= 1.35f;
                    flankAngle *= 1.25f;
                }

                if (modifier.Has(WaveModifier.Ambush))
                    flankAngle *= 1.4f;

                break;

            case EnemyType.Ranged:
                if (modifier.Has(WaveModifier.RangedAssault))
                {
                    repositionInterval *= 0.6f;
                    repositionArcDegrees *= 1.2f;
                }

                if (modifier.Has(WaveModifier.DangerZone))
                    preferredDistance += 1.5f;

                break;

            case EnemyType.Tank:
                if (modifier.Has(WaveModifier.LastStand))
                {
                    supportRadius *= 1.3f;
                    braceRange *= 1.2f;
                }
                break;

            case EnemyType.Elite:
                if (modifier.Has(WaveModifier.EliteHunt))
                    abilityCooldownMultiplier *= 0.75f;

                break;
        }
    }

    // Элита без подготовки успевала кастовать зону ещё не дойдя до
    // игрока. Первый каст откладываем так, чтобы игрок сначала
    // увидел её и успело отойти — дальше ритм уже честный, с
    // предупреждением перед уроном.
    private void ApplyFirstCastGrace()
    {
        if (cachedEnemyType == EnemyType.Boss &&
            bossData != null)
        {
            float bossGrace =
                Mathf.Max(
                    bossData.Phase1AbilityWarningDuration + 0.8f,
                    bossData.Phase1AbilityCooldown * 0.5f
                );

            abilityTimer = bossGrace;
            summonTimer = bossGrace;
            attackTimer = bossGrace;
            bossDashTimer = bossGrace;

            return;
        }

        if (cachedEnemyType != EnemyType.Elite ||
            enemyData == null)
        {
            return;
        }

        float grace =
            Mathf.Max(
                enemyData.AbilityWarning + 0.6f,
                enemyData.AbilityCooldown * 0.5f
            );

        abilityTimer = grace * abilityCooldownMultiplier;
    }

    // Тема забега — ещё один слой поверх номера волны и уровня
    // «лёгкая / сложная». Берётся один раз, до ApplyWaveScaling.
    private void CacheRunModifierScaling()
    {
        runHealthMultiplier =
            RunModifierManager.EnemyHealthScale *
            MapMechanicManager.EnemyHealthScale;

        runDamageMultiplier =
            RunModifierManager.EnemyDamageScale *
            MapMechanicManager.EnemyDamageScale;

        runSpeedMultiplier =
            RunModifierManager.EnemySpeedScale *
            MapMechanicManager.EnemySpeedScale;
    }

    private void ApplyWaveScaling()
    {
        float healthMultiplier =
            1f + (currentWave - 1) * GetWaveHealthPercent();

        float damageMultiplier =
            1f + (currentWave - 1) * GetWaveDamagePercent();

        // Поверх плавного роста по номеру волны накладывается ритм
        // «лёгкая / сложная»: он не добавляет сложности в среднем, но
        // делает соседние волны заметно разными. Без него апгрейд,
        // взятый после сложной волны, не читался — следующая волна была
        // ровно такой же.
        float tierMultiplier =
            WaveDifficulty.GetHealthMultiplier(
                currentWave,
                isBoss
            );

        scaledMaxHealth =
            GetBaseMaxHealth() *
            healthMultiplier *
            tierMultiplier *
            runHealthMultiplier;

        // Тот же уровень волны, но для урона множитель свой: смерть от
        // снаряда читается хуже долгого боя, поэтому на сложной волне
        // урон уходит выше единицы сильнее, чем здоровье.
        damageMultiplier *=
            WaveDifficulty.GetDamageMultiplier(
                currentWave,
                isBoss
            );

        // Тема забега поверх номера волны и уровня сложности.
        damageMultiplier *= runDamageMultiplier;

        scaledDamageMultiplier = damageMultiplier;

        currentHealth = scaledMaxHealth;
    }

    private float GetBaseMaxHealth()
    {
        if (enemyData != null &&
            cachedEnemyType == EnemyType.Boss &&
            bossData != null)
        {
            return bossData.MaxHealth;
        }

        return enemyData != null
            ? enemyData.MaxHealth
            : 0f;
    }

    private float GetWaveHealthPercent()
    {
        if (enemyData != null &&
            cachedEnemyType == EnemyType.Boss &&
            bossData != null)
        {
            return bossData.WaveHealthPercent;
        }

        return enemyData != null
            ? enemyData.WaveHealthPercent
            : 0f;
    }

    private float GetWaveDamagePercent()
    {
        if (enemyData != null &&
            cachedEnemyType == EnemyType.Boss &&
            bossData != null)
        {
            return bossData.WaveDamagePercent;
        }

        return enemyData != null
            ? enemyData.WaveDamagePercent
            : 0f;
    }

    private float GetWaveScorePercent()
    {
        if (enemyData != null &&
            cachedEnemyType == EnemyType.Boss &&
            bossData != null)
        {
            return bossData.WaveScorePercent;
        }

        return enemyData != null
            ? enemyData.WaveScorePercent
            : 0f;
    }


    // =========================================================
    // UPDATE
    // =========================================================

    private void Update()
    {
        if (IsDead)
            return;

        if (player == null)
        {
            if (Time.time >= nextPlayerSearchTime)
            {
                nextPlayerSearchTime = Time.time + 0.25f;
                FindPlayer();
            }

            if (player == null)
                return;
        }

        Vector3 startPosition =
            transform.position;

        UpdateTimers();
        if (IsDead || RamStunned) return;

        if (enemyData == null)
        {
            MoveTowardsPlayer();

            ApplyKnockbackMotion();

            ApplyResolveSlide();

            TryApplyContactDamage();

            // Превентивное скольжение по игроку (как стене).
            ApplyPreventivePlayerSlide(startPosition);

            return;
        }

        if (!HandleTactics()) switch (cachedEnemyType)
        {
            case EnemyType.Ranged:
                HandleRangedBehaviour();
                break;

            case EnemyType.Fast:
                HandleFastBehaviour();
                break;

            case EnemyType.Tank:
                HandleTankBehaviour();
                break;

            case EnemyType.Elite:
                HandleEliteBehaviour();
                break;

            case EnemyType.Boss:

                if (bossData != null)
                {
                    UpdateBossPhase();
                    HandleBossBehaviour();
                }
                else
                {
                    MoveTowardsPlayer();
                }

                break;

            case EnemyType.Bomber:
                HandleBomberBehaviour();
                break;

            default:
                MoveTowardsPlayer();
                break;
        }

        ApplyKnockbackMotion();

        ApplyResolveSlide();

        TryApplyContactDamage();

        // Превентивное скольжение по игроку (как стене).
        ApplyPreventivePlayerSlide(startPosition);
        if (liftArena != null)
            transform.position = liftArena.ClampFighter(transform.position, 1.25f);
        UpdateWeaponVisualPose();
    }


    // =========================================================
    // TIMERS
    // =========================================================

    private void UpdateTimers()
    {
        float deltaTime = Time.deltaTime;

        if (contactDamageTimer > 0f)
            contactDamageTimer -= deltaTime;

        if (attackTimer > 0f)
            attackTimer -= deltaTime;

        if (abilityTimer > 0f)
            abilityTimer -= deltaTime;

        if (summonTimer > 0f)
            summonTimer -= deltaTime;

        if (navigationTimer > 0f)
            navigationTimer -= deltaTime;

        if (structureResolveTimer > 0f)
            structureResolveTimer -= deltaTime;

        if (lineOfSightTimer > 0f)
            lineOfSightTimer -= deltaTime;

        if (avoidSideTimer > 0f)
            avoidSideTimer -= deltaTime;

        if (dashTimer > 0f)
            dashTimer -= deltaTime;

        if (bossDashTimer > 0f)
            bossDashTimer -= deltaTime;

        if (bossDashing)
        {
            bossDashRemainingTime -= deltaTime;

            if (bossDashRemainingTime <= 0f)
                bossDashing = false;
        }

        if (bombFuseActive)
        {
            bombFuseRemainingTime -= deltaTime;

            if (bombFuseRemainingTime <= 0f)
                Detonate();
        }

        if (flankTimer > 0f)
            flankTimer -= deltaTime;

        if (repositionTimer > 0f)
            repositionTimer -= deltaTime;

        if (supportCheckTimer > 0f)
            supportCheckTimer -= deltaTime;

        if (allySearchTimer > 0f)
            allySearchTimer -= deltaTime;

        if (revengeTimer > 0f)
            revengeTimer -= deltaTime;

        UpdateDoT(deltaTime);
    }

    // Периодический урон без корутин: тик каждые burn/bleedTickInterval,
    // пока не выйдет время действия.
    private void UpdateDoT(float deltaTime)
    {
        if (burnActive)
        {
            burnRemainingTime -= deltaTime;

            if (burnRemainingTime <= 0f)
            {
                burnActive = false;
            }
            else
            {
                burnTickTimer -= deltaTime;

                while (burnTickTimer <= 0f)
                {
                    burnTickTimer += burnTickInterval;
                    TakeDamage(burnDamagePerTick, false, DamageSource.Burn, 0, burnWeaponId);

                    if (IsDead)
                        break;
                }
            }
        }

        UpdateBurnFlames();

        if (bleedActive)
        {
            bleedRemainingTime -= deltaTime;

            if (bleedRemainingTime <= 0f)
            {
                bleedActive = false;
                bleedStacks = 0;
            }
            else
            {
                bleedTickTimer -= deltaTime;

                while (bleedTickTimer <= 0f)
                {
                    bleedTickTimer += bleedTickInterval;
                    TakeDamage(bleedDamagePerTick, false, DamageSource.Bleed, 0, bleedWeaponId);

                    if (IsDead)
                        break;
                }
            }
        }
    }

    /// <summary>
    /// Огонь на мобе появляется ровно один раз - на переходе
    /// «не горит → горит». Повторные поджоги просто продлевают
    /// горение (ApplyBurn перезаписывает таймер), а эффект сам
    /// следит за IsBurning и гаснет, когда горение кончилось
    /// или моб умер. Поэтому здесь не нужно ни хранить ссылку
    /// на эффект, ни останавливать его в Die().
    /// </summary>
    private void UpdateBurnFlames()
    {
        if (burnActive == wasBurning)
            return;

        wasBurning = burnActive;

        if (burnActive)
            VfxFactory.SpawnBurnFlames(this);
    }


    // =========================================================
    // PLAYER
    // =========================================================

    private void FindPlayer()
    {
        PlayerHealth activeHealth = PlayerHealth.Instance;
        GameObject playerObject = activeHealth != null && activeHealth.gameObject.activeInHierarchy && activeHealth.CompareTag("Player")
            ? activeHealth.gameObject
            : GameObject.FindGameObjectWithTag("Player");

        if (playerObject != null)
        {
            player = playerObject.transform;
            playerCollider =
                playerObject.GetComponentInChildren<Collider>();
            playerHealth =
                playerObject.GetComponentInChildren<PlayerHealth>();

            ColliderKindQuery.SetPlayerRoot(playerObject.transform);
        }
    }


}
