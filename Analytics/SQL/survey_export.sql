WITH submissions AS (
    SELECT
        COALESCE(EVENT_JSON:eventUUID::STRING, EVENT_ID::STRING) AS event_id,
        EVENT_TIMESTAMP,
        USER_ID,
        COALESCE(EVENT_JSON:eventParams, EVENT_JSON) AS answers
    FROM EVENTS
    WHERE EVENT_NAME = 'survey_submitted'
)
SELECT
    event_id,
    EVENT_TIMESTAMP AS event_timestamp,
    USER_ID AS user_id,
    answers:survey_id::STRING AS survey_id,
    answers:survey_version::STRING AS survey_version,
    answers:survey_answered_count::INTEGER AS survey_answered_count,
    answers:survey_pxi_answered_count::INTEGER AS survey_pxi_answered_count,
    COALESCE(
        answers:survey_completed::BOOLEAN,
        answers:survey_complete::BOOLEAN
    ) AS survey_complete,
    answers:pxi_autonomy_1::INTEGER AS pxi_autonomy_1,
    answers:pxi_autonomy_2::INTEGER AS pxi_autonomy_2,
    answers:pxi_autonomy_3::INTEGER AS pxi_autonomy_3,
    answers:pxi_mastery_1::INTEGER AS pxi_mastery_1,
    answers:pxi_mastery_2::INTEGER AS pxi_mastery_2,
    answers:pxi_mastery_3::INTEGER AS pxi_mastery_3,
    answers:pxi_challenge_1::INTEGER AS pxi_challenge_1,
    answers:pxi_challenge_2::INTEGER AS pxi_challenge_2,
    answers:pxi_challenge_3::INTEGER AS pxi_challenge_3,
    answers:pxi_progress_feedback_1::INTEGER AS pxi_progress_feedback_1,
    answers:pxi_progress_feedback_2::INTEGER AS pxi_progress_feedback_2,
    answers:pxi_progress_feedback_3::INTEGER AS pxi_progress_feedback_3,
    answers:background_experience_skill_1::INTEGER AS background_experience_skill_1,
    answers:background_experience_skill_2::INTEGER AS background_experience_skill_2,
    answers:background_experience_skill_3::INTEGER AS background_experience_skill_3
FROM submissions
ORDER BY EVENT_TIMESTAMP, event_id;
