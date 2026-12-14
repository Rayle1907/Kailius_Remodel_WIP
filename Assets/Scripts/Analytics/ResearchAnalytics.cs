using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Services.Analytics;
using UnityEngine;

[assembly: InternalsVisibleTo("Assembly-CSharp-Editor")]

internal static class ResearchAnalytics
{
    private static readonly Queue<PendingEvent> pendingEvents = new Queue<PendingEvent>();

    internal static int PendingEventCount => pendingEvents.Count;
    internal static Func<Unity.Services.Analytics.Event, bool> RecorderOverride { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession()
    {
        pendingEvents.Clear();
        RecorderOverride = null;
    }

    public static bool RecordRunStarted(GauntletRunStartedEvent analyticsEvent) => Record(analyticsEvent);
    public static bool RecordDeath(PlayerDeathEvent analyticsEvent) => Record(analyticsEvent);
    public static bool RecordFailure(PlayerFailureEvent analyticsEvent) => Record(analyticsEvent);
    public static bool RecordOfferShown(ReviveOfferShownEvent analyticsEvent) => Record(analyticsEvent);
    public static bool RecordOfferResolved(ReviveOfferResolvedEvent analyticsEvent) => Record(analyticsEvent);
    public static bool RecordOutcome(ReviveOutcomeObservedEvent analyticsEvent) => Record(analyticsEvent);
    public static bool RecordRunEnded(GauntletRunEndedEvent analyticsEvent) => Record(analyticsEvent);
    public static bool RecordAttemptStarted(SegmentAttemptStartedEvent analyticsEvent) => Record(analyticsEvent);
    public static bool RecordAttemptEnded(SegmentAttemptEndedEvent analyticsEvent) => Record(analyticsEvent);
    public static bool RecordWallResetDone(WallResetDoneEvent analyticsEvent) => Record(analyticsEvent);
    public static bool RecordSurveyInvitationShown(SurveyInvitationShownEvent analyticsEvent) => RecordSurvey(analyticsEvent);
    public static bool RecordSurveyInvitationResolved(SurveyInvitationResolvedEvent analyticsEvent) => RecordSurvey(analyticsEvent);
    public static bool RecordSurveySubmitted(SurveySubmittedEvent analyticsEvent) =>
        analyticsEvent != null && ResearchAnalyticsBootstrap.HasAnalyticsConsent
        && Record(analyticsEvent, analyticsEvent.SurveyId);

    private static bool RecordSurvey(ResearchSurveyEvent analyticsEvent)
    {
        return ResearchAnalyticsBootstrap.HasAnalyticsConsent && Record(analyticsEvent);
    }

    private sealed class PendingEvent
    {
        public readonly Unity.Services.Analytics.Event AnalyticsEvent;
        public readonly string SurveyId;

        public PendingEvent(Unity.Services.Analytics.Event analyticsEvent, string surveyId)
        {
            AnalyticsEvent = analyticsEvent;
            SurveyId = surveyId;
        }
    }

    private static bool Record(Unity.Services.Analytics.Event analyticsEvent, string surveyId = null)
    {
        if (analyticsEvent == null || ResearchAnalyticsBootstrap.IsShuttingDown
            || !ResearchAnalyticsBootstrap.HasAnalyticsConsent)
        {
            return false;
        }

        if (!ResearchAnalyticsBootstrap.IsReady)
        {
            pendingEvents.Enqueue(new PendingEvent(analyticsEvent, surveyId));
            return true;
        }

        if (!FlushPendingEvents() || !Send(analyticsEvent))
        {
            pendingEvents.Enqueue(new PendingEvent(analyticsEvent, surveyId));
        }
        else if (!string.IsNullOrEmpty(surveyId))
        {
            ResearchSurvey.ClearPendingSubmission(surveyId);
        }
        return true;
    }

    internal static bool FlushPendingEvents()
    {
        if (ResearchAnalyticsBootstrap.IsShuttingDown || !ResearchAnalyticsBootstrap.IsReady) return false;
        if (!ResearchAnalyticsBootstrap.HasAnalyticsConsent)
        {
            DiscardPendingEvents();
            return false;
        }

        while (pendingEvents.Count > 0)
        {
            PendingEvent pendingEvent = pendingEvents.Peek();
            if (!Send(pendingEvent.AnalyticsEvent)) return false;
            pendingEvents.Dequeue();
            if (!string.IsNullOrEmpty(pendingEvent.SurveyId))
                ResearchSurvey.ClearPendingSubmission(pendingEvent.SurveyId);
        }
        return true;
    }

    internal static void DiscardPendingEvents() => pendingEvents.Clear();

    private static bool Send(Unity.Services.Analytics.Event analyticsEvent)
    {
        try
        {
            if (RecorderOverride != null) return RecorderOverride(analyticsEvent);
            AnalyticsService.Instance.RecordEvent(analyticsEvent);
            return true;
        }
        catch (Unity.Services.Core.ServicesInitializationException exception)
        {
            if (!ResearchAnalyticsBootstrap.IsShuttingDown && Application.isPlaying)
            {
                Debug.LogError($"Research Analytics lost its initialized service: {exception}");
            }
            return false;
        }
        catch (Exception exception)
        {
            Debug.LogError($"Research Analytics could not record an event: {exception}");
            return false;
        }
    }
}
