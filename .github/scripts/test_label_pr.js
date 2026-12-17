// CMU14: requested events can lack PR metadata for forks.
const test = require('node:test');
const assert = require('node:assert/strict');
const resolve = require('./label_pr.js');

function fixture() {
  const trigger = {id: 123, event: 'pull_request', head_sha: 'abc'};
  const context = {repo: {owner: 'org', repo: 'game'}, payload: {workflow_run: trigger}};
  const run = {...trigger, display_title: 'PR #42 synchronize · Title', path: '.github/workflows/ci.yml',
    pull_requests: [], head_repository: {id: 77}, head_branch: 'feature'};
  const pr = {number: 42, state: 'open', base: {ref: 'master'}, labels: [],
    head: {repo: {id: 77, fork: true}, ref: 'feature', sha: 'abc'}};
  const github = {rest: {
    actions: {getWorkflowRun: async ({run_id}) => {
      assert.equal(run_id, 123);
      return {data: run};
    }},
    pulls: {get: async ({pull_number}) => {
      assert.equal(pull_number, 42);
      return {data: pr};
    }},
  }};
  return {pr, run, resolve: () => resolve({github, context})};
}

test('resolve a fork even when the requested event has no title', async () => {
  const f = fixture();
  assert.deepEqual(await f.resolve(), {pr: f.pr, action: 'synchronize'});
});

test('ignore old heads, mismatched forks and unrelated workflow paths', async () => {
  for (const mutate of [
    f => f.pr.head.sha = 'new',
    f => f.pr.head.repo.id = 78,
    f => f.run.path = '.github/workflows/other.yml',
    f => f.run.pull_requests = [{number: 43}],
  ]) {
    const f = fixture();
    mutate(f);
    assert.equal(await f.resolve(), undefined);
  }
});
