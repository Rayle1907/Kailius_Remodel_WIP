WITH extraction_parameters AS (
    SELECT TO_TIMESTAMP_TZ('<START_UTC>') AS extraction_start_utc,
           TO_TIMESTAMP_TZ('<END_UTC>') AS extraction_end_utc
),
selected_events AS (
    SELECT e.EVENT_NAME, e.CLIENT_VERSION, e.USER_ID,
           COALESCE(e.EVENT_JSON:eventParams, e.EVENT_JSON) AS event_parameters
    FROM EVENTS AS e
    CROSS JOIN extraction_parameters AS p
    WHERE e.EVENT_TIMESTAMP >= p.extraction_start_utc
      AND e.EVENT_TIMESTAMP < p.extraction_end_utc
      AND e.EVENT_LEVEL = 0
      AND e.EVENT_NAME IN ('segment_attempt_started', 'segment_attempt_ended',
                           'player_death', 'player_failure')
)
SELECT EVENT_NAME, CLIENT_VERSION,
       TRY_TO_NUMBER(GET(event_parameters, 'schema_version')::STRING) AS SCHEMA_VERSION,
       COUNT(*) AS EVENT_COUNT,
       COUNT(DISTINCT NULLIF(TRIM(USER_ID::STRING), '')) AS DISTINCT_PLAYERS,
       COUNT(*) - COUNT(NULLIF(TRIM(GET(event_parameters, 'attempt_id')::STRING), ''))
           AS MISSING_ATTEMPT_IDS
FROM selected_events
GROUP BY 1, 2, 3
ORDER BY 1, 2, 3;
