import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {runInNewContext} from 'node:vm';

const read = path => readFileSync(new URL('../' + path, import.meta.url), 'utf8');
const root = 'https://github.com/Zaleo80/AzerothAICompanion/actions/workflows/';
const editions = ['Forever', 'Retail'];
const links = [], history = [], results = new Map();
for (const edition of editions) {
  const key = edition.toLowerCase();
  const workflow = 'wow-api-' + key + '.yml';
  const href = root + workflow + '?query=branch%3ADevelop+event%3Apush';
  const yaml = read('.github/workflows/' + workflow);
  assert.ok(yaml.includes('edition: ' + edition) && yaml.includes('uses: ./.github/workflows/wow-api.yml'));
  for (const file of ['website/index.html', 'website/trust.html', 'website/community.html']) {
    const html = read(file);
    assert.ok(html.includes('src="wow-api.js?'));
    assert.equal(html.match(/data-api-check=/g).length, 2);
    assert.ok(html.includes('data-api-check="' + key + '" aria-live="polite" href="' + href +
      '"><span>WoW:' + edition + ' API</span><strong>GitHub ↗</strong></a><small>Develop</small>'));
  }
  for (const file of ['README.md', 'CONTRIBUTING.md']) {
    assert.ok(read(file).includes(workflow + '/badge.svg?branch=Develop&event=push)](' + href + ')'));
  }
  const status = {};
  history.push(href);
  links.push({href, dataset: {apiCheck: key}, status, querySelector: () => status, nextElementSibling: {}});
}

let refresh, calls = 0;
const document = {hidden: true, querySelectorAll: () => links, addEventListener() {}};
runInNewContext(read('website/wow-api.js'), {
  document, AbortSignal,
  setInterval(fn, delay) { assert.equal(delay, 180000); refresh = fn; },
  async fetch(url, options) {
    calls++;
    assert.equal(options.credentials, 'omit');
    const key = url.match(/workflows\/wow-api-(forever|retail)\.yml\/runs\?branch=Develop&event=push&per_page=1$/)[1];
    const runs = results.get(key);
    return {ok: runs !== null, json: async () => ({workflow_runs: runs})};
  }
});
assert.equal(calls, 0);
document.hidden = false;
for (const [index, link] of links.entries()) {
  const other = links[1-index];
  const key = link.dataset.apiCheck;
  const run = {id: 42, head_sha: 'a'.repeat(40), event: 'push', head_branch: 'Develop',
    path: '.github/workflows/wow-api-' + key + '.yml', status: 'completed', conclusion: 'success'};
  const otherRun = {...run, id: 43, path: run.path.replace(key, other.dataset.apiCheck)};
  results.set(other.dataset.apiCheck, [otherRun]);
  for (const [changes, state, label] of [
    [{status: 'queued'}, 'pending', 'Queued'],
    [{status: 'in_progress'}, 'pending', 'Running'],
    [{conclusion: 'failure'}, 'failed', 'Failed'],
    [{conclusion: 'timed_out'}, 'failed', 'Timed out'],
    [{conclusion: 'cancelled'}, 'unknown', 'Cancelled'],
    [{conclusion: 'skipped'}, 'unknown', 'Skipped'],
    [{}, 'passed', 'Passed']
  ]) {
    results.set(key, [{...run, ...changes}]);
    await refresh();
    assert.equal(link.dataset.state, state);
    assert.equal(link.status.textContent, label);
    assert.equal(link.nextElementSibling.textContent, 'Develop · aaaaaaa');
    assert.ok(link.href.endsWith('/actions/runs/42'));
    assert.equal(other.dataset.state, 'passed');
    assert.ok(other.href.endsWith('/actions/runs/43'));
  }
  for (const runs of [null, [], [{}], [otherRun], [{...run, head_branch: 'main'}], [{...run, event: 'pull_request'}]]) {
    results.set(key, runs);
    await refresh();
    assert.equal(link.dataset.state, 'unknown');
    assert.equal(link.href, history[index]);
    assert.equal(link.nextElementSibling.textContent, 'Develop');
    assert.equal(other.dataset.state, 'passed');
  }
}
console.log('Independent Forever and Retail badges passed.');
