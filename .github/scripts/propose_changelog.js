// CMU14: propose staged changes without rewriting any existing branch.
const {execFileSync} = require('node:child_process');

module.exports = async ({github, context, core}, git = (...args) =>
  execFileSync('git', args, {encoding: 'utf8'}).trim()) => {
  const repository = context.payload.repository;
  const base = repository.default_branch;
  const prefix = 'automation/rucm-changelog-';
  const pulls = await github.paginate(github.rest.pulls.list, {
    ...context.repo, base, state: 'open', per_page: 100,
  });
  const pending = pulls.find(pr => pr.head.repo?.id === repository.id && pr.head.ref.startsWith(prefix));
  if (pending) {
    core.notice('Review the existing proposal: ' + pending.html_url);
    return;
  }

  const title = 'Auto-update changelog';
  const head = prefix + git('rev-parse', 'HEAD') + '-' + git('write-tree');
  const ref = 'refs/heads/' + head;
  if (!git('ls-remote', '--heads', 'origin', ref)) {
    git('commit', '-m', title);
    git('push', 'origin', 'HEAD:' + ref);
  } else {
    git('fetch', '--no-tags', 'origin', ref);
    if (git('rev-parse', 'FETCH_HEAD^{tree}') !== git('write-tree') ||
        git('show', '-s', '--format=%P', 'FETCH_HEAD') !== git('rev-parse', 'HEAD'))
      throw new Error('Existing proposal does not match the staged tree and parent');
  }

  const compare = repository.html_url + '/compare/' + base + '...' + head + '?expand=1';
  await core.summary.addLink('Review changelog changes', compare).write();
  try {
    const {data} = await github.rest.pulls.create({
      ...context.repo, base, head, title,
      body: 'Generated from merged changes. Review the YAML and retain the commit title when squashing.',
    });
    core.notice('Created ' + data.html_url);
  } catch (error) {
    if (error.status !== 403 && !(error.status === 422 && /not permitted|not allowed/i.test(error.message)))
      throw error;
    core.warning('GitHub declined automatic PR creation. Open the proposal manually: ' + compare);
  }
};
