import csv
import json
from collections import Counter, defaultdict
from datetime import datetime, timedelta, timezone
from decimal import Decimal
from html import escape
from pathlib import Path
from tempfile import TemporaryDirectory

from .reports import revive_journeys


REVIVE = ("revive_offer_shown", "revive_offer_resolved", "revive_outcome_observed")
PLAY = {
    "segment_attempt_started", "segment_attempt_ended", "gauntlet_run_started",
    "player_death", "player_failure",
}
WINDOW = timedelta(hours=24)
EXIT_REASONS = {"application_quit", "returned_to_menu"}
DEATH_FIELDS = (
    "event_id", "event_timestamp", "player_id", "application_session_id", "run_id",
    "attempt_id", "offer_eligible", "cause_of_death", "player_health_before_death",
    "death_number_total", "death_number_in_segment", "death_number_in_gauntlet_session",
    "level_segment_id", "premium_currency_balance", "offer_variant", "experiment_version",
)
FOLLOWUP_FIELDS = (
    "followup", "same_session_retry", "first_play_event_id", "next_attempt_or_run_event_id",
    "next_attempt_or_run_event", "next_attempt_or_run_reason", "next_progress_x",
    "next_progress_y", "explicit_exit_reason",
)
OFFER_FIELDS = (
    "offer_id", "player_id", "run_id", "attempt_id", "death_event_id", "death_link",
    "shown_event_id", "resolved_event_id", "outcome_event_id",
    "shown_event_timestamp", "resolved_event_timestamp", "outcome_event_timestamp",
    "offer_variant", "experiment_version", "revive_price_int", "premium_currency_balance",
    "can_afford", "offer_number_in_gauntlet", "balance_after_decision", "time_to_decision",
    "offer_response", "post_decision_outcome", "seconds_after_decision", "quality",
)


def _time(value):
    return datetime.fromisoformat(value.replace("Z", "+00:00")).astimezone(timezone.utc)


def _before(left, right):
    if left.get("application_session_id") and left["application_session_id"] == right.get("application_session_id"):
        if left.get("event_sequence") and right.get("event_sequence"):
            return int(left["event_sequence"]) < int(right["event_sequence"])
    return left["_time"] < right["_time"]


def _followup(anchor, player_events, coverage_end):
    if not anchor or not anchor.get("player_id"):
        return {"followup": "unknown_anchor"}
    deadline = anchor["_time"] + WINDOW
    observed = [e for e in player_events if e["_time"] < deadline and _before(anchor, e)]
    first_play = next((e for e in observed if e["event_name"] in PLAY
                       and not (e["event_name"] in {"player_failure", "segment_attempt_ended"}
                                and e.get("attempt_id") == anchor.get("attempt_id"))), {})
    boundary = next((e for e in observed if e["event_name"] in {
        "segment_attempt_started", "segment_attempt_ended", "gauntlet_run_started", "gauntlet_run_ended",
    }), {})
    exit_event = next((e for e in observed if e["event_name"] == "gauntlet_run_ended"
                       and anchor.get("run_id") and e.get("run_id") == anchor["run_id"]
                       and e.get("run_end_reason") in EXIT_REASONS), {})
    session = anchor.get("application_session_id")
    retry = any(
        session and e.get("application_session_id") == session
        and (e.get("run_start_reason") in {"retry_button", "restarted_within_gauntlet"}
             or (e["event_name"] == "segment_attempt_started"
                 and anchor.get("level_segment_id")
                 and e.get("level_segment_id") == anchor["level_segment_id"]
                 and anchor.get("attempt_id") and e.get("attempt_id")
                 and e["attempt_id"] != anchor["attempt_id"]))
        for e in observed
    )
    complete = coverage_end >= deadline
    return {
        "followup": ("play_observed" if first_play else "no_play_observed" if complete else "incomplete_followup"),
        "same_session_retry": True if retry else False if complete and session else None,
        "first_play_event_id": first_play.get("event_id"),
        "next_attempt_or_run_event_id": boundary.get("event_id"),
        "next_attempt_or_run_event": boundary.get("event_name"),
        "next_attempt_or_run_reason": next((boundary.get(key) for key in
                                           ("start_reason", "run_start_reason", "run_end_reason", "reason")
                                           if boundary.get(key)), None),
        "next_progress_x": boundary.get("progress_x"),
        "next_progress_y": boundary.get("progress_y"),
        "explicit_exit_reason": exit_event.get("run_end_reason"),
    }


def _attempt_key(event):
    return tuple(event.get(k) for k in ("player_id", "run_id", "attempt_id"))


def _death_link(shown, death_candidates, player_events):
    if not shown:
        return None, "missing_link_keys"
    key = _attempt_key(shown)
    if all(key):
        prior = [e for e in death_candidates.get(key, ()) if _before(e, shown)]
        latest = [e for e in prior if not any(_before(e, other) for other in prior if other is not e)]
        if len(latest) == 1:
            return latest[0]["event_id"], "linked"
        return None, "ambiguous" if prior else "no_matching_death"
    if not all(shown.get(field) for field in ("player_id", "application_session_id", "run_id")):
        return None, "missing_link_keys"
    same_run = [
        event for event in player_events
        if event.get("application_session_id") == shown.get("application_session_id")
        and event.get("run_id") == shown.get("run_id")
    ]
    prior_shows = [
        event for event in same_run
        if event.get("event_name") == REVIVE[0] and _before(event, shown)
    ]
    previous_show = next((
        event for event in prior_shows
        if not any(_before(event, other) for other in prior_shows if other is not event)
    ), None)
    candidates = [
        event for event in same_run
        if event.get("event_name") == "player_death"
        and (event.get("offer_eligible") or "").lower() == "true"
        and _before(event, shown)
        and (previous_show is None or _before(previous_show, event))
    ]
    if len(candidates) == 1:
        return candidates[0]["event_id"], "sequence_linked"
    return None, "ambiguous" if candidates else "no_matching_death"


def _reconstruct(events, start, end, coverage_end):
    players = defaultdict(list)
    candidates = defaultdict(list)
    failures = defaultdict(list)
    by_id = {}
    for event in events:
        by_id[event["event_id"]] = event
        if event.get("player_id"):
            players[event["player_id"]].append(event)
        key = _attempt_key(event)
        if all(key) and event["event_name"] == "player_failure":
            failures[key].append(event)
        if (all(key) and event["event_name"] == "player_death"
                and event.get("offer_eligible", "").lower() == "true"):
            candidates[key].append(event)

    deaths = []
    for event in events:
        if event["event_name"] != "player_death" or not start <= event["_time"] < end:
            continue
        row = {field: event.get(field) for field in DEATH_FIELDS}
        matching = failures.get(_attempt_key(event), ())
        if len(matching) == 1:
            failure = matching[0]
            row.update(failure_event_id=failure["event_id"], failure_reason=failure.get("failurereason"),
                       health_after_failure=failure.get("player_health_after_failure"))
        row.update(_followup(event, players[event.get("player_id")], coverage_end))
        deaths.append(row)

    offers = []
    revive_events = [e for e in events if e["event_name"] in REVIVE]
    offer_entries = defaultdict(list)
    for event in revive_events:
        if event.get("offer_id"):
            offer_entries[event["offer_id"]].append(event)
    for journey in revive_journeys(revive_events):
        entries = offer_entries[journey["offer_id"]]
        presentations = [e for e in entries if e["event_name"] == REVIVE[0]]
        first = (presentations or entries)[0]
        if not start <= first["_time"] < end:
            continue
        shown = by_id.get(journey.get("shown_event_id"))
        resolved = by_id.get(journey.get("resolved_event_id"))
        outcome = by_id.get(journey.get("outcome_event_id"))
        death_id, link = _death_link(shown, candidates, players.get(journey.get("player_id"), ()))
        if any(issue.startswith("conflicting_") for issue in journey["quality"].split(";")):
            death_id, link = None, "conflicting_journey"
        row = {field: journey.get(field) for field in OFFER_FIELDS}
        row.update({field: (shown or {}).get(field) for field in (
            "offer_variant", "experiment_version", "revive_price_int", "premium_currency_balance",
            "can_afford", "offer_number_in_gauntlet",
        )})
        row.update(death_event_id=death_id, death_link=link,
                   offer_response=journey.get("offer_response") or "unknown",
                   balance_after_decision=(resolved or {}).get("balance_after_decision"),
                   time_to_decision=(resolved or {}).get("time_to_decision"),
                   seconds_after_decision=(outcome or {}).get("seconds_after_decision"))
        row.update(_followup(resolved if shown and journey.get("offer_response") else None,
                             players[journey.get("player_id")], coverage_end))
        if row["offer_response"] == "quit":
            row["explicit_exit_reason"] = row.get("explicit_exit_reason") or "offer_quit"
        elif row["post_decision_outcome"] in EXIT_REASONS:
            row["explicit_exit_reason"] = row.get("explicit_exit_reason") or row["post_decision_outcome"]
        offers.append(row)
    return deaths, offers


def _counts(deaths, offers, mode):
    result = []

    def add(branch, stage, rows, denominator=None):
        result.append(dict(branch=branch, stage=stage, events=len(rows),
                           players=len({r["player_id"] for r in rows if r.get("player_id")}),
                           denominator=denominator,
                           rate=len(rows) / denominator if denominator else None))

    eligible = [r for r in deaths if (r.get("offer_eligible") or "").lower() == "true"]
    add("death", "all deaths", deaths)
    add("death", "eligible deaths", eligible, len(deaths))
    def followup_counts(branch, rows):
        for stage in ("play_observed", "no_play_observed", "incomplete_followup", "unknown_anchor"):
            add(branch, stage, [r for r in rows if r["followup"] == stage], len(rows))
        add(branch, "same session retry", [r for r in rows if r.get("same_session_retry") is True], len(rows))
        add(branch, "recorded exit", [r for r in rows if r.get("explicit_exit_reason")], len(rows))

    followup_counts("all deaths", deaths)
    followup_counts("eligible death", eligible)
    if mode == "death_and_retry":
        return result
    shown = [r for r in offers if r["shown_event_id"]]
    exposed = {r["death_event_id"] for r in shown if r["death_event_id"]}
    add("death", "eligible deaths linked to an offer", [r for r in eligible if r["event_id"] in exposed], len(eligible))
    add("offer", "offers with a presentation event", shown)
    add("offer", "journeys without an unambiguous presentation", [r for r in offers if not r["shown_event_id"]])
    groups = {"all offers": shown}
    for row in shown:
        label = "variant " + (row["offer_variant"] or "unknown") + " / affordable " + (row["can_afford"] or "unknown")
        groups.setdefault(label, []).append(row)
    for group, rows in groups.items():
        for response in ("accepted", "declined", "ignored", "quit", "unknown"):
            branch = [r for r in rows if r["offer_response"] == response]
            add(group, response, branch, len(rows))
            followup_counts(group + " / " + response, branch)
    return result


def _write_csv(path, rows, fields):
    with path.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=fields)
        writer.writeheader()
        writer.writerows(rows)


def _chart(counts, mode):
    sections = []
    for row in counts:
        if row["branch"].startswith("variant "):
            continue
        rate = row["rate"]
        bar = f'<progress value="{rate}" max="1"></progress> {rate:.1%}' if rate is not None else ""
        denominator = f' / {row["denominator"]}' if row["denominator"] is not None else ""
        sections.append(f'<tr><td>{escape(row["branch"])}</td><td>{escape(row["stage"].replace("_", " "))}</td>'
                        f'<td>{row["events"]}{denominator}</td><td>{row["players"]}</td><td>{bar}</td></tr>')
    if mode == "death_and_retry":
        subtitle = "Death → eligibility → subsequent play. Offer presentation, response and outcomes are unmeasured."
    else:
        subtitle = "Eligible death → offer shown → recorded response → subsequent play."
    return ('<!doctype html><meta charset="utf-8"><html lang="en"><title>Kailius revive decision funnel</title>'
            '<style>body{font:16px system-ui;margin:2rem auto;max-width:70rem;padding:0 1rem}'
            'table{border-collapse:collapse;width:100%}td,th{text-align:left;padding:.45rem;border-bottom:1px solid #ccc}'
            'progress{accent-color:#305ab8}</style><h1>Kailius revive decision funnel</h1>'
            f'<p>{subtitle}</p><p>Follow-up window is 24 hours. An explicit exit may precede later play.</p>'
            '<table><thead><tr><th>Branch</th><th>Stage</th><th>Events</th><th>Players</th><th>Share</th></tr></thead>'
            '<tbody>' + "".join(sections) + '</tbody></table>'
            '<h2>How to read the funnel</h2>'
            '<p>Death eligibility comes from the death event. Presentation, response and outcome come from '
            'the three revive events joined by offer ID. A presentation links to the latest uniquely ordered '
            'eligible death with the same player, run and attempt IDs.</p>'
            '<p>For the research interpretation, compare the offer UI and its timing in the matching client build '
            'with the recorded price, currency balance and affordability. Inspect revive and retry behavior to '
            'establish which checkpoint or progress is retained. Use the coverage report to identify what the '
            'instrumentation leaves unobserved, and use the event sequence to describe observed behavior.</p></html>')


def build_funnel(dataset, output, cohort_end=None):
    manifest = json.loads((dataset / "manifest.json").read_text(encoding="utf-8"))
    quality = json.loads((dataset / "quality_report.json").read_text(encoding="utf-8"))
    bounds = manifest["extraction_window_utc"]
    start = _time(bounds["start_inclusive"])
    coverage_end = _time(bounds["end_exclusive"])
    end = _time(cohort_end) if cohort_end else coverage_end
    if not start < end <= coverage_end:
        raise ValueError("Cohort end must follow the extraction start and be within extraction coverage")
    with (dataset / "events.csv").open(encoding="utf-8-sig", newline="") as stream:
        events = list(csv.DictReader(stream))
    if (len(events) != quality["valid_events"] or any(not e.get("event_id") for e in events)
            or len({e["event_id"] for e in events}) != len(events)):
        raise ValueError("Normalized event rows do not reconcile with the source quality report")
    for event in events:
        event["_time"] = _time(event["event_timestamp"])
        if event.get("event_sequence"):
            event["event_sequence"] = str(int(Decimal(event["event_sequence"])))
    events = [e for e in events if start <= e["_time"] < coverage_end]
    events.sort(key=lambda e: (e["_time"], int(e.get("event_sequence") or 0)))
    deaths, offers = _reconstruct(events, start, end, coverage_end)
    mode = "revive" if offers else "death_and_retry"
    counts = _counts(deaths, offers, mode)
    coverage = Counter((e.get("environment"), e.get("client_version"), e["event_name"]) for e in events)
    event_counts = Counter(e["event_name"] for e in events)
    report = {
        "mode": mode, "cohort_start_utc": start.isoformat(), "cohort_end_utc": end.isoformat(),
        "coverage_end_utc": coverage_end.isoformat(), "followup_hours": 24,
        "normalized_events_in_window": len(events),
        "normalization_reconciliation": {
            "raw_rows": quality["raw_rows"], "normalized_rows": quality["valid_events"],
            "deduplicated_rows": quality["deduplicated_copies"],
            "other_rows_excluded": quality["raw_rows"] - quality["valid_events"] - quality["deduplicated_copies"],
        },
        "revive_stage_counts": {name: event_counts[name] for name in REVIVE},
        "revive_events_without_offer_id": sum(e["event_name"] in REVIVE and not e.get("offer_id") for e in events),
        "offer_links": dict(Counter(r["death_link"] for r in offers)),
        "coverage": [dict(environment=key[0], client_version=key[1], event=key[2], rows=count)
                     for key, count in sorted(coverage.items())],
        "source_manifest": manifest, "source_quality": quality,
    }
    if output.exists():
        raise ValueError("Use a new funnel output directory")
    output.parent.mkdir(parents=True, exist_ok=True)
    with TemporaryDirectory(dir=output.parent) as temp:
        staged = Path(temp) / "funnel"
        staged.mkdir()
        _write_csv(staged / "deaths.csv", deaths, DEATH_FIELDS + (
            "failure_event_id", "failure_reason", "health_after_failure",
        ) + FOLLOWUP_FIELDS)
        _write_csv(staged / "offers.csv", offers, OFFER_FIELDS + FOLLOWUP_FIELDS)
        _write_csv(staged / "funnel_counts.csv", counts, ("branch", "stage", "events", "players", "denominator", "rate"))
        (staged / "coverage.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
        (staged / "funnel.html").write_text(_chart(counts, mode), encoding="utf-8")
        staged.rename(output)
    return {"mode": mode, "deaths": len(deaths), "offers": len(offers), "output": str(output)}
