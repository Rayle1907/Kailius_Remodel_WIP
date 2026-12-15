SELECT COALESCE(e.EVENT_JSON:eventUUID::STRING, e.EVENT_ID::STRING) AS EVENT_ID,
       e.EVENT_NAME,
       e.EVENT_TIMESTAMP,
       e.USER_ID,
       'production' AS ENVIRONMENT_NAME,
       e.PLATFORM,
       e.CLIENT_VERSION,
       e.EVENT_JSON
FROM EVENTS AS e
WHERE e.EVENT_TIMESTAMP >= TO_TIMESTAMP_TZ('2026-11-26T00:00:00Z')
  AND e.EVENT_TIMESTAMP < TO_TIMESTAMP_TZ('2026-12-15T00:00:00Z')
  AND e.EVENT_LEVEL = 0
  AND e.USER_ID NOT IN (
      '5c2240ea181a4d28afd9b17132ab5a3d',
      'd3a2c216cf134deda2dc8dce5af93833',
      'b4140a45eca649499c7ff34db2836180',
      '8954286cae5c4095b9a48d5e28fd12b5',
      'cfe147e32244453bb804fad0ffc168d8',
      'e2785af4e19d48389c953e37900d8347'
  )
  AND e.EVENT_NAME IN (
      'player_death', 'player_failure',
      'revive_offer_shown', 'revive_offer_resolved', 'revive_outcome_observed',
      'segment_attempt_started', 'segment_attempt_ended',
      'gauntlet_run_started', 'gauntlet_run_ended',
      'survey_invitation_shown', 'survey_invitation_resolved', 'survey_submitted'
  )
ORDER BY e.EVENT_TIMESTAMP, EVENT_ID;
