using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using System.Collections.Generic;

[DefaultExecutionOrder(-150)]
public class UiSfxHook : MonoBehaviour
{
    [Tooltip("Включать ли звук нажатия по кнопкам. Удобно для отладки.")]
    [SerializeField] private bool enabledByDefault = true;

    private readonly List<RaycastResult> hits = new List<RaycastResult>(24);
    private PointerEventData pointer;
    private EventSystem currentSystem;
    private UnityEngine.UI.Outline keyboardFocus;
    private GameObject selectionBeforeInput;
    private Selectable[] selectableBuffer = new Selectable[64];

    private void LateUpdate()
    {
        if (AudioManager.Instance == null || gameObject != AudioManager.Instance.gameObject) return;
        var system=EventSystem.current;
        var key=Keyboard.current;
        bool menu=GameStateManager.Instance!=null && (GameStateManager.Instance.CurrentState!=GameState.Playing || Time.timeScale==0 || JourneyUI.IsBlocking);
        if(system==null||key==null||!menu||Mouse.current?.leftButton.wasPressedThisFrame==true)
        { ClearKeyboardFocus(); return; }
        if (system.currentSelectedGameObject!=null && (system.currentSelectedGameObject.GetComponent<TMPro.TMP_InputField>()!=null || system.currentSelectedGameObject.GetComponent<InputField>()!=null)) return;
        Vector2 direction=Vector2.zero;
        if(key.aKey.wasPressedThisFrame||key.leftArrowKey.wasPressedThisFrame) direction=Vector2.left;
        else if(key.dKey.wasPressedThisFrame||key.rightArrowKey.wasPressedThisFrame) direction=Vector2.right;
        else if(key.wKey.wasPressedThisFrame||key.upArrowKey.wasPressedThisFrame) direction=Vector2.up;
        else if(key.sKey.wasPressedThisFrame||key.downArrowKey.wasPressedThisFrame) direction=Vector2.down;
        if(direction==Vector2.zero)
        {
            if(keyboardFocus!=null && (system.currentSelectedGameObject==null || !keyboardFocus.transform.IsChildOf(system.currentSelectedGameObject.transform))) ClearKeyboardFocus();
            return;
        }
        var current=system.currentSelectedGameObject?.GetComponent<Selectable>();
        // The input module may already have moved a control with native navigation.
        // Do not advance a second time for the same key.
        if(system.currentSelectedGameObject!=selectionBeforeInput && VisibleControl(current,system,out _))
        { HighlightKeyboardFocus(current);return; }
        bool hasCurrent=VisibleControl(current,system,out Vector2 origin);
        Selectable best = null;
        float bestScore = float.PositiveInfinity;
        int selectableCount = Selectable.allSelectableCount;
        if (selectableBuffer.Length < selectableCount)
            selectableBuffer = new Selectable[Mathf.NextPowerOfTwo(selectableCount)];
        int count = Selectable.AllSelectablesNoAlloc(selectableBuffer);
        Vector2 perpendicular = new Vector2(-direction.y, direction.x);
        for (int i = 0; i < count; i++)
        {
            Selectable candidate = selectableBuffer[i];
            if (candidate == current || !TryGetControlPoint(candidate, out Vector2 position)) continue;
            Vector2 delta = position - origin;
            float along = Vector2.Dot(delta, direction);
            if (hasCurrent && along <= 1f) continue;
            float score = hasCurrent ? along + Mathf.Abs(Vector2.Dot(delta, perpendicular)) * 3f : -position.y + position.x * .25f;
            // A worse candidate cannot win even if visible. Avoid an entire
            // EventSystem raycast for it, particularly in large shop panels.
            if (score >= bestScore || !IsTopmostControl(candidate, system, position)) continue;
            bestScore = score;
            best = candidate;
        }
        System.Array.Clear(selectableBuffer, 0, count);
        if(best==null) return;
        system.SetSelectedGameObject(best.gameObject);
        HighlightKeyboardFocus(best);
    }

    private void HighlightKeyboardFocus(Selectable best)
    {
        ClearKeyboardFocus();
        if(best.targetGraphic!=null)
        {
            keyboardFocus=best.targetGraphic.gameObject.AddComponent<UnityEngine.UI.Outline>();
            keyboardFocus.effectColor=new Color(1f,.83f,.42f,1f);
            keyboardFocus.effectDistance=new Vector2(3,-3);
        }
    }

    private void ClearKeyboardFocus()
    {
        if(keyboardFocus!=null) { keyboardFocus.enabled=false; Destroy(keyboardFocus); }
        keyboardFocus=null;
    }

    private bool VisibleControl(Selectable control,EventSystem system,out Vector2 point)
        => TryGetControlPoint(control, out point) && IsTopmostControl(control, system, point);

    private static bool TryGetControlPoint(Selectable control, out Vector2 point)
    {
        point=Vector2.zero;
        if(control==null||!control.isActiveAndEnabled||!control.IsInteractable()||!(control.transform is RectTransform rect)) return false;
        var canvas=control.GetComponentInParent<Canvas>();
        if(canvas==null) return false;
        var camera=canvas.renderMode==RenderMode.ScreenSpaceOverlay?null:canvas.worldCamera;
        point=RectTransformUtility.WorldToScreenPoint(camera,rect.TransformPoint(rect.rect.center));
        return point.x >= 0f && point.y >= 0f && point.x <= Screen.width && point.y <= Screen.height;
    }

    private bool IsTopmostControl(Selectable control, EventSystem system, Vector2 point)
    {
        if(pointer==null||currentSystem!=system) {currentSystem=system;pointer=new PointerEventData(system);}
        pointer.Reset();pointer.position=point;hits.Clear();system.RaycastAll(pointer,hits);
        foreach(var hit in hits) if(hit.module is GraphicRaycaster) return hit.gameObject.transform.IsChildOf(control.transform);
        return false;
    }

    private void Update()
    {
        // Only the persistent AudioManager's hook handles input; scene hooks may still exist.
        if (!enabledByDefault || AudioManager.Instance == null || gameObject != AudioManager.Instance.gameObject) return;
        EventSystem system = EventSystem.current;
        if (system == null) return;
        selectionBeforeInput=system.currentSelectedGameObject;
        if(GameStateManager.Instance?.CurrentState==GameState.Menu && Keyboard.current?.escapeKey.wasPressedThisFrame==true)
            WindowCloseButton.CloseTop();
        Vector2? position = null;
        if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame)
            position = Touchscreen.current.primaryTouch.position.ReadValue();
        else if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            position = Mouse.current.position.ReadValue();
        if (position.HasValue)
        {
            if (pointer == null || currentSystem != system) { currentSystem = system; pointer = new PointerEventData(system); }
            pointer.Reset(); pointer.position = position.Value;
            hits.Clear(); system.RaycastAll(pointer, hits);
            foreach (var hit in hits)
            {
                if (!(hit.module is GraphicRaycaster)) continue;
                Play(hit.gameObject.GetComponentInParent<Selectable>());
                break;
            }
            return;
        }
        bool submit = Keyboard.current != null && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.spaceKey.wasPressedThisFrame)
            || Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame;
        if (submit && system.currentSelectedGameObject != null)
            Play(system.currentSelectedGameObject.GetComponentInParent<Selectable>());
    }

    private static void Play(Selectable selectable)
    {
        if (selectable == null || !selectable.IsInteractable() || !selectable.isActiveAndEnabled) return;
        string key = selectable is Toggle || selectable is Slider || selectable is Dropdown ? "ui_select" : "ui_press";
        string name = selectable.name.ToLowerInvariant();
        if (name.Contains("close") || name.Contains("back") || name.Contains("cancel")) key = "ui_back";
        else if (name.Contains("buy") || name.Contains("claim") || name.Contains("equip") || name.Contains("action") || name.Contains("confirm")) key = "ui_confirm";
        else if (name.Contains("tab") || name.Contains("card") || name.Contains("select") || name.Contains("next") || name.Contains("prev")) key = "ui_select";
        AudioManager.Instance?.PlayUiInteraction(key);
    }
}

public class UiSfxPointerDown : MonoBehaviour, IPointerDownHandler
{
    private Button button;

    private void Awake()
    {
        button = GetComponent<Button>();
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left)
            return;

        if (button != null && !button.IsInteractable())
            return;

        AudioManager audio = AudioManager.Instance;

        if (audio == null)
            return;

        SFXLibrary sfx = audio.SFXLibrary;

        if (sfx != null && sfx.UiClick != null)
            audio.PlayUiInteraction("ui_press");
    }
}
