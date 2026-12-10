SELECT
    COALESCE(e.EVENT_JSON:eventUUID::STRING, e.EVENT_ID::STRING) AS EVENT_ID,
    e.EVENT_TIMESTAMP,
    e.USER_ID,
    e.CLIENT_VERSION,
    COALESCE(e.EVENT_JSON:eventParams, e.EVENT_JSON) AS params,
    params:attempt_id::STRING AS attempt_id,
    params:level_segment_id::STRING AS segment_id,
    params:wall_active::STRING AS wall_active,
    params:wall_distance::FLOAT AS wall_distance,
    params:wall_reset_reason::STRING AS reset_reason
FROM EVENTS AS e
WHERE e.EVENT_NAME = 'wall_reset_done'
  AND e.EVENT_LEVEL = 0
  AND e.EVENT_TIMESTAMP >= TO_TIMESTAMP_TZ('2026-11-01T00:00:00Z')
  AND e.EVENT_TIMESTAMP < TO_TIMESTAMP_TZ('2026-12-09T00:00:00Z')
  AND e.CLIENT_VERSION IN ('0.3.5', '1.0.0', '1.0.1')
  AND params:scene_name::STRING = '1_1Gauntlet'
ORDER BY e.EVENT_TIMESTAMP, EVENT_ID;
