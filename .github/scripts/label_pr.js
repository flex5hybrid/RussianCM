// CMU14: workflow_run runs the default branch's code. Fork runs can omit pull_requests.
// Bind the event to a live API record before changing any labels, comments or PR state.
module.exports = async ({github, context, core}) => {
  const trigger = context.payload.workflow_run;
  if (trigger.event !== 'pull_request') return;
  let run = trigger;
  if (!trigger.path || !trigger.display_title?.startsWith('PR #')) {
    const {data} = await github.rest.actions.getWorkflowRun({...context.repo, run_id: trigger.id});
    if (data.id !== trigger.id || data.head_sha !== trigger.head_sha) return;
    run = data;
  }
  const hint = /^PR #([1-9]\d*) (opened|reopened|ready_for_review|synchronize|closed) /.exec(run.display_title);
  if (!hint || run.event !== 'pull_request' || run.path !== '.github/workflows/ci.yml')
    return;
  const number = Number(hint[1]);
  const action = hint[2];
  if (!Number.isSafeInteger(number) || (run.pull_requests?.length &&
      !run.pull_requests.some(candidate => candidate.number === number)))
    return;

  const {data: pr} = await github.rest.pulls.get({...context.repo, pull_number: number});
  if (!pr.head.repo || pr.head.repo.id !== run.head_repository?.id ||
      pr.head.ref !== run.head_branch || pr.head.sha !== run.head_sha ||
      !['master', 'staging', 'stable'].includes(pr.base.ref) ||
      pr.state !== (action === 'closed' ? 'closed' : 'open'))
    return;

  if ((action === 'opened' || action === 'ready_for_review') && pr.head.repo.fork &&
      ['master', 'main', 'develop', 'stable', 'staging'].includes(pr.head.ref)) {
    await github.rest.issues.createComment({
      ...context.repo, issue_number: number,
      body: 'Please create a feature branch on your fork and reopen this contribution as a new pull request. ' +
        'See the [SS14 Git guide](https://docs.spacestation14.com/en/general-development/setup/git-for-the-ss14-developer.html).',
    });
    await github.rest.pulls.update({...context.repo, pull_number: number, state: 'closed'});
    return;
  }

  if (['synchronize', 'closed'].includes(action) &&
      pr.labels.some(label => ['Test Merge', 'TM: Live', 'TM: Conflict', 'TM: Outdated'].includes(label.name))) {
    context.payload.pull_request = pr;
    context.payload.action = action;
    await require('./test_merge.js').onPullRequest({github, context, core});
  }
  if (action !== 'closed')
    return {pr, action};
};
