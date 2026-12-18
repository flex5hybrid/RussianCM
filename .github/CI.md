# CM14 CI

<!-- CMU14: document the current CI workflow and its companion workflows. -->
[CI](workflows/ci.yml) runs on pushes and pull requests targeting `master`,
`staging`, or `stable`, and on merge queue entries. New revisions supersede
active runs for the same non-draft PR. A newer push to `master` cancels its
predecessor. Staging, stable and merge queue runs remain independent.

A PR changing only Markdown files at the repository root or directly under
`Docs/` checks line endings and reports Required Checks without compiling or
starting test runners. Build compares the tested merge against its first parent
and considers both sides of renames. Missing or empty diffs run the full suite.
Pushes and merge queue entries always take the full path.

## Checks

| Job | What it does |
| --- | --- |
| Build | Checks source and engine pins, compiles once, and publishes the test plan and binaries. |
| Validation | Starts alongside gameplay after Build. Runs the YAML linter first, then checks the CI tooling, unit tests, and assets. |
| Gameplay shards | Restore the integration assembly and runtime after Build. Each shard reports its own test failures. |
| Required Checks | Verifies job results and fresh evidence for every planned test group. |

The gameplay planner splits long groups using recorded fixture timings.
The serial gameplay group uses two fixture partitions when enough work is
available. Each partition still uses one NUnit worker. Broad change hints
skip the extra priority test process unless a fixture previously failed. The mapping and diagnostics group also covers
new tests outside the named groups in [the shard catalog](../Tools/_CMU14/ci-shards.json).

## PR runner use

An ordinary successful PR update uses four non-integration jobs: Build, Validation, Required
Checks, and Labels. The gameplay matrix can start as soon as the binaries are ready.
Queued shards check the YAML step on admission before downloading the runtime. Active
gameplay checks once a minute while the linter is pending. A confirmed YAML failure stops
gameplay and skips the remaining validation steps.
A failing preflight stops the gameplay matrix before it requests workers.
Opening an issue allocates no runner for label maintenance. Changes to the label
definitions on master sync them repository-wide, and maintainers can also
dispatch Labels manually.

[Labels](workflows/labels.yml) uses CI's requested event to run default-branch
scripts. It checks the PR number, source repository, branch, commit and state
against GitHub before updating metadata. Only data from the PR is fetched for
sprite diffs and advisory comments. Test merge updates share that runner.
Closing a PR supersedes its active CI run. The close event itself starts no
tests, and Labels only needs a runner for test merge cleanup.

The Rust map rules run in Validation for ready PRs targeting master. Changed
maps on drafts use the path-filtered job in Nightly Integration Tests. To check
both map trees manually, dispatch that workflow with `maps_only` enabled.

## Nightly integration tests

[Nightly Integration Tests](workflows/build-test-debug.yml) runs daily at 03:00 UTC
and can be dispatched manually. The full post-map-init sweep loads game maps, grids,
and shuttles. It shares the nightly runner with entity sweeps, localization, and
antagonist ghost-role tests. Both workflows use [one shared filter](../Tools/_CMU14/nightly-filter.txt).
Regular CI excludes that filter from every gameplay shard, including the catch-all.

Nightly also checks every map against the engine's map schema. Regular CI uses
the tested event diff, including newly added and renamed maps. It scans all maps
on master pushes so changes from a cancelled predecessor remain covered. It
also scans all maps if the diff is unavailable or validation inputs change.

## Gameplay capacity

<!-- CMU14: cap concurrent jobs independently of the number of test groups. -->
One CI run uses up to eight gameplay runners at once. When more groups are
queued, a measured group under ten minutes can share a runner with one other
group. The pair must fit a 20-minute estimate without increasing the predicted
finish time. Failed, unmeasured and split groups stay separate. Each group
keeps its own filters, test results and coverage checks.
Multiple CI runs share the runner pool. With the optional
`CMU_GAMEPLAY_RUNNER=cmu-gameplay-14` setting, gameplay uses the dedicated
pool with the same per-run limit.

Measure queue delay from Build completion to runner assignment. Each shard's
runner timeout starts after assignment. Paired groups share the 30-minute execution budget.

Open the failing job for logs and artifacts. Gameplay checkpoint artifacts
preserve progress for long-running shards if the final log is unavailable.

<!-- CMU14: Required Checks is the CI verdict. -->
If infrastructure fails, rerun the failed jobs manually in GitHub Actions.
Required Checks verifies fresh passing evidence for each rerun shard.

## Releases

<!-- CMU14: one production dispatch and one test merge dispatch. -->
[Publish](workflows/publish.yml) builds the client and both server platforms
in parallel. Public builds prepare the SDK and optional audio during source
checkout. Clean releases cache NuGet packages. Both release workflows build
the packaging tool with the same release and platform flags as the content.
Use `dry_run` to verify all three packages without updating the
CDN, changelog or test merge labels. The optional [Changelog](workflows/update-changelog.yml)
runs alongside packaging and posts its own Discord update after committing changes.

[Publish Test Merge](workflows/publish-test-merge.yml) resolves the PRs and
builds the same three platforms in parallel. The final runner reads the merged
engine pin and verified packages using trusted release tools. It updates labels
and announces the merged PRs only after the CDN confirms publication. Neither
publisher needs to rebuild successful platforms to retry an upload.
