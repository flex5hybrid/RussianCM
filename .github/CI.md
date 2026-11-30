# CM14 CI

<!-- CMU14: document the current CI workflow and its companion workflows. -->
[CI](workflows/ci.yml) runs on pushes and pull requests targeting `master`,
`staging`, or `stable`, and on merge queue entries. New revisions supersede
active runs for the same non-draft PR. Push runs finish independently.

## Checks

| Job | What it does |
| --- | --- |
| Build | Compiles once and publishes the source, test assemblies, and runtime artifacts. |
| Source Guards | Checks source and dependency rules and creates the test plan alongside Build. |
| YAML Linter | Validates prototypes against the compiled build. |
| Asset Validation | Checks attribution, maps, and sprites after Build. |
| Unit Tests and gameplay shards | Run the full suites after Build and Source Guards. They stop if YAML validation fails. |
| Required Checks | Waits for the jobs and verifies fresh test evidence for every planned group. This is the aggregate verdict. |

Documentation-only changes run the full suites too. Gameplay selectors live in
[`ci-shards.json`](../Tools/_CMU14/ci-shards.json). The planner splits long
groups and uses previous timings and failures to plan and prioritize work.
The `mapping_and_diagnostics` shard also covers tests outside named groups.

## Gameplay capacity

<!-- CMU14: distinguish the per-run gameplay limit from shared runner availability. -->
`max-parallel: 15` lets one CI run execute up to 15 gameplay shards at once.
It does not allocate runners or guarantee that the shards start together.
The 20 standard `ubuntu-latest` slots are shared with other runs and jobs.
If one run is using all 15 gameplay slots, five remain for other jobs. When
that matrix is idle, other jobs can use all 20. There is no reservation.

With the optional `CMU_GAMEPLAY_RUNNER=cmu-gameplay-14` setting, gameplay uses
a separate GitHub-hosted larger runner pool with up to 14 concurrent jobs
across runs.

## Gameplay queue time

<!-- CMU14: separate runner wait from test execution when diagnosing time to green. -->
Gameplay becomes eligible after Build and Source Guards finish. If a shard
is queued with no runner assigned and fewer than 15 shards are running,
the gameplay cap is not the bottleneck. The run shows which jobs are
waiting, but not whether the shared pool is busy or GitHub is slow to
provision runners.

To diagnose PR time to green, use the CI run for the current PR revision.
Record when Build and Source Guards both finished, when the first and last
shards got runners, and when Required Checks passed. Read shard execution
time separately from runner wait. Faster tests do not reduce the wait for
an unassigned runner; queue delay on the last job to finish delays the
required verdict.

Open the failing job for logs and artifacts. Gameplay checkpoint artifacts
preserve progress for long-running shards if the final log is unavailable.

<!-- CMU14: document which failures qualify for an automatic retry. -->
[Retry interrupted CI](workflows/ci-retry-infra.yml) retries eligible
infrastructure failures and GitHub-confirmed whole-job gameplay timeouts
once. A failed gameplay step or recorded test failure blocks a whole-job
timeout retry. Test execution timeouts and superseded PR runs are excluded.
<!-- CMU14: scheduled cancellation is deferred until retry requests survive between scans.
A scheduled watchdog requests cancellation if gameplay exceeds 35 minutes or
its job exceeds 47 minutes. After GitHub confirms cancellation, it restarts the
whole run once if no other job failed and the PR is still current. A cancellation
that does not complete within two minutes needs manual attention. The watchdog
runs from the default branch and needs an available standard runner.
-->
The retry starts only after GitHub marks CI complete. A run that remains stuck
in cancellation needs manual attention.
Required Checks still requires fresh passing evidence for the retried shard. The
[queue bouncer](workflows/ci-queue-bouncer.yml) cancels obsolete PR runs.
[CI Failure Label](workflows/ci-failure-label.yml) tracks the latest completed
Required Checks verdict for the current PR revision.
