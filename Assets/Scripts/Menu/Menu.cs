using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public class Menu : MonoBehaviour {

    [SerializeField] private GauntletReplayPrompt savedProgressPopup;

    public void PlayGame () {
        if (!ResearchAnalyticsBootstrap.HasAnalyticsConsent) {
            MobilePrivacyControls.ShowRequiredConsent();
            return;
        }
        if (GauntletReplayPrompt.BlocksSettings) return;
#if UNITY_WEBGL && !UNITY_EDITOR
        if (GameProgressSave.TryGetSavedScene(out string savedScene)) {
            GauntletReplayPrompt prompt = GauntletReplayPrompt.ShowSavedProgressChoice(
                StartNewGame,
                () => ContinueGame(savedScene),
                savedProgressPopup);
            if (prompt != null) return;
            ContinueGame(savedScene);
            return;
        }
#endif
        StartNewGame();
    }

    private void StartNewGame() {
        GauntletProgress.StartNewGame();
        GameProgressSave.Clear();
        PlayerPrefs.SetInt("AttackDamage", 0);
        PlayerPrefs.SetInt("Defense", 0);
        PlayerPrefs.SetInt("Score", 0);
        PlayerPrefs.SetInt("ScoreCoins", 0);
        PlayerPrefs.SetInt("ScoreGems", 0);
        PlayerPrefs.SetInt("ScoreStars", 0);
        PlayerPrefs.Save();
        Debug.Log("Menu.PlayGame loading Scene_1");
        SceneManager.LoadScene("Scene_1");
    }

    private static void ContinueGame(string sceneName) {
        SceneManager.LoadScene(sceneName);
    }

    public void ResumeGame() {
        Time.timeScale = 1;  
    }

    public void QuitGame () {
        if (ResearchSurveyPrompt.IsOpen) return;
        if (ResearchSurvey.TryShowGameQuitInvitation(() => Application.Quit(), TMP_Settings.defaultFontAsset)) return;
        Application.Quit();
    }

    public void PlayAgain() {
        Time.timeScale = 1;

        Scene currentScene = SceneManager.GetActiveScene();
        if (GauntletHealthDropRules.IsGauntletScene(currentScene.name))
            GauntletProgress.ClearAttempt(currentScene.name);
        GameProgressSave.ClearCheckpoint();

        if (GauntletRunTracker.Instance != null) {
            GauntletRunTracker.Instance.SetNextRunStartReason("retry_button");
            GauntletRunTracker.Instance.RestartCurrentRun();
        }

        SceneManager.LoadScene(currentScene.name);
    }
}
