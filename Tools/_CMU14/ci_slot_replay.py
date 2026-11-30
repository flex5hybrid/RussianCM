"""Replay one recorded plan with shared gameplay queues and measured job overhead."""

import argparse
from datetime import datetime
from dataclasses import dataclass
import heapq
from statistics import median
import json
import re
import subprocess
from pathlib import Path

from adaptive_ci import ACCOUNT_SLOTS, MAX_LANES, POOL_RUN_LIMIT, assign_slots
from ci_failure_timing import api, CASE, STAMP


@dataclass
class Timing:
    created: float = 0
    ready: float = 0
    other: float = 0
    verdict: float = 0
    setup: float = 0
    cleanup: float = 0
    rotation: int = 0


@dataclass
class Run:
    id: str
    shards: list
    records: dict
    timing: Timing
    admission: str = "slots"


def replay(runs, mode, pool_size=MAX_LANES):
    slot_end = [0.0] * MAX_LANES
    pools = {"pool": [], "standard": []}
    run_end = [[0.0] * POOL_RUN_LIMIT for _ in runs]
    failure = [None] * len(runs)
    finish = [0.0] * len(runs)
    fixed = []
    for i, run in enumerate(runs):
        t = run.timing
        ready = t.created + t.ready
        admission = run.admission if mode == "recorded" else mode
        if admission in pools:
            pools[admission].append((ready, i, 0))
            continue
        balanced = assign_slots(run.shards, t.rotation) if mode == "balanced" else {}
        for j, shard in enumerate(run.shards):
            slot = balanced.get(shard["name"], shard.get("slot", (j + t.rotation) % MAX_LANES))
            fixed.append((ready, i, j, slot))

    def scheduled(i, j, admitted):
        run = runs[i]
        t = run.timing
        start = admitted + t.setup
        record = run.records[run.shards[j]["name"]]
        end = start + record["seconds"] + t.cleanup
        finish[i] = max(finish[i], end - t.created)
        if record.get("first_failure_seconds") is not None:
            at = start - t.created + record["first_failure_seconds"]
            failure[i] = at if failure[i] is None else min(at, failure[i])
        return end

    for ready, i, j, slot in sorted(fixed):
        slot_end[slot] = scheduled(i, j, max(ready, slot_end[slot]))

    for admission, pending in pools.items():
        pool_end = [0.0] * (ACCOUNT_SLOTS if admission == "standard" else pool_size)
        while pending:
            admitted, ready, i, j, selected = min(
                (max(ready, run_end[i][0], pool_end[0]), ready, i, j, index)
                for index, (ready, i, j) in enumerate(pending))
            end = scheduled(i, j, admitted)
            heapq.heapreplace(pool_end, end)
            heapq.heapreplace(run_end[i], end)
            if j + 1 < len(runs[i].shards):
                pending[selected] = (ready, i, j + 1)
            else:
                pending.pop(selected)
    return list(zip(failure, finish))


def historical_failures(repo, jobs, records):
    missing = {name for name, record in records.items() if name != "unit" and
               record.get("counters", {}).get("failed") and record.get("first_failure_seconds") is None}
    for job in jobs.values():
        if not missing or not job["name"].startswith("Tests (") or job["conclusion"] != "failure":
            continue
        try:
            log = api(repo, f"jobs/{job['id']}/logs", "--allow-escape-sequences")
        except subprocess.CalledProcessError:
            continue
        starts = {}
        group = None
        for line in log.decode(errors="replace").splitlines():
            match = STAMP.match(line)
            if not match:
                continue
            phase = re.match(r"(\w+) / (?:full|priority|remaining): starting; limit ", match[2])
            if phase:
                group = phase[1]
                starts.setdefault(group, datetime.fromisoformat(match[1]))
            elif group in missing and CASE.match(match[2]):
                offset = (datetime.fromisoformat(match[1]) - starts[group]).total_seconds()
                if 0 <= offset <= records[group]["seconds"]:
                    records[group]["first_failure_seconds"] = offset
                    missing.remove(group)


def workflow_times(repo, run_id, records):
    base = f"runs/{run_id}"
    run = json.loads(api(repo, base))
    if run["run_attempt"] != 1:
        raise ValueError("retried runs lack attempt-bound plan artifacts")
    pages = json.loads(api(repo, base + "/attempts/1/jobs?per_page=100", "--paginate", "--slurp"))
    jobs = {job["name"]: job for page in pages for job in page["jobs"]}
    historical_failures(repo, jobs, records)
    created = datetime.fromisoformat(run["created_at"])

    def seconds(job, field):
        return (datetime.fromisoformat(job[field]) - created).total_seconds()

    ready = max(seconds(jobs[name], "completed_at") for name in ("Build", "Source Guards"))
    verdict = jobs["Required Checks"]
    other = max((seconds(job, "completed_at") for name, job in jobs.items()
                 if name in ("YAML Linter", "Unit Tests", "Asset Validation") and job["conclusion"] != "skipped"),
                default=ready)
    setup, cleanup = [], []
    for job in jobs.values():
        if not job["name"].startswith("Tests ("):
            continue
        step = next((s for s in job["steps"] if s["name"] == "Run gameplay groups"), None)
        if step and step["conclusion"] in ("success", "failure"):
            setup.append(seconds(step, "started_at") - seconds(job, "started_at"))
            cleanup.append(seconds(job, "completed_at") - seconds(step, "completed_at"))
    if not setup:
        raise ValueError(f"Run {run_id} has no measured gameplay setup")
    last_gameplay = max(seconds(job, "completed_at") for job in jobs.values()
                        if job["name"].startswith("Tests ("))
    return Timing(created.timestamp(), ready, other,
                  seconds(verdict, "completed_at") - max(ready, other, last_gameplay),
                  median(setup), median(cleanup), run["run_number"] - 1)


def read_run(plan_path, history_path, repo):
    plan, history = (json.loads(p.read_text()) for p in (plan_path, history_path))
    if any(not plan.get(k) or plan[k] != history.get(k) for k in ("run_id", "source_sha")):
        raise ValueError("plan and observations must belong to the same run and tested revision")
    shards = plan["shards"]
    records = history["records"]
    if not shards or any(s["name"] not in records or records[s["name"]].get("reused")
                         or records[s["name"]].get("seconds", 0) <= 0 for s in shards):
        raise ValueError(f"Run {plan['run_id']} lacks execution times for some planned gameplay groups")
    timing = workflow_times(repo, plan["run_id"], records) if repo else Timing()
    return Run(plan["run_id"], shards, records, timing, plan.get("gameplay_admission", "slots"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("plan", type=Path)
    parser.add_argument("history", type=Path)
    parser.add_argument("--repo", help="include hosted job timing and runner setup")
    parser.add_argument("--with-run", action="append", nargs=2, type=Path, default=[],
                        metavar=("PLAN", "HISTORY"), help="share slots with this run at its recorded admission time")
    args = parser.parse_args()
    if args.with_run and not args.repo:
        parser.error("--with-run requires --repo for admission times")
    try:
        runs = [read_run(p, h, args.repo) for p, h in [(args.plan, args.history), *args.with_run]]
    except (OSError, ValueError, KeyError) as error:
        parser.error(str(error))
    if len({r.id for r in runs}) != len(runs):
        parser.error("each run can enter the replay once")
    models = [("recorded admission", "recorded", MAX_LANES), ("balanced slots", "balanced", MAX_LANES)]
    models.extend((f"shared pool with {lanes} lanes and {POOL_RUN_LIMIT} per run", "pool", lanes)
                  for lanes in (12, 13, MAX_LANES))
    for label, mode, pool_size in models:
        for run, (first, end) in zip(runs, replay(runs, mode, pool_size)):
            t = run.timing
            missing = any(run.records[s["name"]].get("counters", {}).get("failed")
                          and run.records[s["name"]].get("first_failure_seconds") is None for s in run.shards)
            first_text = "unavailable" if missing else "none recorded" if first is None else f"{first:.1f}s"
            report = f"{run.id} {label}: first gameplay failure {first_text}, gameplay span {end - t.ready:.1f}s"
            if args.repo:
                report += f", modeled Required Checks {max(end, t.other) + t.verdict:.1f}s"
            print(report)


if __name__ == "__main__":
    main()
