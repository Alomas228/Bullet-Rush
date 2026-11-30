using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class BossHealthBar : MonoBehaviour, ILangRefreshable
{
    [Header("UI")]
    [SerializeField] private GameObject bossPanel;
    [SerializeField] private Slider healthSlider;
    [SerializeField] private TMP_Text bossNameText;

    // Как часто искать босса, пока его нет в сцене. Снижает нагрузку
    // в обычных волнах (поиск по сцене раз в кадр).
    private const float BossSearchInterval = 0.5f;

    private Enemy currentBoss;
    private float nextBossSearchTime;
    private float cachedHealthPercent = -1f;
    private int cachedBossPhase = -1;
    private LangCode cachedLanguage;
    private string cachedBossId;

    private void Update()
    {
        if (currentBoss == null ||
            currentBoss.IsDead || !currentBoss.isActiveAndEnabled)
        {
            currentBoss = null;

            Hide();

            if (Time.unscaledTime >= nextBossSearchTime)
            {
                nextBossSearchTime =
                    Time.unscaledTime + BossSearchInterval;

                FindBoss();
            }
        }

        if (currentBoss == null)
            return;

        UpdateBar();
    }

    private void FindBoss()
    {
        currentBoss = Enemy.FindAliveOfType(EnemyType.Boss);
        if (currentBoss != null) Show();
    }

    private void UpdateBar()
    {
        if (healthSlider == null ||
            currentBoss == null)
            return;

        float maxHealth =
            currentBoss.MaxHealth;

        if (maxHealth <= 0f)
            return;

        float healthPercent =
            Mathf.Clamp01(
                currentBoss.CurrentHealth /
                maxHealth
            );

        if (!Mathf.Approximately(healthPercent, cachedHealthPercent))
        {
            cachedHealthPercent = healthPercent;

            healthSlider.value = healthPercent;
        }

        if (cachedBossPhase != currentBoss.BossPhase || cachedLanguage != Lang.Code || cachedBossId != currentBoss.BossId)
            RefreshLang();
    }

    // Имя босса берём из его ассета, а фазу показываем явно: смена
    // фазы ускоряет всё сразу, и без подписи игрок не понимает, что
    // именно изменилось. Фаза всегда есть, поэтому и с боссом без
    // собственного имени строка остаётся осмысленной.
    private string GetBossLabel(Enemy boss)
    {
        string name =
            boss != null
                ? boss.BossDisplayName
                : string.Empty;

        if (string.IsNullOrEmpty(name))
            name = Lang.Get("hud.boss");

        int phase =
            boss != null
                ? boss.BossPhase
                : 1;

        return Lang.Get("hud.boss_phase", name, phase);
    }

    public void RefreshLang()
    {
        if (currentBoss == null)
            return;

        if (bossNameText != null)
        {
            bossNameText.text = GetBossLabel(currentBoss);
            bossNameText.color = currentBoss.BossDisplayColor;
        }
        cachedBossPhase = currentBoss.BossPhase;
        cachedLanguage = Lang.Code;
        cachedBossId = currentBoss.BossId;
    }

    private void Show()
    {
        if (bossPanel != null && !bossPanel.activeSelf)
            bossPanel.SetActive(true);
    }

    private void Hide()
    {
        if (bossPanel != null && bossPanel.activeSelf)
            bossPanel.SetActive(false);

        currentBoss = null;
        cachedHealthPercent = -1f;
        cachedBossPhase = -1;
        cachedBossId = null;
    }
}
