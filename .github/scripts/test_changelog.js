// CMU14: run without a remote, credentials or GitHub writes.
const test = require('node:test');
const assert = require('node:assert/strict');
const propose = require('./propose_changelog.js');

function fixture(pulls = [], status) {
  const calls = [];
  const warnings = [];
  const context = {
    repo: {owner: 'org', repo: 'game'},
    payload: {repository: {id: 1, default_branch: 'main', html_url: 'https://github.com/org/game'}},
  };
  const github = {
    paginate: async () => pulls,
    rest: {pulls: {create: async params => {
      calls.push(params);
      if (status) throw Object.assign(new Error('denied'), {status});
      return {data: {html_url: 'proposal'}};
    }}},
  };
  const core = {
    notice() {}, warning(message) { warnings.push(message); },
    summary: {addLink() { return this; }, async write() {}},
  };
  function git(...args) {
    calls.push(args);
    return {'rev-parse': 'base', 'write-tree': 'tree'}[args[0]] || '';
  }
  return {calls, warnings, run: () => propose({github, context, core}, git)};
}

test('only propose an isolated branch, ignoring same-named fork branches', async () => {
  const f = fixture([{head: {repo: {id: 2}, ref: 'automation/rucm-changelog-fork'}}]);
  await f.run();
  const head = 'automation/rucm-changelog-base-tree';
  assert.deepEqual(f.calls.filter(c => c[0] === 'push'), [['push', 'origin', 'HEAD:refs/heads/' + head]]);
  assert.equal(f.calls.at(-1).base, 'main');
  assert.equal(f.calls.at(-1).head, head);
});

test('leave pending reviews intact', async () => {
  const f = fixture([{head: {repo: {id: 1}, ref: 'automation/rucm-changelog-open'}}]);
  await f.run();
  assert.deepEqual(f.calls, []);
});

test('provide a manual link on policy denial and propagate service failures', async () => {
  const f = fixture([], 403);
  await f.run();
  assert.match(f.warnings[0], /org\/game\/compare\/main\.\.\.automation/);
  await assert.rejects(fixture([], 500).run(), /denied/);
});
