#!/usr/bin/env python3
"""Export attempt starts plus links for deaths, failures, and wall resets.

Naive Analytics timestamps are treated as UTC, matching the preprocessing
pipeline's existing timestamp convention. Attempt-end progress values, when
available, are included only as end-position context on the start row. Wall
reset measurements stay in the event links and do not affect death/failure
counts.
"""

from __future__ import annotations

import argparse
import csv
import json
import tempfile
from collections import Counter, defaultdict
from datetime import datetime, timezone
from pathlib import Path
from typing import Any, Iterable


DEFAULT_EXCLUDED_PLAYER_IDS = (
    "5c2240ea181a4d28afd9b17132ab5a3d",
    "d3a2c216cf134deda2dc8dce5af93833",
    "b4140a45eca649499c7ff34db2836180",
    "8954286cae5c4095b9a48d5e28fd12b5",
    "cfe147e32244453bb804fad0ffc168d8",
    "e2785af4e19d48389c953e37900d8347",
)

START_EVENT = "segment_attempt_started"
END_EVENT = "segment_attempt_ended"
LINKED_EVENT_NAMES = {"player_death", "player_failure", "wall_reset_done"}

IDENTITY_FIELDS = (
    ("player_id", "player_id"),
    ("application_session_id", "application_session_id"),
    ("run_id", "run_id"),
)

START_COLUMNS = (
    "start_event_id",
    "attempt_id",
    "player_id",
    "application_session_id",
    "run_id",
    "scene_name",
    "level_segment_id",
    "segment_version",
    "geometry_hash",
    "start_timestamp_utc",
    "start_event_sequence",
    "attempt_number",
    "start_reason",
    "platform",
    "client_version",
    "start_health",
    "start_defense",
    "start_attack_damage",
    "start_move_speed",
    "start_jump_height",
    "start_gravity",
    "start_wall_distance",
    "start_wall_active",
    "start_defeated_required_enemies",
    "start_total_required_enemies",
    "linked_death_count",
    "linked_failure_count",
    "end_recorded",
    "end_event_count_for_attempt_id",
    "matching_end_event_id",
    "attempt_end_progress_x_context",
    "attempt_end_progress_y_context",
    "start_link_status",
)

LINK_COLUMNS = (
    "event_id",
    "event_name",
    "event_timestamp_utc",
    "event_sequence",
    "player_id",
    "application_session_id",
    "run_id",
    "scene_name",
    "level_segment_id",
    "attempt_id",
    "reason",
    "wall_distance",
    "wall_active",
    "wall_reset_reason",
    "matching_start_event_id",
    "link_status",
    "link_detail",
)


def _value(mapping: dict[str, Any], *keys: str) -> Any:
    for key in keys:
        value = mapping.get(key)
        if value is not None and str(value).strip().lower() not in {"", "none", "null", "nan"}:
            return value
    return ""


def _timestamp_utc(value: Any) -> str:
    if value in (None, ""):
        return ""
    text = str(value).strip()
    if text.endswith("Z"):
        text = text[:-1] + "+00:00"
    parsed = datetime.fromisoformat(text)
    if parsed.tzinfo is None:
        parsed = parsed.replace(tzinfo=timezone.utc)
    return parsed.astimezone(timezone.utc).isoformat(timespec="microseconds").replace("+00:00", "Z")


def _sequence(value: Any) -> int | None:
    if value in (None, ""):
        return None
    number = float(value)
    if not number.is_integer():
        raise ValueError(f"Event sequence must be an integer: {value!r}")
    return int(number)


def _read_events(input_path: Path, excluded_ids: set[str]) -> list[dict[str, Any]]:
    events: list[dict[str, Any]] = []
    with input_path.open("r", encoding="utf-8-sig", newline="") as stream:
        reader = csv.DictReader(stream)
        required = {"EVENT_NAME", "EVENT_JSON"}
        missing = required - set(reader.fieldnames or ())
        if missing:
            raise ValueError("Input CSV is missing required columns: " + ", ".join(sorted(missing)))

        for row_number, raw in enumerate(reader, start=2):
            try:
                payload = json.loads(raw.get("EVENT_JSON") or "{}")
            except json.JSONDecodeError as error:
                raise ValueError(f"Invalid EVENT_JSON on CSV row {row_number}: {error}") from error
            if not isinstance(payload, dict):
                raise ValueError(f"EVENT_JSON on CSV row {row_number} must be a JSON object")
            params = payload.get("eventParams", payload)
            if not isinstance(params, dict):
                raise ValueError(f"eventParams on CSV row {row_number} must be a JSON object")

            event_name = str(_value(raw, "EVENT_NAME") or _value(payload, "eventName", "event_name"))
            player_id = str(_value(raw, "USER_ID") or _value(params, "userID", "player_id", "sdk_user_id"))
            if player_id in excluded_ids:
                continue

            events.append({
                "event_id": str(_value(raw, "EVENT_ID") or _value(payload, "eventUUID", "event_id")),
                "event_name": event_name,
                "event_timestamp_utc": _timestamp_utc(
                    _value(raw, "EVENT_TIMESTAMP") or _value(params, "eventTimestamp", "event_timestamp")
                ),
                "event_sequence": _sequence(_value(params, "event_sequence")),
                "player_id": player_id,
                "application_session_id": str(_value(params, "sessionID", "application_session_id", "sdk_session_id")),
                "run_id": str(_value(params, "run_id")),
                "scene_name": str(_value(params, "scene_name")),
                "level_segment_id": str(_value(params, "level_segment_id")),
                "attempt_id": str(_value(params, "attempt_id")),
                "reason": str(_value(params, "cause_of_death") if event_name == "player_death"
                               else _value(params, "failureReason", "failure_reason")
                               if event_name == "player_failure" else ""),
                "wall_distance": _value(params, "wall_distance") if event_name == "wall_reset_done" else "",
                "wall_active": _boolean_value(_value(params, "wall_active"))
                if event_name == "wall_reset_done" else "",
                "wall_reset_reason": str(_value(params, "wall_reset_reason"))
                if event_name == "wall_reset_done" else "",
                "payload": params,
                "source_row": row_number,
            })
    return events


def _boolean_value(value: Any) -> str:
    if isinstance(value, bool):
        return str(value).lower()
    text = str(value).strip().lower()
    if text in {"true", "1"}:
        return "true"
    if text in {"false", "0"}:
        return "false"
    return ""


def _association_issues(start: dict[str, Any], event: dict[str, Any]) -> list[str]:
    issues: list[str] = []
    for start_field, event_field in IDENTITY_FIELDS:
        start_value = start.get(start_field, "")
        event_value = event.get(event_field, "")
        if not start_value or not event_value:
            issues.append("missing_" + event_field)
        elif start_value != event_value:
            issues.append("mismatched_" + event_field)

    start_sequence = start.get("event_sequence")
    event_sequence = event.get("event_sequence")
    if start_sequence is None or event_sequence is None:
        issues.append("missing_event_sequence")
    elif event_sequence <= start_sequence:
        issues.append("event_sequence_not_after_start")

    start_time = start.get("event_timestamp_utc", "")
    event_time = event.get("event_timestamp_utc", "")
    if not start_time or not event_time:
        issues.append("missing_event_timestamp")
    elif event_time < start_time:
        issues.append("event_timestamp_before_start")
    return issues


def _status_for_issues(issues: list[str]) -> str:
    if any(item.startswith("mismatched_") for item in issues):
        return "identity_mismatch"
    if any(item.startswith("missing_") and item != "missing_event_sequence"
           and item != "missing_event_timestamp" for item in issues):
        return "identity_incomplete"
    if any(item in {"event_sequence_not_after_start", "event_timestamp_before_start"} for item in issues):
        return "event_precedes_start"
    if issues:
        return "ordering_incomplete"
    return "matched"


def _event_link(event: dict[str, Any], starts_by_attempt: dict[str, list[dict[str, Any]]]) -> dict[str, Any]:
    attempt_id = event["attempt_id"]
    candidates = starts_by_attempt.get(attempt_id, []) if attempt_id else []
    matched_start_id = ""
    if not attempt_id:
        status, detail = "missing_attempt_id", "event has no attempt_id"
    elif not candidates:
        status, detail = "start_not_found", "no retained start has this attempt_id"
    elif len(candidates) > 1:
        status, detail = "conflicting_starts", f"{len(candidates)} starts share this attempt_id"
    else:
        start = candidates[0]
        issues = _association_issues(start, event)
        status = _status_for_issues(issues)
        detail = ";".join(issues)
        if status == "matched":
            matched_start_id = start["event_id"]

    return {
        "event_id": event["event_id"],
        "event_name": event["event_name"],
        "event_timestamp_utc": event["event_timestamp_utc"],
        "event_sequence": event["event_sequence"] if event["event_sequence"] is not None else "",
        "player_id": event["player_id"],
        "application_session_id": event["application_session_id"],
        "run_id": event["run_id"],
        "scene_name": event["scene_name"],
        "level_segment_id": event["level_segment_id"],
        "attempt_id": attempt_id,
        "reason": event["reason"],
        "wall_distance": event["wall_distance"],
        "wall_active": event["wall_active"],
        "wall_reset_reason": event["wall_reset_reason"],
        "matching_start_event_id": matched_start_id,
        "link_status": status,
        "link_detail": detail,
    }


def _start_row(
    start: dict[str, Any],
    attempt_events: list[dict[str, Any]],
    end_events: list[dict[str, Any]],
    duplicate_start: bool,
) -> dict[str, Any]:
    attempt_id = start["attempt_id"]
    start_status = "missing_attempt_id" if not attempt_id else "conflicting_start_id" if duplicate_start else "ok"
    linked_deaths = sum(event["event_name"] == "player_death" for event in attempt_events)
    linked_failures = sum(event["event_name"] == "player_failure" for event in attempt_events)

    valid_ends = [end for end in end_events if not _association_issues(start, end)]
    position_x = position_y = matching_end_id = ""
    if len(valid_ends) == 1:
        end = valid_ends[0]
        matching_end_id = end["event_id"]
        position_x = _value(end["payload"], "progress_x")
        position_y = _value(end["payload"], "progress_y")

    payload = start["payload"]
    return {
        "start_event_id": start["event_id"],
        "attempt_id": attempt_id,
        "player_id": start["player_id"],
        "application_session_id": start["application_session_id"],
        "run_id": start["run_id"],
        "scene_name": start["scene_name"],
        "level_segment_id": start["level_segment_id"],
        "segment_version": _value(payload, "segment_version"),
        "geometry_hash": _value(payload, "geometry_hash"),
        "start_timestamp_utc": start["event_timestamp_utc"],
        "start_event_sequence": start["event_sequence"] if start["event_sequence"] is not None else "",
        "attempt_number": _value(payload, "attempt_number"),
        "start_reason": _value(payload, "start_reason"),
        "platform": _value(payload, "platform"),
        "client_version": _value(payload, "clientVersion", "client_version"),
        "start_health": _value(payload, "health"),
        "start_defense": _value(payload, "defense"),
        "start_attack_damage": _value(payload, "attack_damage"),
        "start_move_speed": _value(payload, "move_speed"),
        "start_jump_height": _value(payload, "jump_height"),
        "start_gravity": _value(payload, "gravity"),
        "start_wall_distance": _value(payload, "wall_distance"),
        "start_wall_active": _value(payload, "wall_active"),
        "start_defeated_required_enemies": _value(payload, "defeated_required_enemies"),
        "start_total_required_enemies": _value(payload, "total_required_enemies"),
        "linked_death_count": linked_deaths,
        "linked_failure_count": linked_failures,
        "end_recorded": str(bool(end_events)).lower(),
        "end_event_count_for_attempt_id": len(end_events),
        "matching_end_event_id": matching_end_id,
        "attempt_end_progress_x_context": position_x,
        "attempt_end_progress_y_context": position_y,
        "start_link_status": start_status,
    }


def _write_csv(path: Path, columns: Iterable[str], rows: list[dict[str, Any]]) -> None:
    with path.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(columns), extrasaction="raise", lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


def export(input_path: Path, output_dir: Path, excluded_ids: set[str]) -> dict[str, Any]:
    input_path = input_path.resolve()
    output_dir = output_dir.resolve()
    if not input_path.is_file():
        raise ValueError(f"Input CSV does not exist: {input_path}")
    if output_dir.exists():
        raise ValueError(f"Output directory already exists; choose a new directory: {output_dir}")

    events = _read_events(input_path, excluded_ids)
    starts = [event for event in events if event["event_name"] == START_EVENT]
    ends = [event for event in events if event["event_name"] == END_EVENT]
    linked_events = [event for event in events if event["event_name"] in LINKED_EVENT_NAMES]

    starts_by_attempt: dict[str, list[dict[str, Any]]] = defaultdict(list)
    ends_by_attempt: dict[str, list[dict[str, Any]]] = defaultdict(list)
    for start in starts:
        if start["attempt_id"]:
            starts_by_attempt[start["attempt_id"]].append(start)
    for end in ends:
        if end["attempt_id"]:
            ends_by_attempt[end["attempt_id"]].append(end)

    link_rows = [_event_link(event, starts_by_attempt) for event in linked_events]
    matched_by_attempt: dict[str, list[dict[str, Any]]] = defaultdict(list)
    for link in link_rows:
        if link["link_status"] == "matched":
            matched_by_attempt[link["attempt_id"]].append(link)

    start_rows = [
        _start_row(
            start,
            matched_by_attempt.get(start["attempt_id"], []),
            ends_by_attempt.get(start["attempt_id"], []),
            len(starts_by_attempt.get(start["attempt_id"], [])) > 1 if start["attempt_id"] else False,
        )
        for start in starts
    ]

    output_dir.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=output_dir.name + ".tmp-", dir=output_dir.parent) as temp_name:
        temp_dir = Path(temp_name)
        _write_csv(temp_dir / "attempt_starts.csv", START_COLUMNS, start_rows)
        _write_csv(temp_dir / "attempt_event_links.csv", LINK_COLUMNS, link_rows)
        # A concurrent export must not replace another caller's output.
        if output_dir.exists():
            raise ValueError(f"Output directory appeared during export: {output_dir}")
        Path(temp_name).rename(output_dir)

    status_counts = Counter(row["link_status"] for row in link_rows)
    matched_by_name = Counter(row["event_name"] for row in link_rows if row["link_status"] == "matched")
    starts_without_end = sum(row["end_recorded"] == "false" for row in start_rows)
    return {
        "input": str(input_path),
        "output_dir": str(output_dir),
        "excluded_player_ids": sorted(excluded_ids),
        "attempt_start_rows": len(start_rows),
        "death_failure_rows": sum(event["event_name"] in {"player_death", "player_failure"}
                                   for event in linked_events),
        "wall_reset_rows": sum(event["event_name"] == "wall_reset_done" for event in linked_events),
        "link_status_counts": dict(sorted(status_counts.items())),
        "matched_by_event_name": dict(sorted(matched_by_name.items())),
        "starts_without_end": starts_without_end,
        "output_files": ["attempt_starts.csv", "attempt_event_links.csv"],
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--input", type=Path, required=True, help="Raw Analytics CSV export")
    parser.add_argument("--output-dir", type=Path, required=True, help="New directory for the two output CSVs")
    parser.add_argument(
        "--exclude-player-id",
        action="append",
        default=[],
        metavar="ID",
        help="Additional player ID to exclude (repeat this option as needed)",
    )
    args = parser.parse_args()
    excluded = set(DEFAULT_EXCLUDED_PLAYER_IDS) | set(args.exclude_player_id)
    try:
        print(json.dumps(export(args.input, args.output_dir, excluded), indent=2))
    except (OSError, ValueError, csv.Error, json.JSONDecodeError) as error:
        parser.exit(2, str(error) + "\n")


if __name__ == "__main__":
    main()
