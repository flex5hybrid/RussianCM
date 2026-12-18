#!/usr/bin/env bash
# CMU14: read-only CI status with real job links; no inferred runner capacity.
# Usage: Tools/ci_queue_status.sh [owner/repo] [--branch BRANCH] [--summary]
set -euo pipefail

# CMU14: scope live status to the branch and skip logs in summary mode.
REPO=cmss13-devs/ColonialMarines14
if [[ $# -gt 0 && $1 != --* ]]; then
  REPO=$1
  shift
fi
filters=()
summary=false
while [[ $# -gt 0 ]]; do
  case "$1" in
    --branch)
      if [[ $# -lt 2 || -z $2 || $2 == --* ]]; then
        echo 'Missing branch name for --branch' >&2
        exit 2
      fi
      filters+=(--branch "$2")
      shift 2
      ;;
    --summary) summary=true; shift ;;
    *) echo "Unknown option: $1" >&2; exit 2 ;;
  esac
done
runs=$(gh run list --repo "$REPO" --workflow ci.yml --limit 20 "${filters[@]}" \
  --json databaseId,status,conclusion,headBranch,displayTitle,createdAt,url)

echo "Recent CI runs ($REPO):"
# CMU14: a pending workflow can have running jobs. Fetch each detailed run once.
while IFS= read -r run; do
  id=$(jq -r '.databaseId' <<<"$run")
  if [[ $(jq -r '.showJobs' <<<"$run") == true ]]; then
    gh api "repos/$REPO/actions/runs/$id/jobs?per_page=100" --paginate
  else
    printf '%s\n' '{"jobs":[]}'
  fi | jq -sr --argjson run "$run" --argjson summary "$summary" '
      def elapsed($start; $end):
        if $start and $end then
          (($end | fromdateiso8601) - ($start | fromdateiso8601)) as $seconds
          | "\(($seconds / 60) | floor)m \($seconds % 60)s"
        else "—" end;
      [.[].jobs[]] as $jobs
      | ([$jobs[] | select(.status == "in_progress")] | length) as $running
      | ([$jobs[] | select(.status != "completed" and .status != "in_progress")] | length) as $waiting
      | ([$jobs[] | select(.status == "completed")] | length) as $done
      | (if $run.status == "completed" then $run.conclusion
         elif $running > 0 then "running · \($running) running, \($waiting) waiting, \($done) finished"
         elif $waiting > 0 then "waiting · \($waiting) waiting, \($done) finished"
         else $run.status end) as $status
      # CMU14: summarize gameplay separately from builds and other gates.
      | (if $summary and $run.status != "completed" then
           ([$jobs[] | select(.name | startswith("Tests ("))]) as $shards
           | if ($shards | length) == 0 then ""
             else ($shards | group_by(.conclusion // .status)
               | map({key: (.[0].conclusion // .[0].status), value: length}) | from_entries) as $counts
             | ([$shards[] | select(.status != "in_progress" and .status != "completed")] | length) as $waiting
             | "\n  Gameplay: \($counts.in_progress // 0) running, \($waiting) waiting, \($counts.success // 0) passed, \($counts.failure // 0) failed"
             end
         else "" end) as $gameplay
      | "\($run.databaseId) [\($status)] \($run.headBranch) - \($run.displayTitle)\n  \($run.url)\($gameplay)",
        (
          select($summary | not)
          | (now | todateiso8601) as $now
          | $jobs[]
          # Pending jobs can have a started_at timestamp before a runner picks them up.
          | (if .status == "in_progress" or (.status == "completed" and .runner_name)
             then .started_at else null end) as $started
          | (if .conclusion == "skipped" then "—"
             else elapsed(.created_at; $started // .completed_at // $now) end) as $queue
          | elapsed($started; .completed_at // $now) as $runtime
          | (if .name == "Required Checks" and .conclusion == "success"
             then " · Full green \(elapsed($run.createdAt; .completed_at))" else "" end) as $verdict
          | "  [\(.conclusion // .status)] \(.name)  Queue \($queue) · Run \($runtime)\($verdict)\n    \(.html_url)"
        )'
done < <(jq -c --argjson summary "$summary" '([.[] | select(.conclusion == "success")][0].databaseId) as $green |
  .[] | select(($summary | not) or .status != "completed")
  | .showJobs = (.status != "completed" or .conclusion == "failure" or .databaseId == $green)' <<<"$runs")

# CMU14: compare first-attempt failure feedback across the recent run window.
if [[ $summary == false && ${#filters[@]} -eq 0 ]]; then
  python3 "$(dirname "$0")/_CMU14/ci_failure_timing.py" "$REPO"
elif [[ $summary == true && $(jq 'all(.[]; .status == "completed")' <<<"$runs") == true ]]; then
  echo 'No active CI runs.'
fi
