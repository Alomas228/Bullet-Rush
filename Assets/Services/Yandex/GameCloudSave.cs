using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using YG;

/// <summary>
/// Полный снимок прогресса игры, который хранится в облаке Яндекс Игр
/// (YG2.saves.gameProgress). Формат намеренно оставлен универсальным:
/// ключи и типы значений PlayerPrefs, поэтому новые сохранения можно
/// добавлять без изменения структуры SavesYG.
/// </summary>
[Serializable]
public sealed class GameProgressSnapshot
{
    public int version = 1;
    public long savedAtUtcTicks;
    public int bestScore;
    public int runCount;
    public List<GameProgressEntry> entries = new List<GameProgressEntry>();
}

[Serializable]
public sealed class GameProgressEntry
{
    public string key;
    public int type;
    public string value;
}

/// <summary>
/// Синхронизирует весь прогресс игры с облачным сохранением Yandex SDK.
///
/// Раньше в SavesYG попадали только bestScore и runCount, а покупки,
/// прокачка, скины, мастерство, достижения, миссии и рекорды жили только
/// в локальном PlayerPrefs. Этот мост собирает все известные ключи в один
/// JSON-снимок и записывает его в YG2.saves.gameProgress. При загрузке
/// облака снимок применяется к PlayerPrefs, после чего все менеджеры
/// перечитывают сохранение (GameSaveReloader).
///
/// Конфликты решаются по времени последнего изменения: облако новее —
/// применяем облако, локальные данные новее — отправляем их в облако.
/// </summary>
public static class GameCloudSave
{
    public const int SnapshotVersion = 2;

    /// <summary>
    /// Снимок упаковывается в Base64. Плагин YG2 при загрузке облака
    /// вручную раскодирует экранирование JS-строки и корректно сохраняет
    /// только один уровень вложенного JSON. Сырой снимок содержит JSON
    /// внутри JSON (значения менеджеров), из-за чего двойное экранирование
    /// ломалось бы. Base64 не содержит кавычек и слэшей, поэтому строка
    /// переживает облако без искажений.
    /// </summary>
    private const string PayloadPrefix = "B64:";

    private const int ValueString = 0;
    private const int ValueInt = 1;
    private const int ValueFloat = 2;

    private const string LocalStampKey = "ArcadeSurvivor.CloudSave.LocalStamp";
    private const string LocalHashKey = "ArcadeSurvivor.CloudSave.LocalHash";

    private const string PersonalBestPrefix = "ArcadeSurvivor.PersonalBestWave";
    private const int MaxMapRecords = 64;

    private const float CheckInterval = 1f;
    private const float UploadInterval = 20f;
    private const long TimestampToleranceTicks = TimeSpan.TicksPerSecond;

    /// <summary>
    /// Строковые ключи прогресса. Порядок фиксирован, чтобы одинаковое
    /// состояние всегда давало одинаковый хеш снимка.
    /// </summary>
    private static readonly string[] StringKeys =
    {
        "ArcadeSurvivor.Global",
        "ArcadeSurvivor.PermanentUpgrades",
        "ArcadeSurvivor.Equipment",
        "ArcadeSurvivor.Mastery",
        "ArcadeSurvivor.PvpProgression",
        "ArcadeSurvivor.DailyMissions",
        "ArcadeSurvivor.WeeklyMissions",
        "ArcadeSurvivor.Achievements",
        "ArcadeSurvivor.Settings",
        "BulletRush.Journey.v1",
        "BulletRush.Leaderboard",
        "DailyReward.LastClaimDate",
        "ArcadeSurvivor.Menu.BonusAdDate",
        "ArcadeSurvivor.Menu.WeaponAdDate"
    };

    /// <summary>Числовые ключи прогресса.</summary>
    private static readonly string[] IntKeys =
    {
        PersonalBestPrefix,
        "ArcadeSurvivor.AchievementRunModifiers",
        "ArcadeSurvivor.TutorialDone",
        "DailyReward.StreakDay",
        "DailyReward.CycleMask",
        "DailyReward.LastClaimDay",
        "DailyReward.DayCounter"
    };

    private static readonly HashSet<string> StringKeyLookup =
        new HashSet<string>(StringKeys, StringComparer.Ordinal);

    private static readonly HashSet<string> IntKeyLookup =
        new HashSet<string>(IntKeys, StringComparer.Ordinal);

    private static bool initialized;
    private static bool ready;
    private static bool dirty;
    private static bool hasPendingCloud;
    private static GameProgressSnapshot pendingCloud;
    private static ulong storedHash;
    private static long localStamp;
    private static float nextCheckTime;
    private static float lastUploadTime = float.NegativeInfinity;

    /// <summary>
    /// Вызывается после того, как YG2 получил облачные сохранения и
    /// YandexGameManager уже прочитал bestScore/runCount.
    /// </summary>
    public static void CompleteInitialMerge()
    {
        if (initialized)
            return;

        initialized = true;

        GameProgressSnapshot local = Capture();
        ulong localHash = ComputeHash(local);

        storedHash = ReadULong(LocalHashKey);
        localStamp = ReadLong(LocalStampKey);

        GameProgressSnapshot cloud = ReadCloudSnapshot();

        if (cloud == null || !HasData(cloud))
        {
            // Облачного снимка ещё нет — создаём его из локального прогресса.
            ready = true;

            if (HasData(local))
            {
                MarkLocalChanged(localHash);
                Upload(local);
            }

            return;
        }

        ulong cloudHash = ComputeHash(cloud);
        bool different = cloudHash != localHash;

        // Нет локальной метки синхронизации: это свежая установка, очищенный
        // кэш браузера или первое включение новой системы. Локальные данные
        // в таком случае могут быть значениями по умолчанию, которые
        // менеджеры успели создать до ответа SDK (миссии на сегодня и т.п.).
        // Поэтому источником истины считаем облако, чтобы не затереть
        // реальный прогресс игрока.
        if (storedHash == 0 || localStamp <= 0)
        {
            if (different)
                RequestApplyCloud(cloud);
            else
                StoreBaseline(cloud.savedAtUtcTicks, cloudHash);

            if (!hasPendingCloud)
                ready = true;

            return;
        }

        bool cloudNewer = cloud.savedAtUtcTicks > localStamp + TimestampToleranceTicks;
        bool localChanged = storedHash != localHash;

        if (cloudNewer)
        {
            if (different)
                RequestApplyCloud(cloud);
            else
                StoreBaseline(cloud.savedAtUtcTicks, localHash);
        }
        else if (localChanged)
        {
            // Облако с прошлой синхронизации не менялось, значит локальные
            // правки новее — отправляем их.
            MarkLocalChanged(localHash);
            ready = true;
            Upload(local);
        }
        else if (different)
        {
            // Время не позволяет однозначно выбрать сторону, локальных
            // изменений нет. Считаем текущее устройство источником истины.
            ready = true;
            Upload(local);
        }
        else
        {
            ready = true;
            StoreBaseline(Math.Max(localStamp, cloud.savedAtUtcTicks), localHash);
        }

        if (!hasPendingCloud)
            ready = true;
    }

    /// <summary>
    /// Повторное слияние после того, как плагин перечитал облачные
    /// сохранения (вход в аккаунт, повторная загрузка данных).
    /// </summary>
    public static void HandleSavesReloaded()
    {
        if (!initialized || hasPendingCloud)
            return;

        GameProgressSnapshot local = Capture();
        ulong localHash = ComputeHash(local);
        GameProgressSnapshot cloud = ReadCloudSnapshot();

        if (cloud == null || !HasData(cloud))
        {
            // Облако пустое. Если раньше сохранение не удалось (игрок был
            // не авторизован), отправляем локальный прогресс сейчас.
            if (!HasData(local))
                return;

            if (storedHash != localHash || localStamp <= 0)
                MarkLocalChanged(localHash);

            Upload(local);
            return;
        }

        ulong cloudHash = ComputeHash(cloud);

        if (cloudHash == localHash)
        {
            ready = true;
            StoreBaseline(Math.Max(localStamp, cloud.savedAtUtcTicks), localHash);
            return;
        }

        bool cloudNewer = cloud.savedAtUtcTicks > localStamp + TimestampToleranceTicks;

        if (storedHash == 0 || localStamp <= 0 || cloudNewer)
        {
            RequestApplyCloud(cloud);
            return;
        }

        // Локальные правки новее облачных — отправляем их.
        MarkLocalChanged(localHash);
        ready = true;
        Upload(local);
    }

    /// <summary>Периодическая проверка локальных изменений и выгрузка в облако.</summary>
    public static void Tick()
    {
        if (!initialized)
            return;

        if (hasPendingCloud)
        {
            TryApplyPendingCloud();
            return;
        }

        if (Time.unscaledTime < nextCheckTime)
            return;

        nextCheckTime = Time.unscaledTime + CheckInterval;

        GameProgressSnapshot local = Capture();
        ulong hash = ComputeHash(local);

        if (hash == storedHash)
            return;

        MarkLocalChanged(hash);

        if (ready && Time.unscaledTime - lastUploadTime >= UploadInterval)
            Upload(local);
    }

    /// <summary>
    /// Немедленно сохраняет текущее состояние. Вызывается при сворачивании
    /// вкладки/выходе из игры, чтобы не потерять последние покупки и рекорды.
    /// </summary>
    public static void Flush()
    {
        if (!initialized || hasPendingCloud)
            return;

        GameProgressSnapshot local = Capture();
        ulong hash = ComputeHash(local);

        if (hash != storedHash)
            MarkLocalChanged(hash);

        if (dirty)
            Upload(local);
    }

    /// <summary>Запросить немедленную выгрузку (например, после конца забега).</summary>
    public static void RequestImmediateUpload()
    {
        if (!initialized || hasPendingCloud || !ready)
            return;

        GameProgressSnapshot local = Capture();
        ulong hash = ComputeHash(local);

        if (hash != storedHash)
            MarkLocalChanged(hash);

        if (dirty)
            Upload(local);
    }

    /// <summary>
    /// Применяет отложенное облако только после возврата в меню. На экране
    /// Game Over трогать прогресс нельзя: там ещё показываются награды
    /// текущего забега, а их перезапись выглядела бы как потеря монет.
    /// </summary>
    public static void OnGameStateChanged(GameState state)
    {
        if (hasPendingCloud && state == GameState.Menu)
            TryApplyPendingCloud();
    }

    // =========================================================
    // SNAPSHOT
    // =========================================================

    /// <summary>Собирает текущее состояние PlayerPrefs в снимок.</summary>
    public static GameProgressSnapshot Capture()
    {
        GameProgressSnapshot snapshot = new GameProgressSnapshot
        {
            version = SnapshotVersion,
            savedAtUtcTicks = DateTime.UtcNow.Ticks
        };

        for (int i = 0; i < StringKeys.Length; i++)
        {
            string key = StringKeys[i];

            if (!PlayerPrefs.HasKey(key))
                continue;

            snapshot.entries.Add(new GameProgressEntry
            {
                key = key,
                type = ValueString,
                value = PlayerPrefs.GetString(key, string.Empty)
            });
        }

        for (int i = 0; i < IntKeys.Length; i++)
        {
            string key = IntKeys[i];

            if (!PlayerPrefs.HasKey(key))
                continue;

            snapshot.entries.Add(new GameProgressEntry
            {
                key = key,
                type = ValueInt,
                value = PlayerPrefs.GetInt(key, 0)
                    .ToString(CultureInfo.InvariantCulture)
            });
        }

        for (int mapIndex = 0; mapIndex < MaxMapRecords; mapIndex++)
        {
            string key = MapRecordKey(mapIndex);

            if (!PlayerPrefs.HasKey(key))
                continue;

            snapshot.entries.Add(new GameProgressEntry
            {
                key = key,
                type = ValueInt,
                value = PlayerPrefs.GetInt(key, 0)
                    .ToString(CultureInfo.InvariantCulture)
            });
        }

#if Storage_yg
        snapshot.bestScore = Mathf.Max(YG2.saves.bestScore, 0);
        snapshot.runCount = Mathf.Max(YG2.saves.runCount, 0);
#endif

        return snapshot;
    }

    private static void ApplySnapshot(GameProgressSnapshot snapshot)
    {
        ClearKnownKeys();

        if (snapshot.entries != null)
        {
            for (int i = 0; i < snapshot.entries.Count; i++)
            {
                GameProgressEntry entry = snapshot.entries[i];

                if (entry == null || string.IsNullOrEmpty(entry.key))
                    continue;

                if (!IsKnownKey(entry.key))
                    continue;

                ApplyValue(entry);
            }
        }

        PlayerPrefs.Save();

#if Storage_yg
        if (snapshot.bestScore > 0)
            YG2.saves.bestScore = Mathf.Max(YG2.saves.bestScore, snapshot.bestScore);

        if (snapshot.runCount > 0)
            YG2.saves.runCount = Mathf.Max(YG2.saves.runCount, snapshot.runCount);
#endif
    }

    private static void ApplyValue(GameProgressEntry entry)
    {
        if (entry.type == ValueInt)
        {
            if (int.TryParse(
                    entry.value,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out int intValue))
            {
                PlayerPrefs.SetInt(entry.key, intValue);
            }

            return;
        }

        if (entry.type == ValueFloat)
        {
            if (float.TryParse(
                    entry.value,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out float floatValue))
            {
                PlayerPrefs.SetFloat(entry.key, floatValue);
            }

            return;
        }

        PlayerPrefs.SetString(entry.key, entry.value ?? string.Empty);
    }

    private static void ClearKnownKeys()
    {
        for (int i = 0; i < StringKeys.Length; i++)
            PlayerPrefs.DeleteKey(StringKeys[i]);

        for (int i = 0; i < IntKeys.Length; i++)
            PlayerPrefs.DeleteKey(IntKeys[i]);

        for (int mapIndex = 0; mapIndex < MaxMapRecords; mapIndex++)
            PlayerPrefs.DeleteKey(MapRecordKey(mapIndex));
    }

    private static bool IsKnownKey(string key)
    {
        if (StringKeyLookup.Contains(key) || IntKeyLookup.Contains(key))
            return true;

        return TryParseMapIndex(key, out _);
    }

    private static string MapRecordKey(int mapIndex)
    {
        return PersonalBestPrefix + ".Map" + mapIndex.ToString(CultureInfo.InvariantCulture);
    }

    private static bool TryParseMapIndex(string key, out int mapIndex)
    {
        mapIndex = -1;

        string prefix = PersonalBestPrefix + ".Map";

        if (string.IsNullOrEmpty(key) ||
            !key.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string indexPart = key.Substring(prefix.Length);

        return int.TryParse(
            indexPart,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out mapIndex
        ) && mapIndex >= 0 && mapIndex < MaxMapRecords;
    }

    private static bool HasData(GameProgressSnapshot snapshot)
    {
        return (snapshot.entries != null && snapshot.entries.Count > 0) ||
               snapshot.bestScore > 0 ||
               snapshot.runCount > 0;
    }

    // =========================================================
    // CLOUD
    // =========================================================

    private static GameProgressSnapshot ReadCloudSnapshot()
    {
#if Storage_yg
        string data = YG2.saves.gameProgress;
#else
        string data = null;
#endif

        string json = DecodeProgress(data);

        if (string.IsNullOrEmpty(json))
            return null;

        try
        {
            GameProgressSnapshot snapshot =
                JsonUtility.FromJson<GameProgressSnapshot>(json);

            if (snapshot == null)
                return null;

            if (snapshot.entries == null)
                snapshot.entries = new List<GameProgressEntry>();

            for (int i = snapshot.entries.Count - 1; i >= 0; i--)
            {
                GameProgressEntry entry = snapshot.entries[i];

                if (entry == null || string.IsNullOrEmpty(entry.key) || !IsKnownKey(entry.key))
                    snapshot.entries.RemoveAt(i);
            }

            return snapshot;
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[CloudSave] Не удалось прочитать облачный прогресс: " +
                exception.Message
            );

            return null;
        }
    }

    private static void RequestApplyCloud(GameProgressSnapshot cloud)
    {
        if (CanApplyNow())
        {
            ApplyCloud(cloud);
            ready = true;
            return;
        }

        pendingCloud = cloud;
        hasPendingCloud = true;
    }

    private static bool CanApplyNow()
    {
        return GameStateManager.Instance == null ||
               GameStateManager.Instance.CurrentState == GameState.Menu;
    }

    private static void TryApplyPendingCloud()
    {
        if (!hasPendingCloud || !CanApplyNow())
            return;

        GameProgressSnapshot cloud = pendingCloud;
        pendingCloud = null;
        hasPendingCloud = false;

        ApplyCloud(cloud);
    }

    private static void ApplyCloud(GameProgressSnapshot cloud)
    {
        ApplySnapshot(cloud);

        ulong cloudHash = ComputeHash(cloud);
        StoreBaseline(cloud.savedAtUtcTicks, cloudHash);

        // После отложенного применения (во время забега) мост обязан снова
        // разрешить выгрузку, иначе следующие изменения не попадут в облако.
        ready = true;
        dirty = false;
        lastUploadTime = Time.unscaledTime;

        GameSaveReloader.ReloadAll();

        Debug.Log(
            $"[CloudSave] Загружен облачный прогресс: {cloud.entries.Count} ключей, " +
            $"метка {cloud.savedAtUtcTicks}."
        );
    }

    private static void Upload(GameProgressSnapshot local)
    {
#if Storage_yg
        if (!YG2.isSDKEnabled)
            return;

        local.savedAtUtcTicks = DateTime.UtcNow.Ticks;
        local.bestScore = Mathf.Max(YG2.saves.bestScore, 0);
        local.runCount = Mathf.Max(YG2.saves.runCount, 0);

        string json = JsonUtility.ToJson(local);

        YG2.saves.gameProgress = EncodeProgress(json);
        YG2.saves.bestScore = local.bestScore;
        YG2.saves.runCount = local.runCount;
        YG2.SaveProgress();

        ulong hash = ComputeHash(local);

        storedHash = hash;
        localStamp = local.savedAtUtcTicks;
        StoreBaseline(localStamp, hash);

        dirty = false;
        lastUploadTime = Time.unscaledTime;

        Debug.Log(
            $"[CloudSave] Прогресс отправлен в облако: {local.entries.Count} ключей, " +
            $"{json.Length} символов."
        );
#else
        ready = false;
#endif
    }

    // =========================================================
    // HELPERS
    // =========================================================

    /// <summary>Упаковывает JSON снимка в безопасную для облака строку.</summary>
    private static string EncodeProgress(string json)
    {
        if (string.IsNullOrEmpty(json))
            return string.Empty;

        return PayloadPrefix +
               Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    /// <summary>
    /// Распаковывает снимок. Сырой JSON поддерживается для совместимости
    /// с сохранениями, созданными до перехода на Base64.
    /// </summary>
    private static string DecodeProgress(string data)
    {
        if (string.IsNullOrEmpty(data))
            return null;

        if (!data.StartsWith(PayloadPrefix, StringComparison.Ordinal))
            return data;

        try
        {
            byte[] bytes = Convert.FromBase64String(
                data.Substring(PayloadPrefix.Length)
            );

            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception exception)
        {
            Debug.LogWarning(
                "[CloudSave] Не удалось распаковать облачный прогресс: " +
                exception.Message
            );

            return null;
        }
    }

    private static void MarkLocalChanged(ulong hash)
    {
        localStamp = DateTime.UtcNow.Ticks;
        storedHash = hash;
        dirty = true;

        StoreBaseline(localStamp, hash);
    }

    private static void StoreBaseline(long stamp, ulong hash)
    {
        localStamp = stamp;
        storedHash = hash;

        PlayerPrefs.SetString(
            LocalStampKey,
            stamp.ToString(CultureInfo.InvariantCulture)
        );

        PlayerPrefs.SetString(
            LocalHashKey,
            hash.ToString(CultureInfo.InvariantCulture)
        );

        PlayerPrefs.Save();
    }

    private static long ReadLong(string key)
    {
        string raw = PlayerPrefs.GetString(key, string.Empty);

        return long.TryParse(
            raw,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out long value
        ) ? value : 0L;
    }

    private static ulong ReadULong(string key)
    {
        string raw = PlayerPrefs.GetString(key, string.Empty);

        return ulong.TryParse(
            raw,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out ulong value
        ) ? value : 0UL;
    }

    /// <summary>
    /// FNV-1a по содержимому снимка. Метка времени в хеш не входит:
    /// нас интересуют только реальные изменения прогресса.
    /// </summary>
    private static ulong ComputeHash(GameProgressSnapshot snapshot)
    {
        ulong hash = 14695981039346656037UL;

        Mix(ref hash, snapshot.version);
        Mix(ref hash, snapshot.bestScore);
        Mix(ref hash, snapshot.runCount);

        if (snapshot.entries != null)
        {
            for (int i = 0; i < snapshot.entries.Count; i++)
            {
                GameProgressEntry entry = snapshot.entries[i];

                if (entry == null)
                    continue;

                MixString(ref hash, entry.key);
                Mix(ref hash, entry.type);
                MixString(ref hash, entry.value);
            }
        }

        return hash == 0UL ? 1UL : hash;
    }

    private static void Mix(ref ulong hash, int value)
    {
        hash ^= (uint)value;
        hash *= 1099511628211UL;
    }

    private static void MixString(ref ulong hash, string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            hash ^= 0xFFUL;
            hash *= 1099511628211UL;
            return;
        }

        for (int i = 0; i < value.Length; i++)
        {
            hash ^= value[i];
            hash *= 1099511628211UL;
        }

        hash ^= 0xFFUL;
        hash *= 1099511628211UL;
    }
}
