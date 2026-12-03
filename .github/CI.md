# CM14 CI

<!-- CMU14: document the current CI workflow and its companion workflows. -->
[CI](workflows/ci.yml) runs on pushes and pull requests targeting `master`,
`staging`, or `stable`, and on merge queue entries. New revisions supersede
active runs for the same non-draft PR. Push runs finish independently.

## Checks

| Job | What it does |
| --- | --- |
| Build | Checks source and engine pins, compiles once, and publishes the test plan and binaries. |
| Validation | Starts alongside gameplay after Build. Runs the YAML linter first, then checks the CI tooling, unit tests, and assets. |
| Gameplay shards | Restore the integration assembly and runtime after Build. Each shard reports its own test failures. |
| Required Checks | Verifies job results and fresh evidence for every planned test group. |

Documentation-only changes follow the same policy. The gameplay planner splits long
groups using recorded fixture timings. The mapping and diagnostics group also covers
new tests outside the named groups in [the shard catalog](../Tools/_CMU14/ci-shards.json).

## PR runner use

An ordinary successful PR update uses four non-integration jobs: Build, Validation, Required
Checks, and Labels. The gameplay matrix can start as soon as the binaries are ready.
Queued shards check the YAML step on admission before downloading the runtime. Active
gameplay checks once a minute while the linter is pending. A confirmed YAML failure stops
gameplay and skips the remaining validation steps.
A failing preflight stops the gameplay matrix before it requests workers.
On a failed first attempt, the completion job updates the label and evaluates the
infrastructure retry on the same runner. Opening an issue allocates no runner
for label maintenance. Changes to the label definitions on master sync them
repository-wide, and maintainers can also dispatch Labels manually.

Sprite diffs and test-merge status updates on new commits share the PR labels
job. Requesting a review or submitting a comment-only review starts no label job.
The Rust map checker shares Validation on ready map PRs targeting master. Changed-map
drafts and manual map checks keep their standalone runner.

## Nightly integration tests

[Nightly Integration Tests](workflows/build-test-debug.yml) runs daily at 03:00 UTC
and can be dispatched manually. The full post-map-init sweep loads game maps, grids,
and shuttles. It shares the nightly runner with entity sweeps, localization, and
antagonist ghost-role tests. Both workflows use [one shared filter](../Tools/_CMU14/nightly-filter.txt).
Regular CI excludes that filter from every gameplay shard, including the catch-all.

Nightly also checks every map against the engine's map schema. Regular CI uses
the tested event diff, including newly added and renamed maps. It scans all maps
when the diff is unavailable or the schema, validator, or CI inputs change.

## Gameplay capacity

<!-- CMU14: cap concurrent jobs independently of the number of test groups. -->
One CI run uses up to eight gameplay runners at once. Remaining shards queue.
Multiple CI runs share the runner pool. With the optional
`CMU_GAMEPLAY_RUNNER=cmu-gameplay-14` setting, gameplay uses the dedicated
pool with the same per-run limit.

Measure queue delay from Build completion to runner assignment. Each shard's
timeout starts after runner assignment.

Open the failing job for logs and artifacts. Gameplay checkpoint artifacts
preserve progress for long-running shards if the final log is unavailable.

<!-- CMU14: document which failures qualify for an automatic retry. -->
[CI follow-up](workflows/ci-retry-infra.yml) retries eligible
infrastructure failures and GitHub-confirmed whole-job gameplay timeouts
once. A failed gameplay step or recorded test failure blocks a whole-job
timeout retry. Test execution timeouts and superseded PR runs are excluded.
<!-- CMU14: scheduled cancellation is deferred until retry requests survive between scans.
A scheduled watchdog requests cancellation if gameplay exceeds 35 minutes or
its job exceeds 41 minutes. After GitHub confirms cancellation, it restarts the
whole run once if no other job failed and the PR is still current. A cancellation
that does not complete within two minutes needs manual attention. The watchdog
runs from the default branch and needs an available standard runner.
-->
The retry starts only after GitHub marks CI complete. A run that remains stuck
in cancellation needs manual attention.
Required Checks still requires fresh passing evidence for the retried shard. The
[queue bouncer](workflows/ci-queue-bouncer.yml) cancels obsolete PR runs.
The follow-up job applies `S: CI Failure` when the current PR revision fails
Required Checks. A single sweep at 03:17 UTC removes resolved labels after
verifying the latest attempt passed on the current revision. Pending or
ambiguous runs keep their label. The required check itself updates immediately.
