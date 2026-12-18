// CMU14: PR advisory checks run from the trusted base commit.
module.exports = async ({github, context, core}) => {
  const pr = context.payload.pull_request;
  if (pr.user.type === 'Bot') return;
  const messages = [];
  const maintainer = ['MEMBER', 'OWNER'].includes(pr.author_association);

  // Template defaults, missing changelog headers and malformed changelog lines.
  const description = pr.body || '';
  if (!maintainer && description.trim() !== '') {
    const template = [];

    const defaults = [
      'add: Added fun!',
      'remove: Removed fun!',
      'tweak: Changed fun!',
      'fix: Fixed fun!',
      'map: Mapped fun!',
      'admin: Admin related change!',
      'code: Code related change for contributors!',
      // CMU14 Begin: placeholders from the RussianCM PR template.
      'add: Добавлено что-то новое!',
      'remove: Удалено что-то лишнее!',
      'tweak: Изменено что-то существующее!',
      'fix: Исправлено что-то сломанное!',
      'map: Изменена карта!',
      'admin: Изменение для администраторов!',
      'code: Изменение в коде для разработчиков!'
      // CMU14 End
    ];

    const found = defaults.filter(line => description.includes(line));
    if (found.length > 0) {
      template.push(`It looks like your PR description contains the default changelog entries from the template:\n\n` +
        `${found.map(l => `- \`${l}\``).join('\n')}\n\n` +
        `Please replace it with your actual changelog entries, or remove them entirely.`);
    }

    const withoutComments = description.replace(/<!--[\s\S]*?-->/g, '');
    const headerRegex = /^[ \t]*(?::cl:|🆑)[ \t]*[^\r\n]*\r?$/im; // CMU14
    const header = headerRegex.exec(withoutComments);

    if (!header) {
      template.push(`You are missing the required \`:cl:\`/\`🆑\` changelog header.\n\n` +
        `Please add a changelog section in your PR description detailing major changes, like:\n\n` +
        `\`\`\`\n:cl:\n- add: New feature added\n- fix: Resolved a bug\n\`\`\`\n\n` +
        `If your change does not need a changelog, you can add an empty one:\n\n` +
        `\`\`\`\n:cl:\n\`\`\``);
    } else {
      const afterHeader = withoutComments.slice(header.index + header[0].length);
      const nextHeading = afterHeader.search(/^[ \t]*(?:#{1,6}[ \t]+|:cl:|🆑)/im); // CMU14
      const block = (nextHeading >= 0 ? afterHeader.slice(0, nextHeading) : afterHeader).trim();
      const validLine = /^\s*[-*]?\s*(add|remove|tweak|fix|map|code|admin):\s*\S.*$/i;
      const candidateLine = /^\s*[-*]?\s*[a-z]+\s*:/i;
      const lines = block.split(/\r?\n/).filter(line => line.trim() !== '');
      const invalid = lines.filter(line => candidateLine.test(line) && !validLine.test(line));
      const valid = lines.filter(line => validLine.test(line));

      if (invalid.length > 0) {
        template.push(`Your changelog contains unsupported or malformed entries:\n\n` +
          `${invalid.map(l => `- \`${l.trim()}\``).join('\n')}\n\n` +
          `Allowed types are \`add\`, \`remove\`, \`tweak\`, \`fix\`, \`map\`, \`code\`, and \`admin\`.`);
      } else if (block !== '' && valid.length === 0) {
        template.push(`A changelog header was found, but the block is not empty and contains no valid changelog entries. ` +
          `Use lines such as \`- fix: Description\`, or leave the block empty if no changelog is needed.`);
      }
    }

    if (template.length > 0)
      messages.push(`<!-- check-pr:template -->\n\n${template.join('\n\n')}`);
  }

  // GitHub caps raw diffs at 300 files and the file-list API at 3000.
  const { execFileSync } = require('node:child_process');
  const diff = execFileSync('git', [
    'diff', '--no-ext-diff', '--no-textconv', '--submodule=short', '--ignore-submodules=none',
    `${pr.base.sha}...${pr.head.sha}`, '--',
    'Resources/Changelog/CMU.yml', 'Resources/Changelog/Parts', 'RobustToolbox', 'RSI.NET'
  ], { encoding: 'utf8', maxBuffer: 16 * 1024 * 1024 });
  const sections = ('\n' + diff).split('\ndiff --git ');

  // manual edits to the generated changelog files
  const editsChangelog = sections.some(s => s.startsWith('a/Resources/Changelog/CMU.yml '));
  const editsParts = sections.some(s => s.startsWith('a/Resources/Changelog/Parts/'));
  if (editsChangelog || editsParts) {
    let changelog = '';
    if (editsChangelog) {
      changelog += `It looks like this PR modifies \`Resources/Changelog/CMU.yml\`.\n\n` +
        `That file is generated automatically by the changelog bot from the \`:cl:\` section of PR descriptions, ` +
        `so manual edits will be overwritten on the next update.\n\n`;
    }
    if (editsParts) {
      changelog += `It looks like this PR adds or edits files in \`Resources/Changelog/Parts/\`.\n\n` +
        `Hand-written parts are picked up by \`Tools/update_changelog_parts.py\` and do work, ` +
        `but they are very discouraged: the \`:cl:\` section of the PR description is the normal ` +
        `method, and parts are extra work for no gain.\n\n`;
    }

    changelog += `Please make your changelog entries in the PR description instead:\n\n` +
      `\`\`\`\n:cl:\n- add: New feature added\n\`\`\`\n\n` +
      `If you already have a \`:cl:\` section, just remove the changelog file changes from this PR.`;

    messages.push(`<!-- check-pr:changelog -->\n\n${changelog}`);
  }

  // submodule pointers are maintainer territory
  const submodules = maintainer ? {} : {
    'RobustToolbox': { owner: 'cmss13-devs', repo: 'RobustToolbox' },
    'RSI.NET': { owner: 'space-wizards', repo: 'RSI.NET' }
  };

  let changedCount = 0;
  let downgrade = false;

  for (const [path, sub] of Object.entries(submodules)) {
    const section = sections.find(s => s.startsWith(`a/${path} b/`));
    const oldSha = section?.match(/^-Subproject commit ([0-9a-f]{40})/m)?.[1];
    const newSha = section?.match(/^\+Subproject commit ([0-9a-f]{40})/m)?.[1];
    if (oldSha === newSha) continue;

    changedCount++;

    if (!oldSha || !newSha) {
      messages.push(`<!-- check-pr:submodules ${path} ${oldSha ?? 'gone'} -> ${newSha ?? 'gone'} -->\n` +
        `This PR ${!newSha ? 'removes' : 'adds'} the \`${path}\` submodule.\n\n` +
        `Submodule pointers are maintainer territory, drop these changes unless that was intentional.`);
      continue;
    }

    let submodule = `<!-- check-pr:submodules ${path} ${oldSha} -> ${newSha} -->\n` +
      `This PR updates the \`${path}\` submodule pointer:\n` +
      `\`${oldSha.slice(0, 10)}\` → \`${newSha.slice(0, 10)}\` ` +
      `([compare](https://github.com/${sub.owner}/${sub.repo}/compare/${oldSha}...${newSha}))`;

    try {
      const { data } = await github.request('GET /repos/{owner}/{repo}/compare/{basehead}', {
        owner: sub.owner,
        repo: sub.repo,
        basehead: `${oldSha}...${newSha}`
      });
      if (data.status === 'behind') {
        downgrade = true;
        submodule += `\n\n:warning: **This is a downgrade, the new commit is ${data.behind_by} commits behind the current one.**\n` +
          `Submodules must only move forward. To update the engine see the wiki, do not restore an old pointer.`;
      } else if (data.status === 'ahead') {
        submodule += `\n\nForward update, ${data.ahead_by} commits ahead.`;
      } else if (data.status === 'diverged') {
        submodule += `\n\nThe new commit has diverged from the current one (${data.ahead_by} ahead, ${data.behind_by} behind).`;
      }
    } catch (e) {
      submodule += `\n\nCould not determine the update direction (commit not found in \`${sub.owner}/${sub.repo}\`), verify manually.`;
    }

    messages.push(submodule);
  }

  if (messages.length === 0) return;

  // one comment per PR state; each message opens with its dedup marker
  const comments = await github.paginate(github.rest.issues.listComments, {
    owner: context.repo.owner,
    repo: context.repo.repo,
    issue_number: pr.number,
    per_page: 100
  });
  const fresh = messages.filter(m => !comments.some(c => c.body.includes(m.split('\n')[0])));
  if (downgrade)
    core.setFailed('Submodule downgrade detected, the pointer must only move forward.');
  if (fresh.length === 0) return;

  const submoduleFresh = fresh.some(m => m.includes('check-pr:submodules'));
  const others = pr.changed_files - changedCount;
  if (submoduleFresh && others > 0)
    fresh.push(`:information_source: The submodule update ships alongside ${others} other changed file${others === 1 ? '' : 's'}. Keep engine syncs pointer-only where possible so they stay reviewable.`);

  await github.rest.issues.createComment({
    owner: context.repo.owner,
    repo: context.repo.repo,
    issue_number: pr.number,
    body: fresh.join('\n\n')
  });
};
