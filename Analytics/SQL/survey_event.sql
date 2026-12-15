SELECT
    e.EVENT_NAME AS event_name,
    COUNT(*) AS event_count,
    MIN(e.EVENT_TIMESTAMP) AS first_event_timestamp,
    MAX(e.EVENT_TIMESTAMP) AS last_event_timestamp,
    MIN(e.LOADED_TIMESTAMP) AS first_loaded_timestamp,
    MAX(e.LOADED_TIMESTAMP) AS last_loaded_timestamp
FROM ACCOUNT_EVENTS AS e
JOIN ACCOUNT_GAMES AS g
    ON e.GAME_ID = g.GAME_ID
    AND e.ENVIRONMENT_ID = g.ENVIRONMENT_ID
WHERE g.UNITY_PROJECT_ID = 'b782cd92-0c11-4e26-81fb-0929f7b0400c'
    AND e.ENVIRONMENT_NAME = 'production'
    AND (
        e.EVENT_NAME ILIKE '%survey%'
        OR e.EVENT_NAME ILIKE '%pxi%'
        OR TO_VARCHAR(e.EVENT_JSON) ILIKE '%pxi%'
    )
GROUP BY e.EVENT_NAME
ORDER BY event_count DESC, event_name;
