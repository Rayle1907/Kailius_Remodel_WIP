SELECT
    e.EVENT_TIMESTAMP AS event_timestamp,
    e.LOADED_TIMESTAMP AS loaded_timestamp,
    e.EVENT_NAME AS event_name,
    e.EVENT_ID AS event_id,
    e.USER_ID AS user_id,
    e.EVENT_JSON AS event_json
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
ORDER BY e.EVENT_TIMESTAMP, e.EVENT_ID;
