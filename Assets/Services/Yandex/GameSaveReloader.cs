using UnityEngine;

/// <summary>
/// Перечитывает все сохранения после того, как облачные данные Яндекс Игр
/// были применены к PlayerPrefs. Менеджеры создаются до ответа SDK
/// (часть — через RuntimeInitializeOnLoadMethod), поэтому просто записать
/// облако в PlayerPrefs недостаточно: их кэши в памяти нужно обновить.
/// </summary>
public static class GameSaveReloader
{
    public static void ReloadAll()
    {
        if (YandexGameManager.Instance != null)
            YandexGameManager.Instance.RefreshFromSaves();

        // Сначала баланс/уровень: от него зависят доступность предметов и карт.
        if (XpManager.Instance != null)
            XpManager.Instance.ReloadFromStorage();

        PermanentUpgrades.ReloadFromStorage();
        EquipmentManager.ReloadFromStorage();

        if (MasteryManager.Instance != null)
            MasteryManager.Instance.ReloadFromStorage();

        if (PvpProgressionManager.Instance != null)
            PvpProgressionManager.Instance.ReloadFromStorage();

        if (AchievementManager.Instance != null)
            AchievementManager.Instance.ReloadFromStorage();

        if (DailyMissionManager.Instance != null)
            DailyMissionManager.Instance.ReloadFromStorage();

        if (WeeklyMissionManager.Instance != null)
            WeeklyMissionManager.Instance.ReloadFromStorage();

        if (DailyRewardManager.Instance != null)
            DailyRewardManager.Instance.ReloadFromStorage();

        if (SettingsManager.Instance != null)
            SettingsManager.Instance.ReloadFromStorage();

        PersonalBestRecord.ReloadFromStorage();

        if (GameplayJourney.Instance != null)
            GameplayJourney.Instance.ReloadFromStorage();

        Debug.Log("[CloudSave] Локальные менеджеры перечитали сохранение.");
    }
}
