using System;
using Unity.Services.Core;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class GauntletRunTracker : MonoBehaviour
{
    public const string ExperimentVersion = "revive_study_v4";
    private const double WallResetAttemptStartTimeoutSeconds = 5.0;

    public static GauntletRunTracker Instance { get; private set; }

    public string CurrentRunId { get; private set; }
    public string CurrentGauntletSessionId { get; private set; }
    public string CurrentSegmentId { get; private set; }
    public bool IsCurrentSceneGauntlet { get; private set; }
    public int DeathsInCurrentRun => deathsInRun;
    public int DeathsInCurrentGauntletSession => deathsInGauntletSession;
    public bool HasPendingOffer => pendingOffer != null && !pendingOffer.Resolved;
    public int CurrentOfferPrice => pendingOffer == null ? 0 : pendingOffer.Price;
    public bool CanAffordPendingOffer => pendingOffer != null
        && CanAffordRevive(ResearchPlayerState.PremiumCurrencyBalance, pendingOffer.Price);

    private string currentSceneName;
    private string currentGauntletId;
    private string currentRunStartReason;
    private string pendingRunStartReason;
    private int deathsInSegment;
    private int deathsInRun;
    private int deathsInGauntletSession;
    private int acceptedRevives;
    // These survive scene object recreation while the application remains in
    // the same gauntlet session.
    private static string persistentGauntletSessionId;
    private static int persistentGauntletDeaths;
    private double runStartedAt;
    private double lastDeathAt = -1;
    private double lastFailureAt = -1;
    private bool startEventRecorded;
    private bool runTelemetrySuppressed;
    private PendingOffer pendingOffer;
    private PendingWallReset pendingWallReset;
    private int latestCheckpointRespawnStartVersion;
    private string lastDeathAttemptId = string.Empty;
    private readonly CheckpointAttemptCoordinator attemptCoordinator = new CheckpointAttemptCoordinator();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSession()
    {
        Instance = null;
        persistentGauntletSessionId = null;
        persistentGauntletDeaths = 0;
    }

    private sealed class PendingOffer
    {
        public string OfferId;
        public int Price;
        public int OfferNumber;
        public int BalanceBefore;
        public double ShownAt;
        public double? DecisionStartedAt;
        public double ResolvedAt;
        public float DecisionSeconds => (float)(ResolvedAt - (DecisionStartedAt ?? ShownAt));
        public bool Resolved;
        public string Response;
        public string AttemptId;
        public bool ShownEventRecorded;
        public bool ResolvedEventRecorded;
        public bool AnalyticsSuppressed;
    }

    private sealed class PendingWallReset
    {
        public string Token;
        public string OfferVariant;
        public string SceneName;
        public string PlaythroughId;
        public string RunId;
        public string GauntletSessionId;
        public string SegmentId;
        public string ResetReason;
        public float WallDistance;
        public bool WallActive;
        public double ExpiresAt;
        public int ExpectedStartVersion;
    }

    private void OnEnable()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }

        Instance = this;
        // Keep the tracker alive across scene reloads so retries remain part of
        // the same gauntlet session. The session is reset explicitly when the
        // player leaves the gauntlet.
        DontDestroyOnLoad(gameObject);
        SceneManager.activeSceneChanged += OnActiveSceneChanged;
        ResearchAnalyticsBootstrap.AnalyticsReady += OnAnalyticsReady;
        SceneManager.sceneLoaded += OnAttemptSceneLoaded;
        if (string.IsNullOrEmpty(CurrentRunId))
        {
            StartRunForScene(SceneManager.GetActiveScene(), "application_start");
        }
    }

    private void OnDisable()
    {
        SceneManager.activeSceneChanged -= OnActiveSceneChanged;
        ResearchAnalyticsBootstrap.AnalyticsReady -= OnAnalyticsReady;
        SceneManager.sceneLoaded -= OnAttemptSceneLoaded;
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            ResearchAnalyticsBootstrap.AnalyticsReady -= OnAnalyticsReady;
            SceneManager.sceneLoaded -= OnAttemptSceneLoaded;
            Instance = null;
        }
    }

    public void PrepareForShutdown()
    {
        try
        {
            EndActiveAttempt("unresolved", "application_quit");
            if (pendingOffer != null && !pendingOffer.Resolved) ResolveOffer("quit");
            EndCurrentRun("application_quit");
        }
        catch (ServicesInitializationException)
        {
        }
        catch (NullReferenceException)
        {
        }
    }

    public void SuppressPendingAnalytics()
    {
        if (pendingOffer != null) pendingOffer.AnalyticsSuppressed = true;
        if (IsCurrentSceneGauntlet) runTelemetrySuppressed = true;
        attemptCoordinator.SuppressCurrentTelemetry();
        pendingWallReset = null;
    }

    public void BeginTelemetryAfterConsentGrant()
    {
        if (!ResearchAnalyticsBootstrap.HasAnalyticsConsent || !IsCurrentSceneGauntlet
            || (!runTelemetrySuppressed && startEventRecorded))
        {
            return;
        }

        if (pendingOffer != null) pendingOffer.AnalyticsSuppressed = true;
        CurrentRunId = Guid.NewGuid().ToString("N");
        deathsInRun = 0;
        acceptedRevives = 0;
        lastDeathAt = -1;
        lastFailureAt = -1;
        lastDeathAttemptId = string.Empty;
        runStartedAt = Time.realtimeSinceStartupAsDouble;
        currentRunStartReason = "consent_granted";
        startEventRecorded = false;
        runTelemetrySuppressed = false;
        TryRecordRunStarted();
    }

    public void SetSegment(string segmentId)
    {
        if (!string.IsNullOrWhiteSpace(segmentId) && segmentId != CurrentSegmentId)
        {
            CurrentSegmentId = segmentId;
            deathsInSegment = 0;
        }
    }

    public void ReachCheckpoint(Transform checkpoint)
    {
        if (attemptCoordinator.ReachCheckpoint(checkpoint, Time.frameCount))
        {
            RecordPostDecisionOutcome("next_checkpoint_reached");
            SetSegment(attemptCoordinator.SegmentId ?? currentSceneName);
        }
    }

    public void ChooseAttemptRoute(PlayerController player, AnalyticsSegmentDefinition segment)
    {
        if (IsCurrentSceneGauntlet && !string.IsNullOrEmpty(CurrentRunId)
            && attemptCoordinator.ChooseRoute(player, segment, Time.frameCount))
            SetSegment(attemptCoordinator.SegmentId);
    }

    public void BeginAttemptAfterRespawn(string reason)
    {
        int startVersion = attemptCoordinator.Schedule(reason, Time.frameCount + 1);
        if (string.Equals(reason, "checkpoint_respawn", StringComparison.Ordinal))
            latestCheckpointRespawnStartVersion = startVersion;
        if (pendingWallReset == null || pendingWallReset.ExpectedStartVersion != 0) return;

        bool matchesCheckpointRespawn = string.Equals(reason, "checkpoint_respawn", StringComparison.Ordinal)
            && string.Equals(pendingWallReset.ResetReason, "checkpoint_respawn", StringComparison.Ordinal)
            && pendingWallReset.SceneName == currentSceneName
            && pendingWallReset.RunId == CurrentRunId
            && startVersion != 0;
        if (matchesCheckpointRespawn)
        {
            pendingWallReset.ExpectedStartVersion = startVersion;
            return;
        }

        FinalizePendingWallReset();
    }

    private void Update()
    {
        attemptCoordinator.Tick(Time.frameCount, Time.unscaledDeltaTime, Time.timeScale,
            IsCurrentSceneGauntlet, CurrentRunId);
        ResolvePendingWallReset();
    }

    public string RecordWallResetDone(float wallDistance, bool wallActive,
        string wallResetReason, string segmentId, string sceneName)
    {
        if (!ResearchAnalyticsBootstrap.HasAnalyticsConsent || ResearchAnalyticsBootstrap.IsShuttingDown)
            return null;

        PendingWallReset measurement = new PendingWallReset
        {
            Token = Guid.NewGuid().ToString("N"),
            OfferVariant = ResearchPlayerState.OfferVariant,
            SceneName = string.IsNullOrWhiteSpace(sceneName) ? currentSceneName : sceneName,
            PlaythroughId = ResearchPlayerState.PlaythroughId,
            RunId = CurrentRunId ?? string.Empty,
            GauntletSessionId = CurrentGauntletSessionId ?? string.Empty,
            SegmentId = string.IsNullOrWhiteSpace(segmentId)
                ? (string.IsNullOrWhiteSpace(CurrentSegmentId) ? sceneName : CurrentSegmentId)
                : segmentId,
            ResetReason = wallResetReason ?? "unknown",
            WallDistance = wallDistance,
            WallActive = wallActive,
            ExpiresAt = Time.realtimeSinceStartupAsDouble + WallResetAttemptStartTimeoutSeconds
        };

        string attemptId = attemptCoordinator.TelemetryAttemptId;
        if (string.Equals(measurement.ResetReason, "checkpoint_respawn", StringComparison.Ordinal))
        {
            if (attemptCoordinator.PendingStartVersion != 0
                && string.Equals(attemptCoordinator.PendingStartReason, "checkpoint_respawn", StringComparison.Ordinal)
                && attemptCoordinator.PendingStartVersion == latestCheckpointRespawnStartVersion)
            {
                measurement.ExpectedStartVersion = latestCheckpointRespawnStartVersion;
                pendingWallReset = measurement;
                return measurement.Token;
            }

            if (!string.IsNullOrEmpty(attemptId)
                && attemptCoordinator.TelemetryStartVersion != 0
                && attemptCoordinator.TelemetryStartVersion == latestCheckpointRespawnStartVersion)
            {
                RecordWallResetEvent(measurement, attemptId);
                return null;
            }

            RecordWallResetEvent(measurement, string.Empty);
            return null;
        }

        RecordWallResetEvent(measurement, attemptId ?? string.Empty);
        return null;
    }

    public void FinalizePendingWallResetDone(string token)
    {
        if (pendingWallReset != null && pendingWallReset.Token == token)
            FinalizePendingWallReset();
    }

    private void ResolvePendingWallReset()
    {
        if (pendingWallReset == null) return;
        if (!ResearchAnalyticsBootstrap.HasAnalyticsConsent || ResearchAnalyticsBootstrap.IsShuttingDown)
        {
            pendingWallReset = null;
            return;
        }

        PendingWallReset measurement = pendingWallReset;
        if (Time.realtimeSinceStartupAsDouble >= measurement.ExpiresAt
            || measurement.SceneName != currentSceneName
            || measurement.RunId != (CurrentRunId ?? string.Empty))
        {
            FinalizePendingWallReset();
            return;
        }

        if (measurement.ExpectedStartVersion == 0) return;
        if (attemptCoordinator.TelemetryStartVersion == measurement.ExpectedStartVersion)
        {
            RecordPendingWallReset(attemptCoordinator.TelemetryAttemptId ?? string.Empty);
            return;
        }

        if (attemptCoordinator.PendingStartVersion != measurement.ExpectedStartVersion)
            FinalizePendingWallReset();
    }

    private void FinalizePendingWallReset()
    {
        if (pendingWallReset == null) return;
        PendingWallReset measurement = pendingWallReset;
        string attemptId = string.Empty;
        if (measurement.ExpectedStartVersion != 0
            && measurement.SceneName == currentSceneName
            && measurement.RunId == (CurrentRunId ?? string.Empty)
            && attemptCoordinator.TelemetryStartVersion == measurement.ExpectedStartVersion)
        {
            attemptId = attemptCoordinator.TelemetryAttemptId ?? string.Empty;
        }

        RecordPendingWallReset(attemptId);
    }

    private void RecordPendingWallReset(string attemptId)
    {
        if (pendingWallReset == null) return;
        PendingWallReset measurement = pendingWallReset;
        pendingWallReset = null;
        RecordWallResetEvent(measurement, attemptId);
    }

    private static void RecordWallResetEvent(PendingWallReset measurement, string attemptId)
    {
        ResearchTelemetryContext context = ResearchTelemetryEvent.CaptureContext(
            measurement.OfferVariant, measurement.SceneName, measurement.PlaythroughId,
            measurement.RunId, measurement.GauntletSessionId);
        ResearchAnalytics.RecordWallResetDone(new WallResetDoneEvent(context)
        {
            AttemptId = attemptId ?? string.Empty,
            SegmentId = measurement.SegmentId ?? string.Empty,
            WallDistance = measurement.WallDistance,
            WallActive = measurement.WallActive,
            WallResetReason = measurement.ResetReason
        });
    }

    private void EndActiveAttempt(string outcome, string reason)
    {
        attemptCoordinator.End(outcome, reason);
    }

    public void RecordPlayerDeath(string causeOfDeath, int healthBeforeDeath)
    {
        string failedAttemptId = attemptCoordinator.TelemetryAttemptId ?? string.Empty;
        lastDeathAttemptId = failedAttemptId;
        EndActiveAttempt("failure", "death:" + (string.IsNullOrWhiteSpace(causeOfDeath) ? "unknown" : causeOfDeath));
        // If a revive was accepted, the outcome is not known until a later
        // gameplay event. A new death is the first definitive "died_again"
        // outcome.
        if (pendingOffer != null && pendingOffer.Resolved)
        {
            RecordPostDecisionOutcome("died_again");
        }

        deathsInSegment++;
        deathsInRun++;
        int totalDeaths = ResearchPlayerState.IncrementTotalDeaths();
        double now = Time.realtimeSinceStartupAsDouble;
        double sinceLastDeath = lastDeathAt < 0
            ? now - runStartedAt
            : now - lastDeathAt;
        lastDeathAt = now;
        if (IsCurrentSceneGauntlet)
        {
            deathsInGauntletSession++;
            persistentGauntletDeaths = deathsInGauntletSession;
        }
        bool offerEligible = IsCurrentSceneGauntlet && ShouldShowOffer(deathsInGauntletSession);

        PlayerDeathEvent deathEvent = new PlayerDeathEvent(CaptureTelemetryContext(CurrentRunId))
        {
            SegmentId = CurrentSegmentId,
            DeathTotal = totalDeaths,
            DeathInSegment = deathsInSegment,
            DeathInGauntletSession = deathsInGauntletSession,
            SinceLastDeath = (float)sinceLastDeath,
            Cause = string.IsNullOrWhiteSpace(causeOfDeath) ? "unknown" : causeOfDeath,
            HealthBefore = healthBeforeDeath,
            Balance = ResearchPlayerState.PremiumCurrencyBalance,
            OfferEligible = offerEligible,
            // The offer UI is created after this event is recorded. The
            // definitive record of an actually displayed offer is the
            // separate revive_offer_shown event, so do not infer it from
            // schedule eligibility here.
            OfferShown = false,
            AttemptId = failedAttemptId
        };
        ResearchAnalytics.RecordDeath(deathEvent);
    }

    private ResearchTelemetryContext CaptureTelemetryContext(string runId)
    {
        return ResearchTelemetryEvent.CaptureContext(ResearchPlayerState.OfferVariant, currentSceneName,
            ResearchPlayerState.PlaythroughId, runId, CurrentGauntletSessionId);
    }

    public void RecordPlayerFailure(string failureReason, int healthBeforeFailure, int healthAfterFailure, bool endsAttempt = true)
    {
        if (!IsCurrentSceneGauntlet
            && currentSceneName != "Scene_1" && currentSceneName != "Scene_2" && currentSceneName != "Scene_3")
            return;

        string failedAttemptId = attemptCoordinator.TelemetryAttemptId ?? string.Empty;
        if (endsAttempt) EndActiveAttempt("failure", string.IsNullOrWhiteSpace(failureReason) ? "forced_reset" : failureReason);

        double now = Time.realtimeSinceStartupAsDouble;
        double sinceLastFailure = lastFailureAt < 0 ? -1 : now - lastFailureAt;
        lastFailureAt = now;
        ResearchAnalytics.RecordFailure(new PlayerFailureEvent(CaptureTelemetryContext(CurrentRunId))
        {
            SegmentId = CurrentSegmentId,
            DeathTotal = ResearchPlayerState.TotalDeaths,
            DeathInSegment = deathsInSegment,
            DeathInGauntletSession = deathsInGauntletSession,
            FailureReason = string.IsNullOrWhiteSpace(failureReason) ? "unknown" : failureReason,
            HealthBefore = healthBeforeFailure,
            HealthAfter = healthAfterFailure,
            Balance = ResearchPlayerState.PremiumCurrencyBalance,
            SinceLastFailure = (float)sinceLastFailure,
            AttemptId = failedAttemptId
        });
    }

    public static bool ShouldShowOffer(int deathNumberInGauntlet)
    {
        return deathNumberInGauntlet > 0;
    }

    public static int GetRevivePrice(int zeroBasedOfferIndex)
    {
        if (zeroBasedOfferIndex < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(zeroBasedOfferIndex));
        }

        return 1 << Mathf.Min(zeroBasedOfferIndex, 30);
    }

    public static bool CanAffordRevive(int balance, int revivePrice)
    {
        return balance >= 0 && revivePrice > 0 && balance >= revivePrice;
    }

    public int GetNextRevivePrice()
    {
        return GetRevivePrice(ResearchPlayerState.GetGauntletRevivePurchaseCount(currentGauntletId));
    }

    public bool ResetDebugEmbersAndOffers()
    {
        if (!IsCurrentSceneGauntlet || HasPendingOffer)
        {
            return false;
        }

        return ResearchPlayerState.ResetEmbersAndGauntletOfferCount(currentGauntletId);
    }

    public string RecordOfferShown()
    {
        if (!IsCurrentSceneGauntlet || pendingOffer != null && !pendingOffer.Resolved)
        {
            return null;
        }

        int price = GetNextRevivePrice();
        pendingOffer = new PendingOffer
        {
            OfferId = Guid.NewGuid().ToString("N"),
            Price = price,
            OfferNumber = ResearchPlayerState.AdvanceGauntletOfferCount(currentGauntletId),
            BalanceBefore = ResearchPlayerState.PremiumCurrencyBalance,
            ShownAt = Time.realtimeSinceStartupAsDouble,
            AttemptId = lastDeathAttemptId,
            AnalyticsSuppressed = !ResearchAnalyticsBootstrap.HasAnalyticsConsent
        };

        TryRecordPendingOfferEvents();

        return pendingOffer.OfferId;
    }

    public bool BeginOfferDecision()
    {
        if (pendingOffer == null || pendingOffer.Resolved) return false;
        if (!pendingOffer.DecisionStartedAt.HasValue)
            pendingOffer.DecisionStartedAt = Time.realtimeSinceStartupAsDouble;
        return true;
    }

    public bool ResolveOffer(string response)
    {
        if (pendingOffer == null || pendingOffer.Resolved || !IsValidResponse(response))
        {
            return false;
        }

        if (response != "quit" && !pendingOffer.DecisionStartedAt.HasValue) return false;

        if (response == "accepted" && !ResearchPlayerState.TrySpendPremiumCurrency(pendingOffer.Price))
        {
            return false;
        }

        pendingOffer.Resolved = true;
        pendingOffer.Response = response;
        pendingOffer.ResolvedAt = Time.realtimeSinceStartupAsDouble;
        if (response == "accepted")
        {
            ResearchPlayerState.AdvanceGauntletRevivePurchaseCount(currentGauntletId);
            acceptedRevives++;
        }

        TryRecordPendingOfferEvents();

        return true;
    }

    public void RecordPostDecisionOutcome(string outcome)
    {
        if (pendingOffer == null || !pendingOffer.Resolved || string.IsNullOrWhiteSpace(outcome))
        {
            return;
        }

        if (!pendingOffer.AnalyticsSuppressed)
        {
            ReviveOutcomeObservedEvent outcomeEvent = new ReviveOutcomeObservedEvent(CaptureTelemetryContext(CurrentRunId))
            {
                OfferId = pendingOffer.OfferId,
                Outcome = outcome,
                SecondsAfterDecision = (float)(Time.realtimeSinceStartupAsDouble - pendingOffer.ResolvedAt),
                SegmentId = CurrentSegmentId,
                AttemptId = pendingOffer.AttemptId
            };
            ResearchAnalytics.RecordOutcome(outcomeEvent);
        }

        pendingOffer = null;
    }

    public void EndSegmentForExit(Portal exit)
    {
        attemptCoordinator.ReachExit(exit);
    }

    public void EndCurrentRun(string reason)
    {
        FinalizePendingWallReset();
        if (string.IsNullOrEmpty(CurrentRunId) || !IsCurrentSceneGauntlet)
        {
            return;
        }

        if (startEventRecorded && !runTelemetrySuppressed)
        {
            Stats player = null;
            GauntletRequirements requirements = null;
            foreach (Stats candidate in FindObjectsByType<Stats>())
                if (candidate.gameObject.scene.name == currentSceneName) { player = candidate; break; }
            foreach (GauntletRequirements candidate in FindObjectsByType<GauntletRequirements>())
                if (candidate.gameObject.scene.name == currentSceneName) { requirements = candidate; break; }
            GauntletRunEndedEvent endedEvent = new GauntletRunEndedEvent(CaptureTelemetryContext(CurrentRunId))
            {
                GauntletId = currentGauntletId,
                OffersShown = ResearchPlayerState.GetGauntletOfferCount(currentGauntletId),
                NextRevivePrice = GetNextRevivePrice(),
                ExitCheckpoint = CurrentSegmentId,
                ExitHealth = player == null ? -1 : player.health,
                DefeatedRequiredEnemies = requirements == null ? -1 : requirements.DefeatedCount,
                TotalRequiredEnemies = requirements == null ? -1 : requirements.RequiredCount,
                EndReason = string.IsNullOrWhiteSpace(reason) ? "unknown" : reason,
                RunDuration = (float)(Time.realtimeSinceStartupAsDouble - runStartedAt),
                RunDeaths = deathsInRun,
                AcceptedRevives = acceptedRevives,
                FinalBalance = ResearchPlayerState.PremiumCurrencyBalance,
            };
            ResearchAnalytics.RecordRunEnded(endedEvent);
        }

        EndActiveAttempt("unresolved", reason);
        attemptCoordinator.CancelPendingStart();
        CurrentRunId = null;
    }

    public void RestartCurrentRun()
    {
        EndCurrentRun("restarted");
    }

    public void SetNextRunStartReason(string reason)
    {
        pendingRunStartReason = string.IsNullOrWhiteSpace(reason) ? "unknown" : reason;
    }

    private void OnActiveSceneChanged(Scene previous, Scene next)
    {
        bool movingWithinGauntlet = IsCurrentSceneGauntlet
            && IsGauntletSceneName(next.name)
            && !string.Equals(previous.name, next.name, StringComparison.OrdinalIgnoreCase);

        if (IsCurrentSceneGauntlet && !movingWithinGauntlet)
        {
            string endReason = next.name.Equals("Menu", StringComparison.OrdinalIgnoreCase)
                ? "returned_to_menu"
                : "returned_to_outer_world";
            EndCurrentRun(endReason);
        }
        string startReason = pendingRunStartReason;
        pendingRunStartReason = null;
        if (string.IsNullOrWhiteSpace(startReason))
        {
            startReason = IsGauntletSceneName(previous.name)
                ? "restarted_within_gauntlet"
                : "entered_from_outer_world";
        }
        StartRunForScene(next, startReason, movingWithinGauntlet);
    }

    private void StartRunForScene(Scene scene, string startReason, bool preserveGauntletSession = false)
    {
        FinalizePendingWallReset();
        EndActiveAttempt("unresolved", "scene_changed");
        attemptCoordinator.ResetScene();
        latestCheckpointRespawnStartVersion = 0;
        bool continuingRun = preserveGauntletSession
            && IsCurrentSceneGauntlet
            && !string.IsNullOrEmpty(CurrentRunId);
        currentSceneName = scene.name;
        currentRunStartReason = string.IsNullOrWhiteSpace(startReason) ? "unknown" : startReason;
        CurrentSegmentId = string.IsNullOrWhiteSpace(scene.name) ? "unknown" : scene.name;
        IsCurrentSceneGauntlet = IsGauntletSceneName(scene.name);
        currentGauntletId = IsCurrentSceneGauntlet ? scene.name : string.Empty;
        // A gauntlet scene reload is a retry, not a new gauntlet session. The
        // persistent session is cleared explicitly when entering an outer
        // world, so its presence is the reliable source of truth here.
        bool startsNewGauntletSession = IsCurrentSceneGauntlet
            && string.IsNullOrEmpty(persistentGauntletSessionId);
        if (startsNewGauntletSession)
        {
            persistentGauntletSessionId = Guid.NewGuid().ToString("N");
            persistentGauntletDeaths = 0;
            CurrentGauntletSessionId = persistentGauntletSessionId;
            deathsInGauntletSession = 0;
        }
        else if (IsCurrentSceneGauntlet)
        {
            CurrentGauntletSessionId = persistentGauntletSessionId;
            deathsInGauntletSession = persistentGauntletDeaths;
        }
        else if (!IsCurrentSceneGauntlet)
        {
            CurrentGauntletSessionId = null;
            persistentGauntletSessionId = null;
            persistentGauntletDeaths = 0;
            deathsInGauntletSession = 0;
        }
        if (continuingRun)
        {
            // Keep run-wide counters and timing across Gauntlet scene segments.
            deathsInSegment = 0;
        }
        else
        {
            CurrentRunId = Guid.NewGuid().ToString("N");
            deathsInSegment = 0;
            deathsInRun = 0;
            acceptedRevives = 0;
            lastDeathAt = -1;
            lastFailureAt = -1;
            runStartedAt = Time.realtimeSinceStartupAsDouble;
            pendingOffer = null;
            startEventRecorded = false;
            runTelemetrySuppressed = false;
        }

        TryRecordRunStarted();
        BeginAttemptAfterRespawn("run_start:" + currentRunStartReason);
    }

    private void OnAttemptSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        foreach (var player in FindObjectsByType<PlayerController>())
            if (player.gameObject.scene == scene) BindAttemptPlayer(player);
    }

    public void BindAttemptPlayer(PlayerController player)
    {
        if (player == null || player.gameObject.scene.name != currentSceneName) return;
        Stats playerStats = player.GetComponentInChildren<Stats>();
        GauntletRequirements playerRequirements = null;
        foreach (var candidate in FindObjectsByType<GauntletRequirements>())
            if (candidate.gameObject.scene == player.gameObject.scene) playerRequirements = candidate;
        AnalyticsSegmentDefinition[] sceneDefinitions = Array.FindAll(FindObjectsByType<AnalyticsSegmentDefinition>(),
            item => item.gameObject.scene == player.gameObject.scene);
        if (!attemptCoordinator.Bind(player, playerStats, playerRequirements, sceneDefinitions, IsCurrentSceneGauntlet)) return;
        if (!string.IsNullOrEmpty(attemptCoordinator.SegmentId)) SetSegment(attemptCoordinator.SegmentId);
        if (attemptCoordinator.SegmentId == null && IsCurrentSceneGauntlet && !attemptCoordinator.AwaitingRoute)
            Debug.LogWarning("Checkpoint attempt telemetry needs a baked AnalyticsSegmentDefinition entry route in " + currentSceneName);
    }

    private static bool IsGauntletSceneName(string sceneName)
    {
        return !string.IsNullOrEmpty(sceneName)
            && sceneName.IndexOf("Gauntlet", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void OnAnalyticsReady()
    {
        TryRecordRunStarted();
        TryRecordPendingOfferEvents();
        BeginAttemptAfterRespawn("analytics_ready");
    }

    private void TryRecordPendingOfferEvents()
    {
        if (pendingOffer == null)
        {
            return;
        }
        if (!ResearchAnalyticsBootstrap.HasAnalyticsConsent)
        {
            pendingOffer.AnalyticsSuppressed = true;
            return;
        }
        if (pendingOffer.AnalyticsSuppressed) return;

        if (!pendingOffer.ShownEventRecorded)
        {
            ReviveOfferShownEvent shownEvent = new ReviveOfferShownEvent(CaptureTelemetryContext(CurrentRunId))
            {
                OfferId = pendingOffer.OfferId,
                SegmentId = CurrentSegmentId,
                DeathTotal = ResearchPlayerState.TotalDeaths,
                DeathInSegment = deathsInSegment,
                Balance = pendingOffer.BalanceBefore,
                RevivePrice = pendingOffer.Price,
                OfferNumber = pendingOffer.OfferNumber,
                CanAfford = pendingOffer.BalanceBefore >= pendingOffer.Price,
                AttemptId = pendingOffer.AttemptId
            };
            pendingOffer.ShownEventRecorded = ResearchAnalytics.RecordOfferShown(shownEvent);
        }

        if (pendingOffer.Resolved && !pendingOffer.ResolvedEventRecorded)
        {
            ReviveOfferResolvedEvent resolvedEvent = new ReviveOfferResolvedEvent(CaptureTelemetryContext(CurrentRunId))
            {
                OfferId = pendingOffer.OfferId,
                Response = pendingOffer.Response,
                DecisionSeconds = pendingOffer.DecisionSeconds,
                RevivePrice = pendingOffer.Price,
                BalanceBefore = pendingOffer.BalanceBefore,
                BalanceAfter = ResearchPlayerState.PremiumCurrencyBalance,
                AttemptId = pendingOffer.AttemptId
            };
            pendingOffer.ResolvedEventRecorded = ResearchAnalytics.RecordOfferResolved(resolvedEvent);
        }
    }

    private void TryRecordRunStarted()
    {
        if (!IsCurrentSceneGauntlet || startEventRecorded || runTelemetrySuppressed)
        {
            return;
        }

        GauntletRunStartedEvent startedEvent = new GauntletRunStartedEvent(CaptureTelemetryContext(CurrentRunId))
        {
            GauntletId = currentGauntletId,
            SegmentId = CurrentSegmentId,
            Balance = ResearchPlayerState.PremiumCurrencyBalance,
            OffersShown = ResearchPlayerState.GetGauntletOfferCount(currentGauntletId),
            NextRevivePrice = GetNextRevivePrice(),
            RunStartReason = currentRunStartReason,
        };
        startEventRecorded = ResearchAnalytics.RecordRunStarted(startedEvent);
    }

    private static bool IsValidResponse(string response)
    {
        return response == "accepted"
            || response == "declined"
            || response == "ignored"
            || response == "quit";
    }
}
