// Find a successful run of ci.yml for this exact commit on main that ran every Windows and
// macOS leg, and the package artifact it uploaded. Publication reuses those verified bytes
// instead of rerunning the tests, packing and package verification.
// Pull requests and pushes run only the Windows and macOS legs their changes need
// (eng/ci/platforms.mjs), so a push run may lack some; a scheduled (nightly) or manual run
// of main runs all of them, and so does the merge queue run of a release pull request (it
// assembles the release notes; eng/ci/plan.mjs, diffKind). A release thus keeps the guarantee
// that its commit passed CI on every platform.
// The merge queue run counts as the main run (D077.22): the queue moves main to exactly the
// commit its run tested, and that run uploads the same package artifact. It is taken only for
// a commit that is on main, and a push run on main that its queue run covered (eng/ci/covered.mjs)
// runs none of the legs, so the queue run is the one found.
// Runs with the runner's Node before any toolchain setup: Node built-ins only.
import assert from 'node:assert/strict';
import { appendFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import { releaseJobs } from '../ci/platforms.mjs';

export const CI_WORKFLOW = '.github/workflows/ci.yml';
export const CI_EVENTS = ['push', 'schedule', 'workflow_dispatch'];
// A merge queue entry's run: head_branch gh-readonly-queue/main/pr-<n>-<base sha>.
export const QUEUE_EVENT = 'merge_group';
export const QUEUE_BRANCH = 'gh-readonly-queue/main/';
export const artifactName = runId => `rax-sdk-${runId}`;
const dispatch = `Dispatch SDK CI on main (gh workflow run ci.yml --ref main) and publish after it succeeds.`;

const onMainBranch = run => (CI_EVENTS.includes(run.event) && run.head_branch === 'main')
  || (run.event === QUEUE_EVENT && run.head_branch?.startsWith(QUEUE_BRANCH));

// The successful runs of ci.yml on main, and of the merge queue, for the commit, newest first.
export function successfulCiRuns(runs, {repository, sha}) {
  const candidates = runs.filter(run => run.head_sha === sha && onMainBranch(run)
    && run.path?.split('@')[0] === CI_WORKFLOW && run.repository?.full_name === repository
    && run.head_repository?.full_name === repository);
  const green = candidates.filter(run => run.status === 'completed' && run.conclusion === 'success').sort((a, b) => b.id - a.id);
  if (green.length) return green;
  const latest = candidates.sort((a, b) => b.id - a.id)[0];
  if (!latest) throw new Error(`No run of ${CI_WORKFLOW} on main or in its merge queue exists for ${sha}. Publish only a commit on main whose CI succeeded.`);
  if (latest.status !== 'completed') throw new Error(`CI for ${sha} is still ${latest.status} (${latest.html_url}). Dispatch again after it succeeds.`);
  throw new Error(`CI for ${sha} concluded ${latest.conclusion} (${latest.html_url}). Rerun its failed jobs; publish needs a successful run.`);
}

// The Windows and macOS legs a run did not pass, as `name=conclusion`.
export function missingReleaseJobs(jobs) {
  return releaseJobs.filter(name => !jobs.some(job => job.name === name && job.conclusion === 'success'))
    .map(name => `${name}=${jobs.find(job => job.name === name)?.conclusion ?? 'missing'}`);
}

// The newest successful run that passed every Windows and macOS leg. `jobsOf(run)` lists its jobs; `onMain()` says
// whether the commit is on main, which a merge queue run needs (a queue entry whose group failed never reaches main).
export async function selectCiRun(runs, {repository, sha}, jobsOf, onMain = async () => false) {
  const green = successfulCiRuns(runs, {repository, sha});
  const missing = [];
  let main;
  for (const run of green) {
    if (run.event === QUEUE_EVENT && !(main ??= await onMain())) {
      missing.push(`${run.html_url} (${run.event}): ${sha} is not on main`);
      continue;
    }
    const absent = missingReleaseJobs(await jobsOf(run));
    if (!absent.length) return run;
    missing.push(`${run.html_url} (${run.event}): ${absent.join(', ')}`);
  }
  throw new Error(`No successful CI run for ${sha} ran every Windows and macOS job; ${missing.join('; ')}. ${dispatch}`);
}

// The marker artifact of a CI run built against the train feed (eng/ci/train-feed.mjs). That run used unpublished
// Runic Artifex Command Line or Runic Artifex Translations candidates, which are not the packages nuget.org serves, and restored
// without its lock files: it is never published.
export const TRAIN_FEED_ARTIFACT = 'train-feed';

export function refuseTrainFeed(artifacts, run) {
  if (artifacts.some(artifact => artifact.name === TRAIN_FEED_ARTIFACT))
    throw new Error(`CI run ${run.html_url} built against the ${TRAIN_FEED_ARTIFACT} (unpublished Runic Command Line or Runic Translations candidates), so it cannot be published. ` +
      'Publish them first, commit the lock files written again against nuget.org (eng/train/README.md, "Train feed"), and publish the commit whose CI ran without the train feed.');
}

export function selectArtifact(artifacts, run) {
  const name = artifactName(run.id);
  const found = artifacts.filter(a => a.name === name);
  if (found.length !== 1) throw new Error(`CI run ${run.html_url} has no single ${name} package artifact.`);
  const [artifact] = found;
  if (artifact.expired) throw new Error(`The ${name} artifact of ${run.html_url} has expired. Rerun all jobs of that CI run to regenerate it, or prepare a new version.`);
  assert.equal(artifact.workflow_run?.id, run.id, 'Artifact belongs to a different run');
  assert.equal(artifact.workflow_run?.head_sha, run.head_sha, 'Artifact belongs to a different commit');
  assert(Number.isSafeInteger(artifact.id) && artifact.id > 0, 'Artifact has no id');
  return artifact;
}

export async function findCiPackages({repository, sha, token, fetchImpl = fetch}) {
  assert.match(sha, /^[a-f0-9]{40}$/, 'Expected a full commit SHA');
  const api = async path => {
    const response = await fetchImpl(`https://api.github.com/repos/${repository}/${path}`, {headers: {
      accept: 'application/vnd.github+json', authorization: `Bearer ${token}`, 'x-github-api-version': '2022-11-28'}});
    if (!response.ok) throw new Error(`GitHub API ${path.split('?')[0]} failed: ${response.status}`);
    return response.json();
  };
  const runs = new Map();
  for (const query of [new URLSearchParams({head_sha: sha, branch: 'main', per_page: '100'}),
    new URLSearchParams({head_sha: sha, event: QUEUE_EVENT, per_page: '100'})])
    for (const run of (await api(`actions/workflows/ci.yml/runs?${query}`)).workflow_runs ?? []) runs.set(run.id, run);
  // The latest attempt's jobs; a full run has fewer than 100.
  const jobsOf = async run => (await api(`actions/runs/${run.id}/jobs?per_page=100`)).jobs;
  // main is the commit or a descendant of it.
  const onMain = async () => {
    try { return ['identical', 'ahead'].includes((await api(`compare/${sha}...main?per_page=1`)).status); } catch { return false; }
  };
  const run = await selectCiRun([...runs.values()], {repository, sha}, jobsOf, onMain);
  refuseTrainFeed((await api(`actions/runs/${run.id}/artifacts?name=${TRAIN_FEED_ARTIFACT}`)).artifacts, run);
  const artifact = selectArtifact((await api(`actions/runs/${run.id}/artifacts?name=${artifactName(run.id)}`)).artifacts, run);
  // Download by id: re-uploading under the same name creates a new id, so the bytes
  // downloaded later are exactly the artifact selected here.
  return {runId: String(run.id), runUrl: run.html_url, artifact: artifact.name, artifactId: String(artifact.id)};
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
  const {GITHUB_REPOSITORY: repository, GITHUB_SHA: sha, GH_TOKEN: token, GITHUB_OUTPUT: output} = process.env;
  assert(repository && sha && token && output, 'Run in GitHub Actions with GH_TOKEN');
  try {
    const found = await findCiPackages({repository, sha, token});
    appendFileSync(output, `run-id=${found.runId}\nartifact-id=${found.artifactId}\n`);
    console.log(`Reusing ${found.artifact} (artifact ${found.artifactId}) from ${found.runUrl}`);
  } catch (error) {
    console.log(`::error title=No reusable CI packages::${error.message}`);
    process.exit(1);
  }
}
