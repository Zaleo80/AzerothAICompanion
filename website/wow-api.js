(() => {
  const repo = 'Zaleo80/AzerothAICompanion';
  const checks = [...document.querySelectorAll('[data-api-check]')].map(createCheck);

  function createCheck(link) {
    const history = link.href;
    const workflow = 'wow-api-' + link.dataset.apiCheck + '.yml';
    const url = 'https://api.github.com/repos/' + repo + '/actions/workflows/' +
      workflow + '/runs?branch=Develop&event=push&per_page=1';

    function show(state, label, run) {
      link.dataset.state = state;
      link.href = run ? 'https://github.com/' + repo + '/actions/runs/' + run.id : history;
      link.querySelector('strong').textContent = label;
      link.nextElementSibling.textContent = 'Develop' + (run ? ' · ' + run.head_sha.slice(0, 7) : '');
    }

    let busy = false;
    async function refresh() {
      if (busy || document.hidden) return;
      busy = true;
      try {
        const response = await fetch(url, {
          credentials: 'omit', referrerPolicy: 'no-referrer', cache: 'no-cache',
          signal: AbortSignal.timeout(8000)
        });
        if (!response.ok) throw new Error();
        const {workflow_runs: runs} = await response.json();
        if (!Array.isArray(runs)) throw new Error();
        if (!runs.length) return show('unknown', 'No runs yet');
        const run = runs[0];
        if (run.path !== '.github/workflows/' + workflow || run.head_branch !== 'Develop' || run.event !== 'push' ||
            !Number.isSafeInteger(run.id) || run.id <= 0 || !/^[a-f0-9]{40}$/.test(run.head_sha)) throw new Error();
        if (run.status === 'in_progress') return show('pending', 'Running', run);
        if (['queued', 'requested', 'waiting', 'pending'].includes(run.status)) return show('pending', 'Queued', run);
        if (run.status !== 'completed') throw new Error();
        switch (run.conclusion) {
          case 'success': return show('passed', 'Passed', run);
          case 'failure': return show('failed', 'Failed', run);
          case 'timed_out': return show('failed', 'Timed out', run);
          case 'cancelled': return show('unknown', 'Cancelled', run);
          case 'skipped': return show('unknown', 'Skipped', run);
          default: return show('unknown', 'View result', run);
        }
      } catch {
        show('unknown', 'Unavailable');
      } finally {
        busy = false;
      }
    }

    return refresh;
  }

  function update() {
    return Promise.all(checks.map(check => check()));
  }
  update();
  setInterval(update, 180000);
  document.addEventListener('visibilitychange', update);
})();
