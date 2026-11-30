using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public partial class EnemySpawner : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private WorldStructureGenerator worldGenerator;

    [Header("Enemy Prefabs")]
    [SerializeField] private GameObject normalPrefab;
    [SerializeField] private GameObject fastPrefab;
    [SerializeField] private GameObject tankPrefab;
    [SerializeField] private GameObject rangedPrefab;
    [SerializeField] private GameObject elitePrefab;
    [SerializeField] private GameObject bossPrefab;

    [Tooltip("Фугас: идёт на игрока и подрывается вблизи. Появляется со средней волны и расчищает поле своими же взрывами.")]
    [SerializeField] private GameObject bomberPrefab;

    [Header("Spawn Settings")]
    [SerializeField] private float minimumSpawnDistance = 1.5f;
    [SerializeField] private int spawnAttempts = 32;

    [Header("Wave Emission")]
    [Tooltip("Сколько врагов выходит за один приём волны.")]
    [SerializeField] private int spawnBatchSize = 4;
    [Tooltip("Первый приём волны — «щуп», меньше остальных.")]
    [SerializeField] private int firstBatchSize = 3;
    [Tooltip("Пауза между приёмами волны.")]
    [SerializeField] private float spawnBatchInterval = 1.55f;
    [Tooltip("Пауза между врагами внутри одного приёма.")]
    [SerializeField] private float spawnStagger = 0.24f;

    [Header("Wave Archetype Pressure")]
    [Tooltip("Делитель роста батчей от номера волны. Чем меньше — тем быстрее нарастает давление.")]
    [SerializeField] private float batchSizeGrowthDivisor = 8f;
    [Tooltip("Затухание интервала между приёмами за волну (перемножается каждую волну).")]
    [SerializeField] private float spawnIntervalDecay = 0.98f;
    [Tooltip("Минимальный интервал между приёмами волны (до множителя архетипа).")]
    [SerializeField] private float minSpawnInterval = 0.85f;
    [Tooltip("Потолок размера приёма после масштабирования.")]
    [SerializeField] private int maxScaledBatchSize = 8;

    [Tooltip("Множитель размера приёма для «Роя».")]
    [SerializeField] private float swarmBatchSizeMultiplier = 1.5f;
    [Tooltip("Множитель интервала для «Роя» (меньше = чаще).")]
    [SerializeField] private float swarmIntervalMultiplier = 0.8f;

    [Tooltip("Множитель размера приёма для «Осады».")]
    [SerializeField] private float siegeBatchSizeMultiplier = 0.7f;
    [Tooltip("Множитель интервала для «Осады».")]
    [SerializeField] private float siegeIntervalMultiplier = 1.35f;

    [Tooltip("Множитель размера приёма для «Вылазки».")]
    [SerializeField] private float huntBatchSizeMultiplier = 0.8f;
    [Tooltip("Множитель интервала для «Вылазки».")]
    [SerializeField] private float huntIntervalMultiplier = 0.9f;

    [Header("Pacing Guards")]
    [Tooltip("Сколько врагов может одновременно находиться на арене. Очередь волны ждёт, пока игрок расчистит поле: без этого предел задаёт только количество в очереди, и на длинных волнах мобы копятся быстрее, чем игрок их убивает.")]
    [SerializeField] private int maxAliveEnemies = 45;
    [SerializeField, Min(1)] private int mobileMaxAliveEnemies = 35;
    [SerializeField, Min(0)] private int maxWaveTanks = 3;
    [SerializeField, Min(0)] private int maxWaveRanged = 7;
    [Tooltip("Пауза перед повторным поиском свободной точки за экраном.")]
    [SerializeField] private float spawnRetryInterval = 0.35f;

    [Header("Elite Reveal (Hunt)")]
    [Tooltip("С какой доли волны выпущенного элита выходит на сцену. Пока охота не началась, игрок жерёт обычных врагов и не понимает, куда бежать.")]
    [Range(0f, 0.9f)]
    [SerializeField] private float eliteRevealFraction = 0.4f;
    [Tooltip("Минимум секунд до появления элиты, даже если доля уже набрана.")]
    [SerializeField] private float eliteRevealMinDelay = 4f;
    [Tooltip("Сколько элит выходит за волну на первой охоте и дальше по одной за каждые четыре волны.")]
    [SerializeField] private int baseEliteCount = 1;
    [SerializeField] private int eliteCountPerWaves = 4;
    [SerializeField] private int maxEliteCount = 3;

    [Header("Last Stand")]
    [Tooltip("Размер финальной пачки «последнего рубежа». Маленькая: её задача — последняя мини-решающая задача, а не вторая волна.")]
    [SerializeField] private int lastStandBaseCount = 3;
    [Tooltip("Сколько волн на одну дополнительного сильного врага в финальной пачке.")]
    [SerializeField] private int lastStandCountPerWaves = 3;
    [SerializeField] private int lastStandMaxCount = 8;
    [Tooltip("Пауза перед финальной пачкой — игрок успевает выдохнуть и увидеть, что бой почти закончен.")]
    [SerializeField] private float lastStandDelay = 2.2f;

    [Header("Ambush Spawn Lanes")]
    [Tooltip("Сколько направлений выхода чередуется между приёмами волны.")]
    [SerializeField] private int ambushLaneCount = 3;
    [Tooltip("Разброс внутри направления (градусы). Больше — волна приходит «широкой полосой», меньше — плотным клином.")]
    [SerializeField] private float ambushLaneJitter = 22f;
    [Tooltip("Шаг между направлениями, если направлений больше трёх (градусы). При трёх — ровно 120°.")]
    [SerializeField] private float ambushLaneStep = 120f;

    [Header("Modifier Weights")]
    [Tooltip("Шанс, что «Навал бегунов» заставит конкретного врага быть быстрым.")]
    [Range(0f, 1f)]
    [SerializeField] private float fastAssaultWeight = 0.45f;
    [Tooltip("Шанс, что «Залп дальников» заставит конкретного врага быть дальником.")]
    [Range(0f, 1f)]
    [SerializeField] private float rangedAssaultWeight = 0.45f;
    [Tooltip("Шанс, что «Заход с флангов» добавит бегуна к приёму — волна идёт плотнее и с рывками.")]
    [Range(0f, 1f)]
    [SerializeField] private float ambushFastWeight = 0.3f;
    [Tooltip("Шанс дальника на волне с опасными зонами: зона давит на позицию, снаряд — на внимание.")]
    [Range(0f, 1f)]
    [SerializeField] private float dangerZoneRangedWeight = 0.2f;

    [Header("Player Ring Spawning")]
    [Tooltip("Ближняя граница кольца спауна вокруг игрока.")]
    [SerializeField] private float playerRingMinDistance = 17f;
    [Tooltip("Дальняя граница кольца спауна вокруг игрока.")]
    [SerializeField] private float playerRingMaxDistance = 27f;
    [Tooltip("Минимальная дистанция до игрока, ближе которой враги не появляются никогда, даже если арена не даёт места.")]
    [SerializeField] private float minPlayerSpawnDistance = 12f;

    [Header("Per-Type Ring Start")]
    [Tooltip("Ближняя граница кольца для обычных. Ниже playerRingMinDistance смысла не имеет.")]
    [SerializeField] private float normalMinSpawnDistance = 17f;

    [Tooltip("Быстрые начинают с внешнего края кольца: до игрока ещё надо добежать, поэтому у него остаётся время на реакцию, а не мгновенный навал.")]
    [SerializeField] private float fastMinSpawnDistance = 21f;

    [Tooltip("Танки идут ближе: медленный разгон делает их дистанцию менее опасной.")]
    [SerializeField] private float tankMinSpawnDistance = 14f;

    [Tooltip("Дальники держат среднюю дистанцию: ближе они бьют точнее, но выходят у игрока из-за спины.")]
    [SerializeField] private float rangedMinSpawnDistance = 16f;

    [Tooltip("Элиты выходят с внешнего края кольца.")]
    [SerializeField] private float eliteMinSpawnDistance = 19f;

    [Tooltip("Боссы выходят с внешнего края кольца.")]
    [SerializeField] private float bossMinSpawnDistance = 21f;

    [Tooltip("Фугасы выходят подальше: пока он добежит до радиуса детонации, игрок успевает обдумать дистанцию.")]
    [SerializeField] private float bomberMinSpawnDistance = 19f;

    [Header("Arena Bounds")]
    [Tooltip("Полуширина квадратной арены: враги не спавнятся за её пределами (0 — без ограничения). Стены арены на ±50.")]
    [SerializeField] private float arenaHalfSize = 50f;

    [Tooltip("Запас от стен арены при квадратном ограничении спауна.")]
    [SerializeField] private float arenaWallMargin = 1f;

    [Tooltip("Минимальный угол между врагами одного приёма, чтобы они не слипались (градусы).")]
    [SerializeField] private float minAngularSeparation = 18f;

    [Header("Spawn-In Effect")]
    [Tooltip("Длительность «материализации» врага при появлении.")]
    [SerializeField] private float spawnInDuration = 0.35f;

    public int CurrentWave { get; set; } = 1;

    // Архетип текущей волны — влияет на состав и давление. Выставляется
    // менеджером волн до начала спавна.
    public WaveArchetype CurrentArchetype { get; set; } =
        WaveArchetype.Standard;

    // Сколько врагов очередь волны ещё выпустит. Считается вместе с
    // отложенной элитой и финальной пачкой «последнего рубежа», иначе
    // счётчик «осталось» на HUD врал бы в обе стороны: показывал бы
    // ноль при ещё не вышедшей элите и зависал на пачке, которую
    // игрок уже не видит.
    public int PendingSpawnCount { get; private set; }

    // Пока true — волна считается «идущей»: очередь спавна ещё не исчерпана.
    // Нужно менеджеру волн, чтобы не завершать волну, пока враги только едут.
    public bool IsSpawning { get; private set; }

    // Архетип, под который спавнятся враги текущей волны.
    private WaveArchetype currentWaveArchetype =
        WaveArchetype.Standard;

    private WaveModifier currentWaveModifier =
        WaveModifier.None;

    private WaveApproach currentWaveApproach =
        WaveApproach.Surround;

    // Индекс текущего «направления выхода» для волны с заходом
    // с флангов: каждый приём смещается на следующее направление,
    // поэтому волна физически «обходит» игрока по кольцу.
    private int currentLaneIndex;

    // Стартовое направление волны с заходом с флангов — одно на
    // всю волну, чтобы чередование полос читалось как система, а не
    // как шум.
    private float waveLaneBaseAngle;

    private Coroutine spawnQueueCoroutine;
    private Coroutine reinforcementRoutine;
    private float timedSpawnDeadline = -1f;
    public bool HasPendingReinforcements => reinforcementRoutine != null;

    private Camera cachedCamera;

    // Позиции уже заспавненных врагов волны: пока враг материализуется,
    // у него нет коллайдеров, поэтому только по ним можно отсечь соседство.
    private struct SpawnReservation
    {
        public Vector3 Position;
        public float ExpiresAt;
    }

    private readonly List<SpawnReservation> spawnedPositions =
        new List<SpawnReservation>();

    // Углы текущего приёма волны — для равномерного распределения по кольцу.
    private readonly List<float> batchAngles =
        new List<float>();

    private void Awake()
    {
        cachedCamera = Camera.main;

        ResolvePlayer();

        if (worldGenerator == null)
            worldGenerator =
                FindAnyObjectByType<WorldStructureGenerator>();
    }

    // Ссылка на игрока в инспекторе может указывать на ассет
    // префаба, а не на инстанс в сцене: такой Transform живёт вне
    // иерархии сцены, и его position вечно равен нулю. Проверка
    // player == null такое не ловит — объект валиден, просто не
    // тот. Из-за этого кольцо спауна и все проверки дистанции
    // молча считали опорной точкой центр арены вместо игрока.
    private void ResolvePlayer()
    {
        if (IsUsablePlayer(player))
            return;

        GameObject playerObject =
            GameObject.FindGameObjectWithTag("Player");

        if (playerObject != null)
            player = playerObject.transform;
    }

    // Годится только объект, живущий в загруженной сцене.
    private static bool IsUsablePlayer(Transform candidate)
    {
        return
            candidate != null &&
            candidate.gameObject.scene.IsValid();
    }

}
