using UnityEngine;

// Temporary field cache. Approaching opens a gameplay modal on both PC and mobile.
public class RewardChoicePoint : MonoBehaviour
{
    private Transform player;
    private WaveUI waveUI;
    private float lifetime;
    private bool chosen;
    private bool openedThisApproach;
    private System.Action completed;
    private int lastDisplayedSecond = -1;

    public void Initialize(
        Transform target,
        WaveUI ui,
        float duration,
        System.Action onCompleted)
    {
        player = target;
        waveUI = ui;
        lifetime = Mathf.Max(duration, 1f);
        completed = onCompleted;
    }

    private void Update()
    {
        if (chosen || Time.timeScale <= 0f || GameStateManager.Instance?.CurrentState != GameState.Playing)
            return;

        lifetime -= Time.deltaTime;

        if (lifetime <= 0f)
        {
            completed?.Invoke();
            Destroy(gameObject);
            return;
        }

        bool nearby = player != null &&
            WaveObjectiveVisual.HorizontalDistanceSquared(player.position, transform.position) <= 4f;
        int seconds = Mathf.CeilToInt(lifetime);
        if (seconds != lastDisplayedSecond)
            ShowPrompt(seconds);

        if (!nearby)
        {
            openedThisApproach = false;
            return;
        }

        if (!openedThisApproach && GameplayJourney.Instance?.UI != null)
            openedThisApproach = GameplayJourney.Instance.UI.TryShowRewardCache(this, Choose);
    }

    private void ShowPrompt(int seconds)
    {
        if (waveUI != null)
        {
            waveUI.ShowEvent(Lang.Get("wave.reward_point", seconds));
            lastDisplayedSecond = seconds;
        }
    }

    private void OnDisable() => GameplayJourney.Instance?.UI?.CloseRewardCache(this);

    private void Choose(int option)
    {
        if (chosen || lifetime <= 0f || player == null || option < 0 || option > 1 ||
            GameStateManager.Instance?.CurrentState != GameState.Playing) return;
        chosen = true;

        PlayerStats stats = player != null
            ? player.GetComponent<PlayerStats>()
            : null;
        PlayerHealth health = PlayerHealth.Instance;

        if (option == 0)
        {
            if (stats != null)
                stats.AddDamagePercent(0.12f);
            if (waveUI != null)
                waveUI.ShowEvent(Lang.Get("wave.reward_damage"));
        }
        else
        {
            if (health != null)
                health.Heal(health.MaxHealth * 0.25f);
            if (XpManager.Instance != null)
                XpManager.Instance.AddCoins(8);
            if (waveUI != null)
                waveUI.ShowEvent(Lang.Get("wave.reward_recovery"));
        }

        completed?.Invoke();
        Destroy(gameObject);
    }
}
