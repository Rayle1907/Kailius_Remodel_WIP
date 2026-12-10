SELECT COALESCE(e.EVENT_JSON:eventUUID::STRING, e.EVENT_ID::STRING) AS EVENT_ID,
       e.EVENT_NAME,
       e.EVENT_TIMESTAMP,
       e.USER_ID,
       'production' AS ENVIRONMENT_NAME,
       e.PLATFORM,
       e.CLIENT_VERSION,
       e.EVENT_JSON
FROM EVENTS AS e
WHERE e.EVENT_TIMESTAMP >= TO_TIMESTAMP_TZ('2026-11-01T00:00:00Z')
  AND e.EVENT_TIMESTAMP < TO_TIMESTAMP_TZ('2026-12-10T00:00:00Z')
  AND e.EVENT_LEVEL = 0
  AND e.EVENT_NAME IN (
      'player_death', 'player_failure',
      'revive_offer_shown', 'revive_offer_resolved', 'revive_outcome_observed',
      'segment_attempt_started', 'segment_attempt_ended',
      'gauntlet_run_started', 'gauntlet_run_ended'
  )
ORDER BY e.EVENT_TIMESTAMP, EVENT_ID;
