using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using static GameplayJourney;

// Illustrated encounter sheet. It shares the journey modal's pause and safe-area handling.
public sealed partial class JourneyUI
{
    private bool protectedChoiceOpen, protectedChoicePortrait;
    private ProtectedCache protectedChoiceOwner;
    private Action<int> protectedChoiceSelected;
    private static readonly Color CacheRisk = ArcadeUiTheme.Rgb(0xE5A58B);

    public bool TryShowProtectedCache(ProtectedCache owner, Action<int> selected)
    {
        if (owner == null || IsBlocking || Time.timeScale <= 0 || CampaignCompletionUI.IsOpen ||
            GameStateManager.Instance?.CurrentState != GameState.Playing) return false;
        protectedChoiceOwner = owner;
        protectedChoiceSelected = selected;
        protectedChoiceOpen = true;
        BuildProtectedChoice();
        return true;
    }

    public void CloseProtectedCache(ProtectedCache owner)
    {
        if (protectedChoiceOpen && protectedChoiceOwner == owner) Close();
    }

    private void ClearProtectedChoice()
    {
        protectedChoiceOpen = false;
        protectedChoiceOwner = null;
        protectedChoiceSelected = null;
    }

    private void UpdateProtectedChoice()
    {
        if (!protectedChoiceOpen) return;
        if (protectedChoiceOwner == null || !protectedChoiceOwner.isActiveAndEnabled) Close();
        else if (Keyboard.current?.escapeKey.wasPressedThisFrame == true) WindowCloseButton.CloseTop();
        else if (protectedChoicePortrait != ResponsiveUi.Portrait) BuildProtectedChoice();
    }

    private void BuildProtectedChoice()
    {
        journalOpen = false;
        protectedChoicePortrait = ResponsiveUi.Portrait;
        bool portrait = protectedChoicePortrait;
        var dimensions = portrait ? new Vector2(610, 832) : new Vector2(900, 534);
        Prepare("", true, customSize: dimensions);
        caption.gameObject.SetActive(false);
        content.parent.gameObject.SetActive(false);
        var background = card.GetComponent<Image>();
        background.sprite = JournalCut();
        background.color = JournalBase;

        float width = dimensions.x;
        JLabel(card, T("СОБЫТИЕ ВОЛНЫ", "WAVE EVENT", "DALGA ETKİNLİĞİ"),
            26, 14, width - 112, 25, 16, JournalGold, true);
        JLabel(card, T("ЗАЩИЩЁННЫЙ ТАЙНИК", "GUARDED CACHE", "KORUMALI SANDIK"),
            26, 39, width - 112, 45, 34, JournalPaper, true);
        JournalLine(card, 26, 87, width - 52, 2, JournalEdge);

        // The generated, single-texture illustration has a square crop on both layouts.
        float artSize = portrait ? 344 : 350;
        float artX = portrait ? (width - artSize) * .5f : 26;
        var frame = JRect(card, "Guarded cache artwork frame", artX, 102, artSize, artSize);
        ArcadeUiFactory.Image(frame, JournalCut(), JournalGold, true);
        var picture = ArcadeUiFactory.Image(ArcadeUiFactory.Stretch(frame, "Artwork", 3, 3, 3, 3),
            ArcadeKitAssets.GuardedCacheArt, Color.white);
        picture.preserveAspect = true;

        float infoX = portrait ? 26 : 398;
        float infoWidth = portrait ? width - 52 : width - infoX - 26;
        float riskY = portrait ? 458 : 102;
        float rewardY = portrait ? 566 : 234;
        float riskHeight = portrait ? 96 : 118;
        float rewardHeight = portrait ? 116 : 140;

        EncounterFact("Risk", infoX, riskY, infoWidth, riskHeight, CacheRisk, "shield",
            T("РИСК", "RISK", "RİSK"),
            T("6 стражей", "6 guards", "6 muhafız"),
            T("Появятся сразу после открытия тайника.", "Spawn immediately after opening the cache.", "Sandık açılınca hemen ortaya çıkarlar."));
        EncounterFact("Reward", infoX, rewardY, infoWidth, rewardHeight, JournalGold, "gift",
            T("НАГРАДА", "REWARD", "ÖDÜL"),
            T("Дополнительное улучшение", "Extra upgrade choice", "Ek geliştirme seçimi"),
            T("Победи всех стражей — получишь ещё один выбор из 3 карточек после волны.",
              "Defeat every guard to get another three-card upgrade choice after the wave.",
              "Tüm muhafızları yen; dalga sonunda üç karttan bir ek seçim kazan."));

        float noteY = portrait ? 690 : 387;
        float noteH = portrait ? 38 : 57;
        var note = JRect(card, "No penalty", infoX, noteY, infoWidth, noteH);
        ArcadeUiFactory.Image(note, JournalCut(), JournalInset, true);
        JIcon(note, "check", 12, (noteH - 26) * .5f, 26, 26, JournalGreen);
        JLabel(note, T("Отказ ничего не отнимает", "Declining has no penalty", "Vazgeçmenin cezası yok"),
            48, 5, infoWidth - 58, noteH - 10, 20, JournalMuted, false, true);

        float buttonY = portrait ? 749 : 465;
        float buttonHeight = portrait ? 60 : 51;
        float skipWidth = portrait ? (width - 64) * .42f : artSize;
        float takeX = portrait ? 26 + skipWidth + 12 : infoX;
        float takeWidth = width - takeX - 26;
        var skip = JButton(JRect(card, "Cancel cache challenge", 26, buttonY, skipWidth, buttonHeight),
            T("Пройти мимо", "Walk away", "Vazgeç"), JournalPanel, JournalPaper, () => PickProtectedChoice(1), 22);
        var take = JButton(JRect(card, "Confirm cache challenge", takeX, buttonY, takeWidth, buttonHeight),
            T("Вызвать стражей", "Challenge guards", "Muhafızlara meydan oku"), JournalGold, JournalInset, () => PickProtectedChoice(0), 24);

        foreach (Button button in new[] { skip, take })
        {
            button.transition = Selectable.Transition.ColorTint;
            var colors = button.colors;
            colors.highlightedColor = new Color(1f, .96f, .86f);
            colors.selectedColor = new Color(1f, .91f, .70f);
            colors.pressedColor = new Color(.83f, .83f, .80f);
            button.colors = colors;
        }
        skip.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = take };
        take.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = skip };
        // The global keyboard navigation handles WASD and access to the close button.
        EventSystem.current?.SetSelectedGameObject(take.gameObject);
    }

    private void EncounterFact(string name, float x, float y, float w, float h, Color accent,
        string icon, string category, string title, string description)
    {
        var panel = JRect(card, name, x, y, w, h);
        ArcadeUiFactory.Image(panel, JournalCut(), JournalPanel, true);
        JournalLine(panel, 0, 10, 4, h - 20, accent);
        var badge = JRect(panel, "Icon background", 16, 14, 58, 58);
        ArcadeUiFactory.Image(badge, JournalCut(), JournalInset, true);
        JIcon(badge, icon, 10, 10, 38, 38, accent);
        JLabel(panel, category, 88, 11, w - 102, 22, 15, accent, true);
        JLabel(panel, title, 88, 33, w - 102, 35, 27, JournalPaper, true);
        JLabel(panel, description, 88, 69, w - 104, h - 77, 18, JournalMuted, false, true);
    }

    private void PickProtectedChoice(int choice)
    {
        if (!protectedChoiceOpen || protectedChoiceOwner == null) return;
        var selected = protectedChoiceSelected;
        Close();
        selected?.Invoke(choice);
    }
}
