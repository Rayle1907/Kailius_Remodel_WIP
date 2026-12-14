using System;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class ResearchSurvey : MonoBehaviour
{
    private const string EligibleKey = "research_survey_eligible_playthrough_v1";
    private const string SubmittedKey = "research_survey_submitted_playthrough_v1";
    private const string PendingSubmissionKey = "research_survey_pending_submission_v1";
    private const string ClearInvitationKey = "research_survey_clear_invitation_playthrough_v1";
    private const string InvitationHistoryKey = "research_survey_invitation_history_v1";
    private const string FirstClearMilestone = "first_clear";
    private const string MenuExitMilestone = "gauntlet_menu_exit";
    private const string GameQuitMilestone = "game_quit";
    private static ResearchSurveyResponse activeResponse;
    private bool applicationPaused;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession() => activeResponse = null;

    private void Update()
    {
        if (applicationPaused || Time.timeScale <= 0f || ResearchSurveyPrompt.IsOpen) return;
        GauntletRunTracker tracker = GauntletRunTracker.Instance;
        if (tracker == null || !tracker.IsCurrentSceneGauntlet) return;
        string playthroughId = ResearchPlayerState.PlaythroughId;
        if (PlayerPrefs.GetString(SubmittedKey) != playthroughId
            && PlayerPrefs.GetString(EligibleKey) != playthroughId)
        {
            PlayerPrefs.SetString(EligibleKey, playthroughId);
            PlayerPrefs.Save();
        }
    }

    private void OnApplicationPause(bool paused) => applicationPaused = paused;

    public static bool TryShowRunExitInvitation(Action onLeave, TMP_FontAsset font) =>
        TryShowInvitation(MenuExitMilestone, onLeave, font, true, false);

    public static bool TryShowPortalExitInvitation(Scene scene, Action onContinue, TMP_FontAsset font) =>
        scene.IsValid() && scene == SceneManager.GetActiveScene()
        && TryShowInvitation(scene.name == "1_1Gauntlet" ? FirstClearMilestone : scene.name, onContinue, font,
            false, false);

    public static bool TryShowGameQuitInvitation(Action onQuit, TMP_FontAsset font) =>
        TryShowInvitation(GameQuitMilestone, onQuit, font, false, false);

    private static bool TryShowInvitation(string milestone, Action onClose, TMP_FontAsset font, bool worldExit,
        bool useAbandonStyle)
    {
        if (ResearchSurveyPrompt.IsOpen) return false;
        if (!ResearchAnalyticsBootstrap.HasAnalyticsConsent || ResearchAnalyticsBootstrap.IsShuttingDown)
            return false;
        GauntletRunTracker tracker = GauntletRunTracker.Instance;
        bool inGauntlet = tracker != null && tracker.IsCurrentSceneGauntlet;
        if (!worldExit && milestone != GameQuitMilestone && !inGauntlet && !useAbandonStyle) return false;
        string playthroughId = ResearchPlayerState.PlaythroughId;
        if (PlayerPrefs.GetString(SubmittedKey) == playthroughId) return false;

        string history = PlayerPrefs.GetString(InvitationHistoryKey);
        string[] entries = history.Split('|');
        if (entries[0] != playthroughId)
        {
            history = PlayerPrefs.GetString(ClearInvitationKey) == playthroughId
                ? playthroughId + "|" + FirstClearMilestone
                : playthroughId;
            entries = history.Split('|');
        }
        if (entries.Length >= 3 || Array.IndexOf(entries, milestone, 1) >= 0) return false;

        ResearchSurveyResponse response = new ResearchSurveyResponse(playthroughId,
            SceneManager.GetActiveScene().name, ResearchPlayerState.OfferVariant,
            GauntletRunTracker.ExperimentVersion, ResearchPlayerState.PlayerId,
            !worldExit && inGauntlet ? tracker.CurrentRunId : null,
            !worldExit && inGauntlet ? tracker.CurrentGauntletSessionId : null);
        if (!ResearchSurveyPrompt.Show(response, onClose, font, useAbandonStyle)) return false;
        activeResponse = response;
        PlayerPrefs.SetString(InvitationHistoryKey, history + "|" + milestone);
        PlayerPrefs.Save();
        ResearchAnalytics.RecordSurveyInvitationShown(new SurveyInvitationShownEvent(response));
        return true;
    }

    public static bool Submit(ResearchSurveyResponse response)
    {
        if (response == null || response.AnsweredCount == 0
            || !ResearchAnalyticsBootstrap.HasAnalyticsConsent
            || !ResearchAnalyticsBootstrap.IsReady
            || response.AnalyticsSuppressed
            || PlayerPrefs.GetString(SubmittedKey) == response.PlaythroughId) return false;
        PlayerPrefs.SetString(PendingSubmissionKey, response.ToPersistentJson());
        PlayerPrefs.Save();
        if (!ResearchAnalytics.RecordSurveySubmitted(new SurveySubmittedEvent(response))) return false;
        PlayerPrefs.SetString(SubmittedKey, response.PlaythroughId);
        PlayerPrefs.Save();
        if (activeResponse == response) activeResponse = null;
        return true;
    }

    internal static void RetryPendingSubmission()
    {
        if (!PlayerPrefs.HasKey(PendingSubmissionKey) || !ResearchAnalyticsBootstrap.HasAnalyticsConsent
            || ResearchAnalyticsBootstrap.IsShuttingDown || !ResearchAnalyticsBootstrap.IsReady)
            return;

        try
        {
            ResearchSurveyResponse response = ResearchSurveyResponse.FromPersistentJson(
                PlayerPrefs.GetString(PendingSubmissionKey));
            PlayerPrefs.SetString(SubmittedKey, response.PlaythroughId);
            PlayerPrefs.Save();
            ResearchAnalytics.RecordSurveySubmitted(new SurveySubmittedEvent(response));
        }
        catch (Exception exception)
        {
            Debug.LogError($"Research Analytics could not restore a pending survey response: {exception}");
            DiscardPendingSubmission();
        }
    }

    internal static void ClearPendingSubmission(string surveyId)
    {
        if (!PlayerPrefs.HasKey(PendingSubmissionKey)) return;
        try
        {
            ResearchSurveyResponse response = ResearchSurveyResponse.FromPersistentJson(
                PlayerPrefs.GetString(PendingSubmissionKey));
            if (response.SurveyId != surveyId) return;
        }
        catch (Exception)
        {
            return;
        }
        DiscardPendingSubmission();
    }

    internal static void DiscardPendingSubmission()
    {
        PlayerPrefs.DeleteKey(PendingSubmissionKey);
        PlayerPrefs.Save();
    }

    public static bool ResolveInvitation(ResearchSurveyResponse response, bool accepted)
    {
        if (response == null || response.AnalyticsSuppressed || !ResearchAnalyticsBootstrap.HasAnalyticsConsent)
        {
            return false;
        }

        bool recorded = ResearchAnalytics.RecordSurveyInvitationResolved(
            new SurveyInvitationResolvedEvent(response, accepted));
        if (!accepted && activeResponse == response) activeResponse = null;
        return recorded;
    }

    public static void SuppressPendingAnalytics()
    {
        if (activeResponse != null) activeResponse.SuppressAnalytics();
        DiscardPendingSubmission();
    }
}
