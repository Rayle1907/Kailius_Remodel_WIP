using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class GauntletReplayPrompt : MonoBehaviour
{
    private static GauntletReplayPrompt active;
    private static int dismissedFrame = -1;
    private Action replay;
    private Action dismissed;
    private GameObject previousSelection;
    [SerializeField] private ConfirmationPopupView authoredPopup;
    private float previousTimeScale;
    private bool closed;
    private bool sceneOwned;
    private bool openRequested;
    public static bool BlocksSettings => active != null || dismissedFrame == Time.frameCount;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetState()
    {
        active = null;
        dismissedFrame = -1;
    }

    public static GauntletReplayPrompt Show(LayeredButton buttonTemplate, Action onReplay, Action onDismiss = null)
    {
        if (Time.timeScale <= 0f) return null;
        return ShowConfirmation("UI/ReplayPopup", onReplay, onDismiss);
    }

    public static GauntletReplayPrompt ShowAbandon(Action onConfirm, Action onCancel = null)
    {
        return ShowConfirmation("UI/AbandonPopup", onConfirm, onCancel);
    }

    public static GauntletReplayPrompt ShowSurveyInvitation(Action onAnswer, Action onDecline)
    {
        return ShowConfiguredConfirmation("UI/AbandonPopup", onAnswer, onDecline,
            "Survey?", "Would you like to answer a short survey about your experience?",
            "Answer survey", "No thanks");
    }

    public static GauntletReplayPrompt ShowSavedProgressChoice(Action onNewGame, Action onContinue,
        GauntletReplayPrompt authoredPrompt)
    {
        if (authoredPrompt != null && authoredPrompt.TryShowAuthoredChoice(onNewGame, onContinue))
            return authoredPrompt;

        return null;
    }

    private bool TryShowAuthoredChoice(Action onNewGame, Action onContinue)
    {
        ConfirmationPopupView view = authoredPopup;
        if (BlocksSettings || view == null || view.ConfirmButton == null ||
            view.CancelButton == null || GetComponent<Canvas>() == null || EventSystem.current == null)
            return false;

        closed = false;
        sceneOwned = true;
        openRequested = true;
        replay = onNewGame;
        dismissed = onContinue;
        previousSelection = EventSystem.current.currentSelectedGameObject;
        previousTimeScale = Time.timeScale;
        active = this;

        ConfigureButtons(view);
        if (!gameObject.activeSelf) gameObject.SetActive(true);
        openRequested = false;

        Time.timeScale = 0f;
        EventSystem.current.SetSelectedGameObject(view.CancelButton.gameObject);
        return true;
    }

    private static GauntletReplayPrompt ShowConfirmation(string prefabPath, Action onConfirm, Action onCancel)
    {
        return ShowConfirmation(prefabPath, onConfirm, onCancel, null, null, null, null);
    }

    private static GauntletReplayPrompt ShowConfiguredConfirmation(string prefabPath, Action onConfirm,
        Action onCancel, string heading, string message, string confirmLabel, string cancelLabel)
    {
        return ShowConfirmation(prefabPath, onConfirm, onCancel, heading, message, confirmLabel, cancelLabel);
    }

    private static GauntletReplayPrompt ShowConfirmation(string prefabPath, Action onConfirm, Action onCancel,
        string heading, string message, string confirmLabel, string cancelLabel)
    {
        if (BlocksSettings) return null;
        GameObject prefabRoot = Resources.Load<GameObject>(prefabPath);
        ConfirmationPopupView prefab = prefabRoot != null ? prefabRoot.GetComponent<ConfirmationPopupView>() : null;
        if (prefab == null || EventSystem.current == null)
        {
            Debug.LogError("Gauntlet confirmation needs the " + prefabPath + " prefab and an active EventSystem.");
            return null;
        }
        GameObject root = new GameObject("Gauntlet Replay Prompt", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        GauntletReplayPrompt prompt = root.AddComponent<GauntletReplayPrompt>();
        active = prompt;
        prompt.replay = onConfirm;
        prompt.dismissed = onCancel;
        prompt.previousSelection = EventSystem.current.currentSelectedGameObject;
        prompt.previousTimeScale = Time.timeScale;
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 200;
        MobileDialogLayout.Configure(root);
        RectTransform blocker = Panel(root.transform, "Input Blocker", new Color(0f, 0f, 0f, 0.7f));
        blocker.gameObject.AddComponent<MobileSafeAreaFullScreen>();
        blocker.anchorMin = Vector2.zero;
        blocker.anchorMax = Vector2.one;
        blocker.offsetMin = blocker.offsetMax = Vector2.zero;
        MobileSafeArea safeArea = root.AddComponent<MobileSafeArea>();
        Button exploreButton = prompt.BuildDialog(safeArea.ContentRoot, prefab);
        if (heading != null && !prompt.ConfigureDialog(prefab, heading, message, confirmLabel, cancelLabel))
        {
            prompt.Release();
            Destroy(root);
            return null;
        }
        Time.timeScale = 0f;
        EventSystem.current.SetSelectedGameObject(exploreButton.gameObject);
        return prompt;
    }

    private bool ConfigureDialog(ConfirmationPopupView prefab, string heading, string message,
        string confirmLabel, string cancelLabel)
    {
        ConfirmationPopupView instance = GetComponentInChildren<ConfirmationPopupView>(true);
        if (instance == null)
        {
            Debug.LogError("Gauntlet confirmation could not find its configured popup instance.");
            return false;
        }
        if (instance.Configure(heading, message, confirmLabel, cancelLabel)) return true;
        Debug.LogError("Gauntlet confirmation popup is missing its text or button references.", prefab);
        return false;
    }

    private Button BuildDialog(Transform parent, ConfirmationPopupView prefab)
    {
        ConfirmationPopupView view = Instantiate(prefab, parent, false);
        return ConfigureButtons(view);
    }

    private Button ConfigureButtons(ConfirmationPopupView view)
    {
        Button replayButton = view.ConfirmButton;
        Button exploreButton = view.CancelButton;
        replayButton.onClick = new Button.ButtonClickedEvent();
        exploreButton.onClick = new Button.ButtonClickedEvent();
        replayButton.onClick.AddListener(() => Close(true));
        exploreButton.onClick.AddListener(() => Close(false));
        Navigation replayNavigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnRight = exploreButton, selectOnDown = exploreButton };
        Navigation exploreNavigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = replayButton, selectOnUp = replayButton };
        replayButton.navigation = replayNavigation;
        exploreButton.navigation = exploreNavigation;
        return exploreButton;
    }

    private static RectTransform Panel(Transform parent, string name, Color color)
    {
        GameObject panel = new GameObject(name, typeof(RectTransform), typeof(Image));
        RectTransform rect = (RectTransform)panel.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        panel.GetComponent<Image>().color = color;
        return rect;
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape)) Dismiss();
    }

    public void Dismiss() => Close(false);

    private void Close(bool accept)
    {
        if (closed) return;
        Action action = accept ? replay : dismissed;
        Release();
        if (sceneOwned)
        {
            gameObject.SetActive(false);
        }
        else
        {
            gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(gameObject);
            else DestroyImmediate(gameObject);
        }
        action?.Invoke();
    }

    private void OnEnable()
    {
        if (Application.isPlaying && authoredPopup != null && !openRequested)
            gameObject.SetActive(false);
    }

    private void Release()
    {
        if (closed) return;
        closed = true;
        replay = null;
        dismissed = null;
        if (active != this) return;
        active = null;
        dismissedFrame = Time.frameCount;
        Time.timeScale = previousTimeScale;
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(previousSelection != null && previousSelection.activeInHierarchy ? previousSelection : null);
    }

    private void OnDisable() => Release();
}
