using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

public class Weapon : MonoBehaviour
{
    [Header("Weapon")]
    [SerializeField] private WeaponData weaponData;

    [Header("References")]
    [SerializeField] private Transform weaponVisualRoot;
    [SerializeField] private GameObject bulletPrefab;

    // Необязательный префаб трассера. Если пусто - трассер
    // строится процедурно (см. VfxFactory.SpawnTracer).
    [SerializeField] private GameObject tracerPrefab;

    [Header("Test Override")]
    [Tooltip(
        "Тестовый префаб оружия. Если задан, визуал всегда берётся " +
        "из него — независимо от WeaponData и выбора в панели " +
        "снаряжения. Пусто = обычное поведение."
    )]
    [SerializeField] private GameObject testVisualOverride;

    private PlayerStats playerStats;
    private PlayerController playerController;
    private CameraFollow cachedCamera;
    private Transform cachedFirePoint;
    private readonly System.Collections.Generic.List<Transform> cachedVisualMuzzles = new();
    private int nextVisualMuzzle;
    private GameObject activeWeaponVisual;
    private MeshRenderer trialGripRenderer;
    private ClothingData trialGripClothing;
    private float appliedWeaponScoreBonus;

    private RunUpgrades runUpgrades;
    private PlayerHealth playerHealth;

    private float fireTimer;
    private int shotCycle, volleyIndex;

    private bool burstActive;
    private int burstShotsRemaining;
    private float burstTimer;
    private float burstShotInterval;

    private bool doubleShotActive;
    private float doubleShotTimer;

    private int ammo;
    private float reloadRemaining, reloadDuration, overdriveCharge, lastVolleyTime;
    private bool firedSinceReload;
    public bool UsesMagazine => !GameModeManager.IsPvp && weaponData != null;
    public int MagazineCapacity => weaponData == null ? 0 : Mathf.Max(1, Mathf.RoundToInt(weaponData.BaseMagazineSize * RunBuildMechanics.MagazineMultiplier(weaponData)));
    public int Ammo => ammo;
    public bool IsReloading => reloadRemaining > 0f;
    public float ReloadRemaining => Mathf.Max(0f, reloadRemaining);
    public float ReloadProgress => IsReloading ? 1f - reloadRemaining / Mathf.Max(.01f, reloadDuration) : 1f;

    public void RefreshMagazine()
    {
        ammo = MagazineCapacity;
        reloadRemaining = reloadDuration = overdriveCharge = 0f;
        firedSinceReload = false;
        lastVolleyTime = -100f;
    }

    public void RestoreAmmo(int rounds)
    {
        if (UsesMagazine && !IsReloading && rounds > 0) ammo = Mathf.Min(MagazineCapacity, ammo + rounds);
    }

    public void RequestReload()
    {
        if (!UsesMagazine || !canShoot || Time.timeScale <= 0f || IsReloading || ammo >= MagazineCapacity) return;
        burstActive = doubleShotActive = false;
        burstShotsRemaining = 0;
        reloadRemaining = reloadDuration = Mathf.Max(.25f, weaponData.BaseReloadSeconds * RunBuildMechanics.ReloadMultiplier(weaponData));
        overdriveCharge = 0f;
    }

    public float FireCooldownRemaining =>
        Mathf.Max(fireTimer, 0f);

    /// <summary>
    /// Текущий ствол. Нужен UpgradeManager, чтобы не предлагать
    /// бессмысленные улучшения — например Projectile Count
    /// дробовику, который упирается в потолок снарядов.
    /// </summary>
    public WeaponData Data => weaponData;

    public float FireCooldownMax
    {
        get
        {
            if (weaponData == null)
                return 1f;

            return weaponData.GetFireCycleDuration(GetFireRateMultiplier());
        }
    }

    public float FireCooldownProgress
    {
        get
        {
            float max = FireCooldownMax;

            if (max <= 0f)
                return 1f;

            return
                Mathf.Clamp01(
                    1f - FireCooldownRemaining / max
                );
        }
    }

    private WeaponData menuDefaultWeapon;

    private void Awake()
    {
        menuDefaultWeapon = weaponData;
        playerStats = GetComponentInParent<PlayerStats>();

        if (playerStats == null)
            playerStats = FindAnyObjectByType<PlayerStats>();

        playerController = GetComponentInParent<PlayerController>();

        if (playerController == null)
            playerController = FindAnyObjectByType<PlayerController>();

        runUpgrades =
            GetComponentInParent<RunUpgrades>();

        if (runUpgrades == null)
        {
            Transform root =
                transform.root;

            if (root != null)
                runUpgrades =
                    root.gameObject.AddComponent<RunUpgrades>();
        }

        playerHealth =
            GetComponentInParent<PlayerHealth>();

        ApplyWeaponVisual();
        RefreshMagazine();
    }

    internal void RefreshMenuWeapon()
    {
        if (GameStateManager.Instance == null || GameStateManager.Instance.CurrentState != GameState.Menu) return;
        WeaponData preview = ResolveSessionWeapon();
        if (preview == null || preview == weaponData) return;
        // Read-only preview: do not apply a score bonus or combat upgrades.
        weaponData = preview;
        ApplyWeaponVisual();
    }

    private WeaponData ResolveSessionWeapon()
    {
        WeaponData preview = menuDefaultWeapon;
        string selected = EquipmentManager.EquippedWeaponName;
        var upgrades = UpgradeManager.Instance;
        if (upgrades != null && !string.IsNullOrEmpty(selected))
        {
            foreach (WeaponData candidate in upgrades.GetAvailableWeapons())
            {
                if (candidate != null && candidate.WeaponName == selected && EquipmentManager.IsOwned(candidate))
                {
                    preview = candidate;
                    break;
                }
            }
        }
        return preview;
    }

    internal void ResetForSession(bool startingRun)
    {
        // PlayerStats has already restored its base multiplier.
        appliedWeaponScoreBonus = 0f;
        canShoot = false;
        fireTimer = 0f;
        shotCycle = 0;
        volleyIndex = 0;
        nextVisualMuzzle = 0;
        burstActive = false;
        burstShotsRemaining = 0;
        burstTimer = 0f;
        burstShotInterval = 0f;
        doubleShotActive = false;
        doubleShotTimer = 0f;
        WeaponData selected = ResolveSessionWeapon();
        if (selected != weaponData)
        {
            weaponData = selected;
            ApplyWeaponVisual();
        }
        if (startingRun) ApplyWeaponScoreBonus();
        RefreshMagazine();
    }

    private bool canShoot;
    private bool subscribed;

    private void OnEnable()
    {
        EnsureSubscribed();
    }

    private void Start()
    {
        EnsureSubscribed();

        LoadEquippedWeapon();
    }

    /// <summary>
    /// Применяет оружие, выбранное в панели «Снаряжение». Если игрок
    /// ничего не выбрал или выбор недоступен — остаётся дефолтное
    /// оружие, зашитое в префабе.
    /// </summary>
    private void LoadEquippedWeapon()
    {
        string equippedName =
            EquipmentManager.EquippedWeaponName;

        if (string.IsNullOrEmpty(equippedName))
            return;

        if (weaponData != null &&
            weaponData.WeaponName == equippedName)
        {
            return;
        }

        UpgradeManager upgradeManager =
            UpgradeManager.Instance;

        if (upgradeManager == null)
            return;

        foreach (WeaponData candidate in
                 upgradeManager.GetAvailableWeapons())
        {
            if (candidate == null)
                continue;

            if (candidate.WeaponName != equippedName)
                continue;

            if (!EquipmentManager.IsOwned(candidate))
            {
                Debug.LogWarning(
                    $"Weapon: снаряжённое оружие '{equippedName}' " +
                    "не куплено, оставляю дефолтное."
                );

                return;
            }

            SetWeapon(candidate);

            return;
        }

        Debug.LogWarning(
            $"Weapon: снаряжённое оружие '{equippedName}' " +
            "не найдено среди availableWeapons, оставляю дефолтное."
        );
    }

    private void EnsureSubscribed()
    {
        if (subscribed)
            return;

        if (GameStateManager.Instance == null)
            return;

        GameStateManager.Instance.OnGameStateChanged += HandleStateChanged;
        subscribed = true;

        canShoot = GameStateManager.Instance.CurrentState == GameState.Playing;
    }

    private void OnDisable()
    {
        if (subscribed && GameStateManager.Instance != null)
        {
            GameStateManager.Instance.OnGameStateChanged -= HandleStateChanged;
            subscribed = false;
        }
    }

    private void HandleStateChanged(GameState state)
    {
        canShoot = state == GameState.Playing;

        // Выбор оружия в меню применяется именно в момент старта забега.
        if (state == GameState.Playing)
            LoadEquippedWeapon();
    }

    private void Update()
    {
        if (!canShoot || Time.timeScale <= 0f || weaponData == null || RamLiftArena.InTransit)
            return;

        UpdateFireTimer();
        RunBuildMechanics.TickDrone(this, playerStats);
        if (Time.time - lastVolleyTime > .28f)
            overdriveCharge = Mathf.MoveTowards(overdriveCharge, 0f, Time.deltaTime * 1.5f);

        if (UsesMagazine)
        {
            if (IsReloading)
            {
                reloadRemaining -= Time.deltaTime;
                if (reloadRemaining <= 0f) RefreshMagazine();
                else return;
            }
            if (ammo <= 0 || (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame))
            {
                RequestReload();
                if (IsReloading) return;
            }
        }
        UpdateBurst();
        UpdateDoubleShot();

        if (!CanShootNow())
            return;

        if (MobileControls.IsTouchDevice)
        {
            if (MobileControls.IsFiring)
            {
                playerController?.ApplyMobileAim();
                TryShoot();
            }
            return;
        }

        if (Mouse.current == null ||
            !Mouse.current.leftButton.isPressed)
            return;

        TryShoot();
    }

    private bool CanShootNow()
    {
        if (!canShoot)
            return false;

        // Пауза, меню, экран улучшений
        if (Time.timeScale <= 0f)
            return false;

        if (MobileControls.IsTouchDevice) return MobileControls.CanControl;

        // Клик по кнопке UI не должен стрелять
        if (IsPointerOverUi())
            return false;

        return true;
    }

    private bool IsPointerOverUi()
    {
        EventSystem eventSystem =
            EventSystem.current;

        if (eventSystem == null)
            return false;

        return eventSystem.IsPointerOverGameObject();
    }

    private void UpdateFireTimer()
    {
        if (fireTimer > 0f)
            fireTimer -= Time.deltaTime;
    }

    private void TryShoot()
    {
        if (weaponData == null)
            return;

        if (UsesMagazine && (IsReloading || ammo <= 0)) return;

        if (burstActive || doubleShotActive)
            return;

        if (fireTimer > 0f)
            return;

        fireTimer = FireCooldownMax;
        shotCycle = DamageEventId.Next();
        volleyIndex = 0;

        switch (weaponData.SpecialType)
        {
            case WeaponSpecialType.Burst:
                StartBurst();
                break;

            case WeaponSpecialType.DoubleShot:
                StartDoubleShot();
                break;

            default:
                FireVolley();
                break;
        }
    }

    // =========================================================
    // BURST
    // =========================================================

    private void StartBurst()
    {
        burstActive = true;

        burstShotsRemaining =
            weaponData.ShotsPerBurst;

        burstShotInterval = weaponData.GetBurstInterval(GetFireRateMultiplier());
        burstTimer = burstShotInterval;

        FireBurstShot();

        burstShotsRemaining--;
        burstActive = burstShotsRemaining > 0;
    }

    private void UpdateBurst()
    {
        if (!burstActive)
            return;

        burstTimer -= Time.deltaTime;

        // Carry elapsed time forward rather than losing it every frame.
        // The remaining shot count bounds this loop even for a zero interval.
        while (burstShotsRemaining > 0 && burstTimer <= 0f)
        {
            FireBurstShot();
            burstShotsRemaining--;
            burstTimer += burstShotInterval;
        }

        burstActive = burstShotsRemaining > 0;
    }

    private void FireBurstShot()
    {
        FireVolley();
    }

    // =========================================================
    // DOUBLE SHOT
    // =========================================================

    private void StartDoubleShot()
    {
        doubleShotActive = true;

        doubleShotTimer =
            weaponData.GetDoubleShotInterval(GetFireRateMultiplier());

        FireVolley();
    }

    private void UpdateDoubleShot()
    {
        if (!doubleShotActive)
            return;

        doubleShotTimer -= Time.deltaTime;

        if (doubleShotTimer > 0f)
            return;

        FireVolley();

        doubleShotActive = false;
    }

    // =========================================================
    // VOLLEY
    // =========================================================

    private void FireVolley()
    {
        if (weaponData == null)
            return;
        if (UsesMagazine && (IsReloading || ammo <= 0)) return;
        volleyIndex++;

        Transform firePoint =
            FindFirePoint();

        if (firePoint == null)
        {
            Debug.LogWarning(
                "Weapon: FirePoint was not found in weapon prefab."
            );

            return;
        }

        bool first = UsesMagazine && !firedSinceReload;
        bool last = UsesMagazine && ammo == 1;
        int ammoBefore = ammo;
        if (UsesMagazine) { ammo--; firedSinceReload = true; }
        RunPerk evolution = RunBuildMechanics.Evolution(weaponData);
        if (evolution == RunPerk.SmgOverdrive || evolution == RunPerk.MinigunHeat)
        {
            float gap = Time.time - lastVolleyTime;
            if (gap <= .28f) overdriveCharge = Mathf.Clamp01(overdriveCharge + gap / (evolution == RunPerk.MinigunHeat ? 2f : 1.65f));
        }
        lastVolleyTime = Time.time;
        // Synchronize the pose even if Weapon.Update runs before PlayerController.Update.
        // The model and projectile must share the same muzzle and forward vector.
        if (MobileControls.IsTouchDevice) playerController?.ApplyMobileAim();
        else TryAlignToCursor();
        Transform muzzle = GetVisualMuzzle(firePoint);
        Vector3 visualMuzzle = muzzle.position;
        Vector3 launchPosition = visualMuzzle;
        Vector3 aimDirection = muzzle.forward;
        int count = GetProjectileCount();
        float volleyScale = WeaponData.GetVolleyDamageScale(weaponData.ProjectileCount, count);
        if (evolution == RunPerk.ShotgunSlug && playerStats != null)
        {
            int virtualCount = WeaponData.ResolveProjectileCount(weaponData.ProjectileCount, playerStats.ProjectileCountPercent);
            volleyScale *= 1f + .45f * (virtualCount - weaponData.ProjectileCount) / Mathf.Max(1, weaponData.ProjectileCount);
        }
        for (int i = 0; i < count; i++)
        {
            FireProjectile(launchPosition, aimDirection, visualMuzzle, i == 0, volleyScale, first, last, evolution, ammoBefore);
        }

        ApplyRecoil(firePoint);

        ApplyFireShake();
    }

    /// <summary>
    /// Сколько снарядов уходит за один выстрел.
    ///
    /// Бонус Projectile Count — процентный, а не «+1 снаряд»:
    /// у однозарядного оружия прибавка одного снаряда удваивала
    /// урон залпа, а не «немного усиливала» его. Формула и потолок
    /// живут в WeaponData, чтобы фильтр карточек считал ровно то же
    /// самое число.
    /// </summary>
    private int GetProjectileCount()
    {
        int baseCount =
            Mathf.Max(
                weaponData.ProjectileCount,
                1
            );

        RunPerk evolution = RunBuildMechanics.Evolution(weaponData);
        if (evolution == RunPerk.ShotgunSlug) return 1;
        int count = playerStats == null ? baseCount : WeaponData.ResolveProjectileCount(baseCount, playerStats.ProjectileCountPercent);
        return evolution == RunPerk.ShotgunWide ? Mathf.Min(baseCount + 4, count + 2) : count;
    }

    private void ApplyFireShake()
    {
        if (weaponData == null)
            return;

        float amount = weaponData.ShakeOnFire;

        if (amount <= 0f)
            return;

        if (cachedCamera == null)
            cachedCamera = FindAnyObjectByType<CameraFollow>();

        if (cachedCamera != null)
            cachedCamera.AddFireShake(amount);
    }

    private void FireProjectile(
        Vector3 launchPosition,
        Vector3 aimDirection,
        Vector3 visualMuzzle,
        bool muzzleFlash,
        float volleyScale,
        bool first, bool last, RunPerk evolution, int ammoBefore)
    {
        if (bulletPrefab == null)
        {
            Debug.LogWarning(
                "Weapon: Bullet Prefab is not assigned."
            );

            return;
        }

        Vector3 direction =
            GetProjectileDirection(
                aimDirection,
                evolution == RunPerk.ShotgunSlug ? 0f : evolution == RunPerk.ShotgunWide ? weaponData.SpreadAngle * 1.25f : weaponData.SpreadAngle
            );

        Quaternion rotation =
            Quaternion.LookRotation(direction);

        Bullet bullet =
            BulletPool.Spawn(
                bulletPrefab,
                launchPosition,
                rotation
            );

        if (bullet == null)
            return;

        float damageMultiplier =
            GetDamageMultiplier() * volleyScale * RunBuildMechanics.VolleyDamage(weaponData, first, last, volleyIndex, overdriveCharge, ammoBefore, MagazineCapacity);

        float damage =
            weaponData.Damage *
            damageMultiplier;

        bool isCritical =
            Random.value <
            GetCriticalChance();

        if (isCritical)
        {
            damage *=
                GetCriticalDamageMultiplier();
        }

        float projectileSpeed =
            weaponData.ProjectileSpeed *
            GetProjectileSpeedMultiplier();

        bullet.Initialize(
            damage,
            projectileSpeed,
            isCritical,
            weaponData.PierceCount + GetBonusPierce(),

            weaponData.BurnDamagePerSecond * damageMultiplier * RunBuildMechanics.BurnFactor * (evolution == RunPerk.PlasmaFurnace ? 1.65f / .9f : evolution == RunPerk.InfernoCinders ? 1.35f : 1f),
            weaponData.BurnDuration * (evolution == RunPerk.PlasmaFurnace ? 1.30f : 1f),
            weaponData.BurnTickInterval,

            Mathf.Clamp01(weaponData.LightningChance + (evolution == RunPerk.LightningSurge ? .18f : 0f)),
            weaponData.LightningDamage * damageMultiplier * RunBuildMechanics.LightningFactor * (evolution == RunPerk.LightningSurge ? 1.2f : 1f),
            weaponData.LightningTargets + (evolution == RunPerk.LightningSurge ? 1 : 0),
            weaponData.LightningRange
        );

        bullet.SetWeaponIdentity(weaponData.WeaponName);
        bullet.SetShotIdentity(shotCycle, volleyIndex);
        bullet.SetRunMechanics(this, evolution);
        bullet.SetRunEffects(
            runUpgrades,
            playerHealth,
            bulletPrefab,
            damageMultiplier
        );

        SpawnTracer(
            bullet,
            direction,
            projectileSpeed,
            visualMuzzle,
            muzzleFlash
        );

        PlayFireSound();
    }

    private void PlayFireSound()
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx = AudioManager.Instance.SFXLibrary;

        if (sfx != null)
            AudioManager.Instance.PlaySFXVariation(
                sfx.WeaponSound(weaponData != null ? weaponData.WeaponName : null),
                priority: SfxPriority.High
            );
    }

    private void ApplyRecoil(Transform firePoint)
    {
        if (weaponData == null)
            return;

        if (weaponData.RecoilForce <= 0f)
            return;

        if (playerController == null)
            return;

        Vector3 recoilDirection = -firePoint.forward;

        playerController.ApplyRecoil(
            recoilDirection,
            weaponData.RecoilForce
        );
    }

    private Vector3 GetProjectileDirection(
        Vector3 aimDirection,
        float spreadAngle)
    {
        if (spreadAngle <= 0f)
            return aimDirection;

        // Arena weapons spread in the horizontal plane, symmetrically around the aim direction.
        return Quaternion.AngleAxis(Random.insideUnitCircle.x * spreadAngle, Vector3.up) * aimDirection;
    }

    // =========================================================
    // TRACER
    // =========================================================

    private void SpawnTracer(
        Bullet bullet,
        Vector3 direction,
        float speed,
        Vector3 visualMuzzle,
        bool muzzleFlash)
    {
        bullet.SetVisualTracer(VfxFactory.SpawnTracer(
            bullet.transform.position,
            direction,
            speed,
            bullet.transform,
            tracerPrefab,
            visualMuzzle,
            muzzleFlash,
            bullet.WeaponId
        ));
    }

    // =========================================================
    // WEAPON SWITCH
    // =========================================================

    public void SetWeapon(
        WeaponData newWeaponData)
    {
        if (newWeaponData == null)
            return;

        RemoveCurrentWeaponScoreBonus();

        weaponData =
            newWeaponData;

        RefreshMagazine();

        burstActive = false;
        burstShotsRemaining = 0;
        burstTimer = 0f;

        doubleShotActive = false;
        doubleShotTimer = 0f;

        ApplyWeaponScoreBonus();
        ApplyWeaponVisual();

        PlaySwitchSound();

        Debug.Log(
            $"Weapon equipped: " +
            $"{weaponData.WeaponName} " +
            $"[{weaponData.Rarity}]"
        );
    }

    private void PlaySwitchSound()
    {
        if (AudioManager.Instance == null)
            return;

        SFXLibrary sfx = AudioManager.Instance.SFXLibrary;

        if (sfx != null)
            AudioManager.Instance.PlaySFX(
                sfx.WeaponSwitch,
                priority: SfxPriority.Medium
            );
    }

    private void ApplyWeaponVisual()
    {
        if (weaponVisualRoot == null)
            return;

        GameObject weaponPrefab =
            testVisualOverride;

        if (weaponPrefab == null && weaponData != null)
            weaponPrefab = weaponData.WeaponPrefab;

        if (activeWeaponVisual != null)
        {
            activeWeaponVisual.SetActive(false);
            Destroy(activeWeaponVisual);
            activeWeaponVisual = null;
        }
        cachedFirePoint = null;
        cachedVisualMuzzles.Clear();
        nextVisualMuzzle = 0;
        trialGripRenderer = null;
        foreach (Transform child in weaponVisualRoot)
        {
            child.gameObject.SetActive(false);
        }

        if (weaponPrefab == null)
            return;

        GameObject visual =
            Instantiate(
                weaponPrefab,
                weaponVisualRoot
            );
        activeWeaponVisual = visual;

        visual.transform.localPosition =
            Vector3.zero;

        visual.transform.localRotation =
            Quaternion.identity;

        visual.transform.localScale =
            Vector3.one;

        if (PlayerWeaponGripTrial.Enabled && playerController != null)
        {
            var body = playerController.GetComponent<MeshRenderer>();
            if (body != null)
                trialGripRenderer = PlayerWeaponGripTrial.Attach(visual.transform, playerController.transform,
                    body.sharedMaterial, trialGripClothing);
        }
    }

    internal void RefreshGripAppearance(ClothingData clothing)
    {
        trialGripClothing = clothing;
        if (trialGripRenderer != null) PlayerWeaponGripTrial.SetColor(trialGripRenderer, clothing);
    }

    // =========================================================
    // FIRE POINT
    // =========================================================

    private Transform FindFirePoint()
    {
        if (cachedFirePoint != null)
            return cachedFirePoint;

        if (weaponVisualRoot == null)
            return null;

        cachedVisualMuzzles.Clear();
        nextVisualMuzzle = 0;
        Transform[] children =
            (activeWeaponVisual != null ? activeWeaponVisual.transform : weaponVisualRoot)
                .GetComponentsInChildren<Transform>(
                    false
                );

        foreach (Transform child in children)
        {
            if (child.name == "FirePoint" && cachedFirePoint == null)
                cachedFirePoint = child;
            else if (child.name.StartsWith("VisualMuzzle_", System.StringComparison.Ordinal))
                cachedVisualMuzzles.Add(child);
        }
        if (cachedFirePoint != null) return cachedFirePoint;

        // У префаба оружия может не быть FirePoint — стреляем
        // из точки крепления оружия.
        cachedFirePoint = weaponVisualRoot;

        return cachedFirePoint;
    }

    private Transform GetVisualMuzzle(Transform fallback)
    {
        int count = cachedVisualMuzzles.Count;
        if (count == 0) return fallback;
        Transform muzzle = cachedVisualMuzzles[nextVisualMuzzle];
        nextVisualMuzzle = (nextVisualMuzzle + 1) % count;
        return muzzle != null ? muzzle : fallback;
    }

    internal bool TryAlignToCursor()
    {
        if (playerController == null || !isActiveAndEnabled) return false;
        Transform firePoint = FindFirePoint();
        if (firePoint == null) return false;
        // A single barrel can align exactly to the cursor. Multi-barrel models
        // align their central axis, and each selected barrel retains its own origin.
        Transform aimReference = cachedVisualMuzzles.Count == 1 && cachedVisualMuzzles[0] != null
            ? cachedVisualMuzzles[0] : firePoint;
        return playerController.TryAlignCursorWithMuzzle(aimReference);
    }

    // =========================================================
    // PLAYER STATS
    // =========================================================

    private float GetDamageMultiplier()
    {
        if (playerStats == null)
            return 1f;

        return playerStats.DamageMultiplier;
    }

    private float GetFireRateMultiplier()
    {
        float value = playerStats != null ? playerStats.FireRateMultiplier : 1f;
        RunPerk evolution = RunBuildMechanics.Evolution(weaponData);
        if (evolution == RunPerk.RifleRapid) value *= 1.35f;
        if (evolution == RunPerk.BasicSmgDrum) value *= 1.15f;
        if (evolution == RunPerk.SmgOverdrive) value *= 1f + .55f * overdriveCharge;
        return value;
    }

    private int GetBonusPierce()
    {
        RunPerk evolution = RunBuildMechanics.Evolution(weaponData);
        return (playerStats != null ? playerStats.BonusPierce : 0) +
            (evolution == RunPerk.RiflePiercer ? 2 : evolution == RunPerk.ShotgunSlug || evolution == RunPerk.HunterChain ||
            evolution == RunPerk.HeavyRam || evolution == RunPerk.VoidGravity || (evolution == RunPerk.TwinCrossfire && volleyIndex == 2) ? 1 : 0);
    }

    private float GetProjectileSpeedMultiplier()
    {
        if (playerStats == null)
            return 1f;

        return playerStats.ProjectileSpeedMultiplier;
    }

    private float GetCriticalChance()
    {
        float playerChance = 0f;

        if (playerStats != null)
            playerChance =
                playerStats.CriticalChance;

        float weaponChance = 0f;

        if (weaponData != null)
            weaponChance =
                weaponData.CriticalChanceBonus;

        return Mathf.Clamp01(
            playerChance +
            weaponChance + (RunBuildMechanics.Evolution(weaponData) == RunPerk.RifleMarksman ? .20f : RunBuildMechanics.Evolution(weaponData) == RunPerk.GoldenFortune ? .12f : 0f)
        );
    }

    private float GetCriticalDamageMultiplier()
    {
        float multiplier = 2f;

        if (playerStats != null)
            multiplier =
                playerStats.CriticalDamageMultiplier;

        if (weaponData != null)
            multiplier +=
                weaponData.CriticalDamageBonus;

        if (RunBuildMechanics.Evolution(weaponData) == RunPerk.RifleMarksman) multiplier += .5f;
        if (RunBuildMechanics.Evolution(weaponData) == RunPerk.GoldenFortune) multiplier += 1f;

        return Mathf.Max(
            multiplier,
            1f
        );
    }

    // =========================================================
    // SCORE BONUS
    // =========================================================

    private void ApplyWeaponScoreBonus()
    {
        if (weaponData == null)
            return;

        if (playerStats == null)
            return;

        if (appliedWeaponScoreBonus == 0f &&
            weaponData.SpecialType ==
            WeaponSpecialType.ScoreBonus)
        {
            appliedWeaponScoreBonus = weaponData.ScoreBonusPercent;
            playerStats.AddScorePercent(appliedWeaponScoreBonus);
        }
    }

    private void RemoveCurrentWeaponScoreBonus()
    {
        if (playerStats != null && appliedWeaponScoreBonus != 0f)
            playerStats.RemoveScorePercent(appliedWeaponScoreBonus);
        appliedWeaponScoreBonus = 0f;
    }
}

// Experimental visual-only grip. Switching Enabled to false restores the original
// side-mounted weapon in both gameplay and the camp; no prefab edits are required.
internal static class PlayerWeaponGripTrial
{
    internal static bool Enabled => false;

    private static readonly System.Collections.Generic.Dictionary<Bounds, Mesh> gripMeshes = new();
    private static readonly int baseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int colorId = Shader.PropertyToID("_Color");
    private static readonly int baseMapId = Shader.PropertyToID("_BaseMap");
    private static readonly int mainTexId = Shader.PropertyToID("_MainTex");

    // bodyFrame has the same origin and +Z facing as the fighter's original cube.
    // For the camp preview it is a scaled/rotated copy of that coordinate frame.
    internal static MeshRenderer Attach(Transform weapon, Transform bodyFrame, Material material, ClothingData clothing)
    {
        if (weapon == null || bodyFrame == null || material == null || !TryWeaponBounds(weapon, out Bounds bounds)) return null;
        if (!RelativeMatrix(weapon.parent, bodyFrame, out Matrix4x4 parentToBody)) return null;

        // The rear of the visual model should sit just outside the front of the cube,
        // irrespective of whether a short SMG or a long rifle is equipped.
        Vector3 mount = Mount(bounds);
        weapon.localPosition = parentToBody.inverse.MultiplyPoint3x4(mount);
        weapon.localRotation = Quaternion.Inverse(parentToBody.rotation);
        weapon.localScale = Vector3.one;

        var hands = new GameObject("Trial - two-handed grip", typeof(MeshFilter), typeof(MeshRenderer));
        hands.transform.SetParent(weapon, false);
        hands.layer = bodyFrame.gameObject.layer;
        if (!gripMeshes.TryGetValue(bounds, out Mesh mesh) || mesh == null)
        {
            mesh = BuildGrip(bounds, mount);
            gripMeshes[bounds] = mesh;
        }
        hands.GetComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = hands.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        SetColor(renderer, clothing);
        return renderer;
    }

    private static Vector3 Mount(Bounds weapon) => new Vector3(0f, -.12f, .535f - weapon.min.z);

    internal static void SetColor(MeshRenderer renderer, ClothingData clothing)
    {
        if (renderer == null) return;
        Color color = clothing != null ? clothing.BodyColor : Color.white;
        if (clothing != null && clothing.HasSkinTexture)
        {
            // Dominant sleeve/side colours from the existing skin atlases, rather
            // than applying the entire character atlas to each small arm.
            int rgb = clothing.MapPerkId switch
            {
                "astronaut" => 0xE7E9E5, "bee" => 0xEFBA37, "camo" => 0x687446,
                "cowboy" => 0x916341, "dinosaur" => 0x55994B, "gamer" => 0x222433,
                "hawaiian" => 0x288AD2, "hipster" => 0x33343C, "king" => 0xF4BC35,
                "ninja" => 0x212531, "police" => 0x305782, "pumpkin" => 0xDF7523,
                "santa" => 0xAA2C37, "shark" => 0x518BB7, "suit" => 0x242831,
                "winter" => 0xB73340, "zombie" => 0x8D9D5B, _ => 0xE7E7DF
            };
            color = new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
        }
        var block = new MaterialPropertyBlock();
        block.SetColor(baseColorId, color);
        block.SetColor(colorId, color);
        block.SetTexture(baseMapId, Texture2D.whiteTexture);
        block.SetTexture(mainTexId, Texture2D.whiteTexture);
        renderer.SetPropertyBlock(block);
    }

    private static bool RelativeMatrix(Transform from, Transform ancestor, out Matrix4x4 result)
    {
        result = Matrix4x4.identity;
        // Use local matrices so this still works during the player's spawn-scale animation.
        while (from != null && from != ancestor)
        {
            result = Matrix4x4.TRS(from.localPosition, from.localRotation, from.localScale) * result;
            from = from.parent;
        }
        return from == ancestor;
    }

    private static bool TryWeaponBounds(Transform weapon, out Bounds bounds)
    {
        bounds = default;
        bool found = false;
        foreach (var filter in weapon.GetComponentsInChildren<MeshFilter>(true))
        {
            if (filter.sharedMesh == null || !RelativeMatrix(filter.transform, weapon, out Matrix4x4 matrix)) continue;
            var meshBounds = filter.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = meshBounds.center + Vector3.Scale(meshBounds.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 point = matrix.MultiplyPoint3x4(corner);
                if (!found) { bounds = new Bounds(point, Vector3.zero); found = true; }
                else bounds.Encapsulate(point);
            }
        }
        return found && bounds.size.z > .02f;
    }

    private static Mesh BuildGrip(Bounds weapon, Vector3 mount)
    {
        var vertices = new System.Collections.Generic.List<Vector3>(144);
        var normals = new System.Collections.Generic.List<Vector3>(144);
        var indices = new System.Collections.Generic.List<int>(216);
        float halfWidth = Mathf.Clamp(weapon.extents.x, .075f, .20f);
        for (int side = -1; side <= 1; side += 2)
        {
            // Short, squared arms emerge at the front corners and hold the model
            // on either side. The supporting hand is slightly farther forward.
            Vector3 shoulder = new Vector3(side * .405f, -.17f, .44f);
            Vector3 elbow = new Vector3(side * .43f, -.20f, .64f);
            float contact = Mathf.Lerp(weapon.min.z, weapon.max.z, side > 0 ? .37f : .61f);
            Vector3 hand = new Vector3(side * (halfWidth * .8f + .065f), mount.y - .05f, mount.z + contact);
            AddSegment(shoulder - mount, elbow - mount, .175f, vertices, normals, indices);
            AddSegment(elbow - mount, hand - mount, .165f, vertices, normals, indices);
            AddBox(hand - mount, Quaternion.identity, new Vector3(.17f, .17f, .19f), vertices, normals, indices);
        }
        var mesh = new Mesh { name = "Experimental block grip", hideFlags = HideFlags.DontSave };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetTriangles(indices, 0);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }

    private static void AddSegment(Vector3 a, Vector3 b, float thickness,
        System.Collections.Generic.List<Vector3> vertices, System.Collections.Generic.List<Vector3> normals,
        System.Collections.Generic.List<int> indices)
    {
        Vector3 delta = b - a;
        if (delta.sqrMagnitude < .0001f) return;
        AddBox((a + b) * .5f, Quaternion.LookRotation(delta, Vector3.up),
            new Vector3(thickness, thickness, delta.magnitude + .045f), vertices, normals, indices);
    }

    private static void AddBox(Vector3 center, Quaternion rotation, Vector3 size,
        System.Collections.Generic.List<Vector3> vertices, System.Collections.Generic.List<Vector3> normals,
        System.Collections.Generic.List<int> indices)
    {
        Vector3 x = rotation * Vector3.right * size.x * .5f;
        Vector3 y = rotation * Vector3.up * size.y * .5f;
        Vector3 z = rotation * Vector3.forward * size.z * .5f;
        AddFace(center + z, x, y, rotation * Vector3.forward, vertices, normals, indices);
        AddFace(center - z, -x, y, rotation * Vector3.back, vertices, normals, indices);
        AddFace(center + x, -z, y, rotation * Vector3.right, vertices, normals, indices);
        AddFace(center - x, z, y, rotation * Vector3.left, vertices, normals, indices);
        AddFace(center + y, x, -z, rotation * Vector3.up, vertices, normals, indices);
        AddFace(center - y, x, z, rotation * Vector3.down, vertices, normals, indices);
    }

    private static void AddFace(Vector3 center, Vector3 u, Vector3 v, Vector3 normal,
        System.Collections.Generic.List<Vector3> vertices, System.Collections.Generic.List<Vector3> normals,
        System.Collections.Generic.List<int> indices)
    {
        int first = vertices.Count;
        vertices.Add(center - u - v); vertices.Add(center + u - v);
        vertices.Add(center + u + v); vertices.Add(center - u + v);
        for (int i = 0; i < 4; i++) normals.Add(normal);
        indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
        indices.Add(first); indices.Add(first + 2); indices.Add(first + 3);
    }
}
