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

<!-- CMU14: publish how gameplay jobs share standard runner capacity. -->
Each run can execute up to 13 gameplay shards at once. GitHub assigns the
shards to available runners. Overlapping runs share the 20 standard slots
with builds, validation, and other jobs, so jobs can wait for a runner when
the account reaches its limit. In Actions, the individual jobs show what is
running and what is waiting.

With the optional `CMU_GAMEPLAY_RUNNER=cmu-gameplay-14` setting, gameplay uses
a separate GitHub-hosted larger runner pool with up to 14 concurrent jobs
across runs and 13 per run.

## Failures and retries

Open the failing job for logs and artifacts. Gameplay checkpoint artifacts
preserve progress for long-running shards if the final log is unavailable.

[Retry interrupted CI](workflows/ci-retry-infra.yml) retries eligible
infrastructure failures once. Test failures, test execution timeouts, and
superseded PR runs are excluded. The
[queue bouncer](workflows/ci-queue-bouncer.yml) cancels obsolete PR runs.
[CI Failure Label](workflows/ci-failure-label.yml) tracks the latest completed
Required Checks verdict for the current PR revision.
