"""Report first-attempt test feedback using timestamped GitHub job logs."""

from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
import json
import re
from statistics import median
import subprocess
import sys

STAMP = re.compile(r"^(\S+Z)\s+(.*)")
CASE = re.compile(r"(?:\|\s*)?Failed .+ \[")
INFRA = re.compile(r"##\[error\](?:The runner has received a shutdown signal|Failed to (?:Create|Finalize)Artifact|"
                   r"Gameplay setup overran before tests started|The action '(?:Lane |Gameplay setup - )[^']+' has timed out after)")
TIMEOUT = re.compile(r": wall-clock timeout after |(?:##\[error\]|::error::)Test host hang:")


def api(repo, path, *options):
    return subprocess.check_output(["gh", "api", *options, f"repos/{repo}/actions/{path}"])


def stamp(value):
    return datetime.fromisoformat(value)


def inspect_run(repo, run):
    run_id = run["id"]
    if run["run_attempt"] > 1:
        run = json.loads(api(repo, f"runs/{run_id}/attempts/1"))
    start = stamp(run["created_at"])
    end = stamp(run["updated_at"]) if run["status"] == "completed" else datetime.now(timezone.utc)
    events = {}
    if run["conclusion"] in ("failure", "timed_out", "cancelled"):
        pages = json.loads(api(repo, f"runs/{run_id}/attempts/1/jobs?per_page=100", "--paginate", "--slurp"))
        for job in (j for page in pages for j in page["jobs"]):
            if job["conclusion"] not in ("failure", "cancelled", "timed_out") or job["name"] == "Required Checks":
                continue
            # CMU14: the unit suite can run as a step in Validation or Build, or as its own historical job.
            is_test = job["name"].startswith(("Tests (", "Unit Tests")) or any(
                step["name"] == "Unit tests" and step["conclusion"] in ("failure", "timed_out", "cancelled")
                for step in job.get("steps", []))
            try:
                lines = api(repo, f"jobs/{job['id']}/logs", "--allow-escape-sequences").decode(errors="replace").splitlines()
            except subprocess.CalledProcessError:
                events.setdefault("unavailable logs", []).append(job["name"])
                continue
            found = False
            for line in lines:
                match = STAMP.match(line)
                if not match:
                    continue
                message = match[2]
                if is_test and CASE.match(message):
                    kind = "test failure"
                elif INFRA.match(message):
                    kind = "infrastructure"
                elif is_test and TIMEOUT.search(message):
                    kind = "timeout"
                else:
                    continue
                events.setdefault(kind, []).append((stamp(match[1]) - start).total_seconds())
                found = True
            if not found:
                events.setdefault("unclassified jobs", []).append(job["name"])
    return run_id, start, end, events


def main(repo):
    runs = json.loads(api(repo, "workflows/ci.yml/runs?per_page=20"))["workflow_runs"]
    runs = [run for run in runs if run["conclusion"] not in ("action_required", "skipped")]
    with ThreadPoolExecutor(max_workers=4) as pool:
        rows = list(pool.map(lambda run: inspect_run(repo, run), runs))
    samples = {"solo": [], "overlapping": []}
    print("First attempt, seconds from workflow creation; overlap within this 20-run window")
    for run_id, start, end, events in rows:
        cohort = "overlapping" if any(i != run_id and a < end and start < b for i, a, b, _ in rows) else "solo"
        if "test failure" in events and "unavailable logs" not in events:
            samples[cohort].append(min(events["test failure"]))
        fields = [f"{key}: {min(values):.1f}s" if isinstance(values[0], float)
                  else f"{key}: {', '.join(values)}" for key, values in events.items()]
        print(f"{run_id} {cohort}: " + ("; ".join(fields) or "no classified failure"))
    for cohort, values in samples.items():
        print(f"{cohort}: {len(values)} timed test-failing runs"
              + (f", median first failure {median(values):.1f}s" if values else ""))


if __name__ == "__main__":
    main(sys.argv[1])
