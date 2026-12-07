import { test } from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, writeFileSync, readFileSync, readdirSync, rmSync, chmodSync, symlinkSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { resolve } from 'node:path';
import { root, workspace } from '../run.mjs';
import { sourceDigest } from './source-state.mjs';
import { snapshot } from './snapshot.mjs';
import { buildPaths, validateBuild } from './build-artifact.mjs';
import { readToolchain } from '../toolchain.mjs';
import { managedGroups, managedTests, jobSuites, webTests, plan, applicationFixtures, applicationFixtureCommands } from './plan.mjs';
import { actArguments } from './local.mjs';
import { nativeLegs, testTimeoutScales, wpfLegs } from './platforms.mjs';
import { testTimeoutScale } from './test-timeout-scale.mjs';
import { describeExitCode } from './windows-native-run.mjs';
import { npmReleaseAgeArguments } from '../dependencies/release-age.mjs';

const yaml = path => Bun.YAML.parse(readFileSync(resolve(root, path), 'utf8'));
const workflow = yaml('.github/workflows/ci.yml');
const fixture = action => {
  const directory = mkdtempSync(resolve(tmpdir(), 'runic-ci-test-'));
  const git = (...args) => execFileSync('git', args, { cwd: directory, stdio: 'pipe' });
  try {
    git('init', '--quiet');
    git('remote', 'add', 'origin', 'https://github.com/Runic-Artifex/runic-sdk.git');
    writeFileSync(resolve(directory, '.gitignore'), 'ignored/\n');
    writeFileSync(resolve(directory, 'tracked'), 'original');
    git('add', '.');
    git('-c', 'user.name=CI test', '-c', 'user.email=ci@example.invalid', '-c', 'commit.gpgsign=false', 'commit', '--quiet', '-m', 'fixture');
    action(directory, git);
  } finally { rmSync(directory, { recursive: true, force: true }); }
};

test('source identity detects edits, new files, deletion, executable modes and symlinks', () => fixture(directory => {
  const initial = sourceDigest(directory);
  const tracked = resolve(directory, 'tracked');
  writeFileSync(tracked, 'edited');
  assert.notEqual(sourceDigest(directory), initial);
  writeFileSync(tracked, 'original');
  chmodSync(tracked, 0o755);
  assert.notEqual(sourceDigest(directory), initial);
  chmodSync(tracked, 0o644);
  mkdirSync(resolve(directory, 'ignored'));
  writeFileSync(resolve(directory, 'ignored/output'), 'build');
  assert.equal(sourceDigest(directory), initial);
  symlinkSync('tracked', resolve(directory, 'link'));
  assert.notEqual(sourceDigest(directory), initial);
  rmSync(resolve(directory, 'link'));
  rmSync(tracked);
  assert.notEqual(sourceDigest(directory), initial);
}));

test('local runs freeze dirty and untracked source without carrying ignored build output', () => fixture((directory, git) => {
  // Include a tracked, ignored input and a staged addition, like a real dirty checkout.
  mkdirSync(resolve(directory, 'ignored'));
  writeFileSync(resolve(directory, 'ignored/input'), 'tracked input');
  git('add', '--force', 'ignored/input');
  writeFileSync(resolve(directory, 'ignored/output'), 'build output');
  writeFileSync(resolve(directory, 'new'), 'untracked input');
  symlinkSync('new', resolve(directory, 'link'));
  rmSync(resolve(directory, 'tracked'));
  const destination = mkdtempSync(resolve(tmpdir(), 'runic-ci-snapshot-'));
  try {
    snapshot(directory, destination);
    assert.equal(sourceDigest(destination), sourceDigest(directory));
    const frozen = sourceDigest(destination);
    writeFileSync(resolve(directory, 'new'), 'next edit');
    assert.equal(sourceDigest(destination), frozen);
    assert.notEqual(sourceDigest(directory), frozen);
    assert.equal(execFileSync('git', ['remote', 'get-url', 'origin'], { cwd: destination, encoding: 'utf8' }).trim(), 'https://github.com/Runic-Artifex/runic-sdk.git');
  } finally { rmSync(destination, { recursive: true, force: true }); }
}));

test('build outputs cannot be reused for another source, checkout, platform or toolchain', () => {
  const expected = { schema: 'runic.ci-build/1', revision: 'a', source: 'b', directory: '/work', platform: 'linux', architecture: 'x64', configuration: 'Release', sdk: '10.0.302' };
  validateBuild(expected, expected);
  for (const key of Object.keys(expected))
    assert.throws(() => validateBuild({ ...expected, [key]: 'different' }, expected), new RegExp(key));
});

test('archive paths include managed and web outputs and reject escaping paths', () => fixture(directory => {
  writeFileSync(resolve(directory, 'RunicSdk.Core.slnx'), '<Solution><Project Path="tests/Example.Tests.csproj" /></Solution>');
  for (const path of ['tests/bin', 'tests/obj', 'web/dist']) mkdirSync(resolve(directory, path), { recursive: true });
  assert.deepEqual(buildPaths(directory, [{ path: 'web' }]), ['tests/bin', 'tests/obj', 'web/dist']);
  assert.throws(() => buildPaths(directory, [{ path: '../outside' }]), /Unsafe build path/);
}));

test('all managed executable suites are assigned exactly once to workflow groups', () => {
  // One step runs every planned group's projects at once (C4, eng/ci/test-managed.mjs), every project also after another
  // failed, and each group's reports upload on their own. Coverage only outside pull requests and the merge queue.
  const { steps } = workflow.jobs.managed;
  assert.equal(workflow.jobs.managed.strategy, undefined);
  const restore = steps.find(step => step.uses === './.github/actions/restore-build');
  assert.equal(restore?.id, 'restore');
  const runs = steps.filter(step => step.run?.includes('eng/ci/test-managed.mjs'));
  assert.equal(runs.length, 1);
  const [step] = runs;
  assert.equal(step.id, 'suites');
  assert.equal(step.if, "${{ !cancelled() && steps.restore.outcome == 'success' && needs.plan.outputs.managed != '[]' }}");
  assert.equal(step.env.MANAGED_GROUPS, "${{ join(fromJSON(needs.plan.outputs.managed), ' ') }}");
  assert.equal(step.env.COVERAGE, "${{ (github.event_name == 'pull_request' || github.event_name == 'merge_group') && '--no-coverage' || '' }}");
  assert.match(step.run, /bun eng\/ci\/test-managed\.mjs --parallel 3 "\$\{coverage\[@\]\}" "\$\{groups\[@\]\}"/);
  const uploads = steps.slice(steps.indexOf(step) + 1, steps.indexOf(step) + 1 + managedGroups.length);
  assert.deepEqual(uploads.map(step => step.name), managedGroups.map(group => `Retain ${group} test results`));
  for (const [index, group] of managedGroups.entries()) {
    const upload = uploads[index];
    assert.ok(upload.uses?.startsWith('actions/upload-artifact@'), group);
    assert.equal(upload.if, `\${{ always() && steps.suites.outcome != 'skipped' && contains(fromJSON(needs.plan.outputs.managed), '${group}') }}`);
    assert.equal(upload.with.name, `managed-test-results-${group}-\${{ github.run_id }}`);
    assert.equal(upload.with.path, `artifacts/test-results/${group}\n!artifacts/test-results/${group}/*/_*\n`);
  }
  assert.ok(readFileSync(resolve(root, 'eng/ci/test-managed.mjs'), 'utf8').includes('`artifacts/test-results/${group}`'));
  assert.deepEqual(plan(null).managed, managedGroups);
  const suites = managedTests(root, 'win32');
  assert.equal(new Set(suites.map(item => item.path)).size, suites.length);
  for (const group of managedGroups) assert.ok(suites.some(item => item.group === group), group);
  for (const path of ['tests/dotnet/Runic.Platform.Runtime.Tests/Runic.Platform.Runtime.Tests.csproj',
    'tests/dotnet/Runic.Platform.Linux.Tests/Runic.Platform.Linux.Tests.csproj',
    'tests/dotnet/Runic.Application.Tool.Tests/Runic.Application.Tool.Tests.csproj'])
    assert.ok(suites.some(item => item.path === path), path);
  // The WPF hybrid editor example's TUnit suite runs with the application group.
  assert.ok(suites.some(item => item.path === 'examples/wpf-hybrid-editor/Tests/HybridNotes.Tests.csproj' && item.group === 'application'));
  // The suites another job runs are not managed suites, and that job runs them.
  for (const [job, paths] of Object.entries(jobSuites))
    for (const path of paths) {
      assert.ok(!suites.some(item => item.path === path), path);
      assert.ok(workflow.jobs[job].steps.some(step => step.run?.includes(`dotnet run --project ${path.slice(0, path.lastIndexOf('/'))} `)), path);
    }
  assert.ok(workflow.jobs.native.steps.some(step =>
    step.run?.includes('dotnet publish tests/dotnet/Runic.Platform.Runtime.Tests/') && step.run.includes('PublishAot=true')));
});

test('every executable application fixture runs in CI', () => {
  // Experiments are measured by hand; see tests/fixtures/application/experiments.
  // A project counts as executable unless it declares itself a library, so an
  // OutputType inherited from a Directory.Build.props file is covered too.
  const fixtures = readdirSync(resolve(root, 'tests/fixtures/application'), { recursive: true })
    .map(path => `tests/fixtures/application/${path.replaceAll('\\', '/')}`)
    .filter(path => path.endsWith('.csproj') && !/\/(bin|obj|experiments)\//.test(path)
      && !/<OutputType>Library<\/OutputType>/.test(readFileSync(resolve(root, path), 'utf8')));
  // Only command lines count, not paths filters or comments. A fixture that
  // restores packed packages runs through its own package-smoke.mjs.
  const commands = readdirSync(resolve(root, '.github/workflows'))
    .flatMap(name => readFileSync(resolve(root, '.github/workflows', name), 'utf8').split('\n'))
    .filter(line => /\bdotnet (run|publish|test)\b/.test(line) || /\b(bun|node) \S*package-smoke\.mjs\b/.test(line));
  // A package-smoke.mjs in the fixture's root folder also covers its nested projects.
  const runByWorkflow = path => {
    const directory = path.slice(0, path.lastIndexOf('/'));
    const fixture = path.split('/').slice(0, 4).join('/');
    return commands.some(line => line.includes(path) || line.includes(`${directory}/package-smoke.mjs`)
      || line.includes(`${fixture}/package-smoke.mjs`) || new RegExp(`${directory.replaceAll('.', '\\.')}(?=[\\s"']|$)`).test(line));
  };
  const suites = managedTests(root, 'linux').map(item => item.path);
  const listed = applicationFixtures.map(item => item.path);
  assert.ok(fixtures.length >= 7, fixtures.join(', '));
  for (const path of fixtures)
    assert.ok(suites.includes(path) || listed.includes(path) || runByWorkflow(path), path);
  assert.ok(!runByWorkflow('tests/fixtures/application/reactiveui-reactive-flavor/ReactiveUiReactiveFlavorProof.csproj'));
  for (const path of ['reactiveui-reactive-flavor/ReactiveUiReactiveFlavorProof.csproj',
    'reactiveui-reactive-flavor/ReactiveUiReactiveSourceGeneratorProof.csproj', 'reactiveui25-aot/ReactiveUi25AotProof.csproj'])
    assert.ok(listed.includes(`tests/fixtures/application/${path}`), path);
  // The managed job runs on Linux, so it publishes and runs the NativeAOT fixture.
  const linux = applicationFixtureCommands('Release', root, 'linux').map(([command, args]) => [command, ...args].join(' '));
  assert.ok(linux.some(line => line.startsWith('dotnet publish') && line.includes('ReactiveUi25AotProof.csproj')));
  assert.ok(linux.some(line => line.endsWith('/ReactiveUi25AotProof')));
  const windows = applicationFixtureCommands('Release', root, 'win32');
  assert.ok(windows.every(([, args]) => args[0] === 'run'));
  assert.equal(workflow.jobs.managed['runs-on'], 'ubuntu-24.04');
});

test('every web package with a test script has a planned step in the web job', () => {
  const expected = workspace.npm.filter(item => JSON.parse(readFileSync(resolve(root, item.path, 'package.json'))).scripts?.test).map(item => item.path.split('/').at(-1));
  assert.deepEqual(webTests().map(item => item.package), expected);
  const { steps } = workflow.jobs.web;
  assert.equal(workflow.jobs.web.strategy, undefined);
  assert.equal(steps.find(step => step.uses === './.github/actions/restore-build')?.id, 'restore');
  const tests = steps.filter(step => step.run === 'bun run --bun test');
  assert.deepEqual(tests.map(step => step['working-directory']), expected.map(name => `packages/web/${name}`));
  for (const step of tests) {
    const name = step['working-directory'].split('/').at(-1);
    assert.equal(step.name, `Test ${name}`);
    assert.equal(step.if, `\${{ !cancelled() && steps.restore.outcome == 'success' && contains(fromJSON(needs.plan.outputs.web), '${name}') }}`);
  }
  assert.deepEqual(plan(null).web, expected);
  // vite-plugin-runic runs under real Node with Chromium; the browser installs only when it, views (menu bar) or a
  // framework adapter with text-field tests is planned.
  assert.equal(webTests().filter(item => item.node).length, 1);
  const setup = steps.find(step => step.uses === './.github/actions/setup-sdk');
  assert.equal(setup.with.node, 'true');
  const browser = steps.find(step => step.uses === './.github/actions/install-browser');
  assert.equal(browser?.if,
    "${{ contains(fromJSON(needs.plan.outputs.web), 'vite-plugin-runic') || contains(fromJSON(needs.plan.outputs.web), 'views') || "
    + "contains(fromJSON(needs.plan.outputs.web), 'angular') || contains(fromJSON(needs.plan.outputs.web), 'react') || "
    + "contains(fromJSON(needs.plan.outputs.web), 'vue') || contains(fromJSON(needs.plan.outputs.web), 'svelte') }}");
  // The Svelte checks and npm framework consumers follow the plan's frameworks output.
  const frameworks = steps.filter(step => step.if?.includes('needs.plan.outputs.frameworks'));
  assert.deepEqual(frameworks.map(step => step.run), ['bun run --bun check', 'bun run --bun check', 'bun tests/web/svelte-package-consumers/package-consumers.mjs']);
  for (const step of frameworks)
    assert.equal(step.if, "${{ !cancelled() && steps.restore.outcome == 'success' && fromJSON(needs.plan.outputs.frameworks) }}");
  // The framework adapters, views-effect, the Vite plugin and SvelteKit also run their tests at their lowest peers when one of them is planned.
  const lowest = steps.find(step => step.run === 'bun tests/web/lowest-peers/lowest-peers.mjs');
  for (const name of ['react', 'vue', 'svelte', 'views-effect', 'vite-plugin-runic', 'sveltekit', 'angular'])
    assert.ok(lowest?.if.includes(`contains(fromJSON(needs.plan.outputs.web), '${name}')`), name);
  assert.equal(lowest.env.RUNIC_LOWEST_PEER_PACKAGES, '${{ needs.plan.outputs.web }}');
  const inline = workflow.jobs.web.steps.find(step => step.name === 'Verify Svelte inline SSR and hydration');
  assert.equal(inline, undefined);
});

test('verification gate includes all jobs and candidates are independent of test failures', () => {
  assert.deepEqual([...workflow.jobs.verify.needs].sort(), Object.keys(workflow.jobs).filter(key => key !== 'verify').sort());
  assert.equal(workflow.jobs.verify.if, 'always()');
  // The build job packs the candidates after archiving its outputs, before and independently of any test job.
  assert.equal(workflow.jobs.packages, undefined);
  const build = workflow.jobs.build.steps;
  const archive = build.findIndex(step => step.with?.name === 'sdk-build-${{ github.run_id }}');
  const pack = build.findIndex(step => step.run === 'bun eng/run.mjs pack-built');
  const upload = build.findIndex(step => step.with?.name === 'runic-sdk-${{ github.run_id }}');
  assert.ok(archive >= 0 && pack > archive && upload > pack, build.map(step => step.name ?? step.uses).join('\n'));
  assert.ok(build.slice(pack, upload).some(step => step.run === 'bun eng/release/verify-template-locks.mjs'));
  for (const id of ['templates', 'package-consumers', 'wpf']) assert.deepEqual(workflow.jobs[id].needs, ['plan', 'build']);
  for (const job of Object.values(workflow.jobs))
    if (job.strategy) assert.equal(job.strategy['fail-fast'], false);
});

test('package consumers verify isolated NuGet and npm installations', () => {
  const step = workflow.jobs['package-consumers'].steps.find(item =>
    item.name === 'Verify isolated NuGet and npm consumers');
  assert.equal(step?.run, 'bun run verify-packages');
});

test('Views replace the Bridge application gates', () => {
  assert.ok(workflow.jobs.views);
  assert.equal(workflow.jobs.bridge, undefined);
  assert.equal(workflow.jobs.customers, undefined);
  const steps = workflow.jobs.views.steps.map(step => step.run ?? '').join('\n');
  for (const path of ['examples/first-window/browser-smoke.mjs', 'examples/first-window/navigation-smoke.mjs',
    'examples/notes-view-first/window-smoke.mjs',
    'examples/first-window-desktop/browser-smoke.mjs',
    'examples/shared-library-clients/browser-smoke.mjs',
    'examples/notes-view-first/browser-smoke.mjs', 'examples/notes-view-first/menu-bar-smoke.mjs', 'examples/notes-reactive-views/browser-smoke.mjs',
    'examples/notes-reactive-views/hmr-smoke.mjs', 'examples/notes-reactive-views/ide-host-smoke.mjs',
    'examples/notes-reactive-views/dotnet-hot-reload-smoke.mjs'])
    assert.ok(steps.includes(path), path);
  assert.ok(workflow.jobs['package-consumers'].steps.some(step =>
    step.run?.includes('examples/first-window/package-smoke.mjs')));
  assert.ok(workflow.jobs['package-consumers'].steps.some(step =>
    step.uses === './.github/actions/install-browser'));
  assert.ok(workflow.jobs['package-consumers'].steps.some(step =>
    step.run?.includes('bun run --cwd packages/web/views --bun build')));
  assert.ok(workflow.jobs['package-consumers'].steps.some(step =>
    step.run?.includes('examples/first-window-desktop/package-smoke.mjs')));
  // W230-002: the navigator through a packaged Bridge window, with JIT and NativeAOT.
  assert.ok(workflow.jobs['package-consumers'].steps.some(step =>
    step.run === 'bun tests/fixtures/application/navigation-consumer/package-smoke.mjs'));
  // W240-003: the packed Runic.Navigation alone, with no Runic build assets or Node, with JIT and NativeAOT.
  assert.ok(workflow.jobs['package-consumers'].steps.some(step =>
    step.run === 'bun tests/fixtures/navigation/standalone-consumer/package-smoke.mjs'));
  // W240-006: the packed ReactiveUI navigation adapters pull in no Runic.Application.Views.
  assert.ok(workflow.jobs['package-consumers'].steps.some(step =>
    step.run === 'bun tests/fixtures/navigation/reactiveui-consumer/package-smoke.mjs'));
  assert.ok(workflow.jobs.native.steps.some(step =>
    step.run?.includes('dotnet publish examples/first-window/FirstWindow.csproj') && step.run.includes('PublishAot=true')));
});

test('local checks are focused and Linux workflow selection leaves native OS coverage to GitHub', () => {
  const scripts = JSON.parse(readFileSync(resolve(root, 'package.json'))).scripts;
  assert.equal(scripts.test, 'bun eng/test.mjs');
  assert.equal(scripts.verify, 'bun eng/test.mjs');
  const args = actArguments(['--job', 'templates'], 'runner', '/artifacts', 1234, '/snapshot');
  assert.equal(args[args.indexOf('--workflows') + 1], '/snapshot/.github/workflows/ci.yml');
  assert.equal(args[args.indexOf('--directory') + 1], '/snapshot');
  assert.equal(args[args.indexOf('--matrix') + 1], 'os:ubuntu-24.04');
  assert.deepEqual(args.slice(-2), ['--job', 'templates']);
  // The Arm entries run on runners act does not map, so local runs keep both linux-x64 shards.
  assert.deepEqual(nativeLegs.map(item => [item.rid, item.os, item.shard]),
    [['linux-x64', 'ubuntu-24.04', 'window'], ['linux-x64', 'ubuntu-24.04', 'platform'], ['linux-arm64', 'ubuntu-24.04-arm', 'window'],
      ['linux-arm64', 'ubuntu-24.04-arm', 'platform'], ['win-x64', 'windows-latest', 'window'],
      ['win-x64', 'windows-latest', 'platform'], ['win-arm64', 'windows-11-arm', 'window'],
      ['win-arm64', 'windows-11-arm', 'platform'], ['osx-arm64', 'macos-26', 'window'],
      ['osx-arm64', 'macos-26', 'platform']]);
  // act passes no container engine into its jobs, so the musl container step does not run there.
  const musl = workflow.jobs['native-musl'];
  assert.deepEqual(musl.strategy.matrix.include.map(item => [item.rid, item.os]),
    [['linux-musl-x64', 'ubuntu-24.04'], ['linux-musl-arm64', 'ubuntu-24.04-arm']]);
  const container = musl.steps.find(step => step.run?.includes('eng/ci/native-musl.sh'));
  assert.equal(container?.if, '${{ !env.ACT }}');
  assert.match(container.run, /docker run .*--security-opt seccomp=unconfined/s);
  assert.match(musl.env.ALPINE_IMAGE, /^docker\.io\/library\/alpine:3\.22@sha256:[0-9a-f]{64}$/);
});

test('every test job scales its condition waits by RUNIC_TEST_TIMEOUT_SCALE for its runner', () => {
  // setup-sdk sets the scale first; the jobs that do not set up the SDK run no tests, except native-musl, which sets it
  // itself and passes it into its container.
  const setup = yaml('.github/actions/setup-sdk/action.yml');
  assert.equal(setup.runs.steps[0].uses, './.github/actions/test-timeout-scale');
  const action = yaml('.github/actions/test-timeout-scale/action.yml');
  assert.deepEqual(action.runs.steps.map(step => step.run), ['node eng/ci/test-timeout-scale.mjs']);
  // A job that calls a reusable workflow (native-libraries) runs no tests itself.
  const scaled = job => job.uses !== undefined || job.steps.some(step => ['./.github/actions/setup-sdk', './.github/actions/test-timeout-scale'].includes(step.uses));
  assert.deepEqual(Object.entries(workflow.jobs).filter(([, job]) => !scaled(job)).map(([name]) => name), ['verify']);
  const musl = workflow.jobs['native-musl'];
  assert.ok(musl.steps.findIndex(step => step.uses === './.github/actions/test-timeout-scale') <
    musl.steps.findIndex(step => step.run?.includes('eng/ci/native-musl.sh')));
  assert.match(musl.steps.find(step => step.run?.includes('eng/ci/native-musl.sh')).run, /-e RUNIC_TEST_TIMEOUT_SCALE /);
  assert.match(workflow.jobs.native.steps.find(step => step.run?.includes('bash eng/ci/real-portal.sh')).run, /-e RUNIC_TEST_TIMEOUT_SCALE /);
  // The variable replaced RUNIC_SMOKE_TIMEOUT_SCALE and the native legs' smoke-timeout-scale.
  assert.doesNotMatch(readFileSync(resolve(root, '.github/workflows/ci.yml'), 'utf8'), /RUNIC_SMOKE_TIMEOUT_SCALE|smoke-timeout-scale/);
  assert.ok(nativeLegs.every(leg => !('smoke-timeout-scale' in leg)));
  assert.deepEqual(testTimeoutScales, { 'Linux-X64': '4', 'Linux-ARM64': '4', 'Windows-X64': '5', 'Windows-ARM64': '6', 'macOS-ARM64': '6' });
  // Every runner a matrix names has a scale (GitHub's RUNNER_OS and RUNNER_ARCH).
  const runner = os => `${os.startsWith('ubuntu') ? 'Linux' : os.startsWith('windows') ? 'Windows' : 'macOS'}-${/arm|macos/.test(os) ? 'ARM64' : 'X64'}`;
  for (const os of [...nativeLegs, ...wpfLegs].map(leg => leg.os)) assert.ok(testTimeoutScales[runner(os)], os);
});

test('test-timeout-scale picks the runner value unless the job sets a positive one', () => {
  assert.equal(testTimeoutScale('Windows', 'X64', undefined), '5');
  assert.equal(testTimeoutScale('Linux', 'ARM64', ''), '4');
  assert.equal(testTimeoutScale('macOS', 'ARM64', '1.5'), '1.5');
  assert.throws(() => testTimeoutScale('Linux', 'X64', '0'), /must be a positive number, got 0/);
  assert.throws(() => testTimeoutScale('Linux', 'X64', 'fast'), /must be a positive number/);
  assert.throws(() => testTimeoutScale('FreeBSD', 'X64', undefined), /no value for the FreeBSD X64 runner/);
  const directory = mkdtempSync(resolve(tmpdir(), 'runic-ci-scale-'));
  try {
    const environment = resolve(directory, 'env');
    writeFileSync(environment, '');
    execFileSync(process.execPath, [resolve(root, 'eng/ci/test-timeout-scale.mjs')], {
      env: { ...process.env, RUNNER_OS: 'Windows', RUNNER_ARCH: 'ARM64', GITHUB_ENV: environment, RUNIC_TEST_TIMEOUT_SCALE: '' }, stdio: 'pipe' });
    assert.equal(readFileSync(environment, 'utf8'), 'RUNIC_TEST_TIMEOUT_SCALE=6\n');
  } finally { rmSync(directory, { recursive: true, force: true }); }
});

test('template lanes cover every framework once and run the creator check in one lane', () => {
  const { strategy, steps } = workflow.jobs.templates;
  assert.deepEqual(strategy.matrix.include, [
    { first: 'react', second: 'svelte', creator: '1' },
    { first: 'vue', second: 'angular', 'desktop-smoke': '1' },
    { first: 'sveltekit', node: '26.12.1' },
    { first: 'angular-vite' },
    { first: 'react', 'dotnet-sdk': '10.0.404' },
    { first: 'react', 'dotnet-sdk': '10.0.115', 'dotnet-sdk-certified': 'false' },
  ]);
  assert.deepEqual(strategy.matrix.include.filter(lane => !lane['dotnet-sdk'])
    .flatMap(lane => [lane.first, lane.second]).filter(Boolean).sort(), ['angular', 'angular-vite', 'react', 'svelte', 'sveltekit', 'vue']);
  // D088.1: one lane builds the generated projects, which have no global.json, with the certified .NET 10 SDK alone
  // (eng/toolchain.mjs's dotnetSdk); the others with the repository's .NET 11 SDK (D059.17).
  const setup = steps.find(item => item.uses === './.github/actions/setup-sdk');
  assert.equal(setup.with['consumer-dotnet'], "${{ matrix.dotnet-sdk || '' }}");
  // The certified one, and a 1xx SDK at the runtime floor that doctor only calls compatible (#1454).
  assert.deepEqual(strategy.matrix.include.filter(lane => lane['dotnet-sdk'] && !lane['dotnet-sdk-certified']).map(lane => lane['dotnet-sdk']), [readToolchain().dotnetSdk]);
  // The starters admit Node 24 and 26 (D031.3): one lane builds them on Node 26, with the pinned pnpm and the npm 11
  // that Node 26 ships, which doctor supports beside the certified npm 12 (#1088).
  const node = steps.findIndex(item => item.uses?.startsWith('actions/setup-node@'));
  assert.equal(steps[node].if, 'matrix.node');
  assert.equal(steps[node].with['node-version'], '${{ matrix.node }}');
  assert.equal(steps[node + 1].if, 'matrix.node');
  assert.match(steps[node + 1].run, /npm install --global "pnpm@\$\(bun eng\/toolchain\.mjs pnpm\)"/);
  assert.doesNotMatch(steps[node + 1].run, /[\s"]npm@/);
  assert.match(steps[node + 1].run, /npm --version \| grep "\^11\\\."/);
  // That npm differs from the pinned npm that the starters declare in packageManager: the template check compares
  // packageManager with the pin, and doctor's package-manager result with the active npm.
  const templates = readFileSync(resolve(root, 'tests/templates/Test-Templates.sh'), 'utf8');
  assert.match(templates, /^npm_version="\$\(bun "\$repository_root\/eng\/toolchain\.mjs" npm\)"$/m);
  assert.match(templates, /\[\[ "\$manager" != npm \]\] \|\| declared_manager_version="\$npm_version"/);
  assert.match(templates, /"packageManager\\": \\"\$manager@\$declared_manager_version\\""/);
  assert.doesNotMatch(templates, /packageManager\\": \\"\$manager@\$expected_manager_version/);
  assert.match(templates, /WARN package-manager: npm \$expected_manager_version is supported/);
  const [step, second] = steps.filter(item => item.run === 'bun run verify:templates');
  assert.equal(step?.name, 'Verify generated ${{ matrix.first }} template applications');
  assert.equal(step?.env.RUNIC_TEMPLATE_FRAMEWORKS, '${{ matrix.first }}');
  assert.equal(step?.env.RUNIC_TEMPLATE_CREATOR, "${{ matrix.creator || '0' }}");
  // The vue step owns the --linux-gtk 4 variant; its GTK 4 smoke needs the runtime installed first.
  assert.equal(step?.env.RUNIC_TEMPLATE_DESKTOP_SMOKE, "${{ matrix.desktop-smoke || '0' }}");
  assert.equal(step?.env.RUNIC_TEMPLATE_DOTNET_SDK_MAJOR, "${{ matrix.dotnet-sdk && '10' || '11' }}");
  assert.equal(step?.env.RUNIC_TEMPLATE_DOTNET_SDK_CERTIFIED, "${{ matrix.dotnet-sdk-certified || 'true' }}");
  // Its commands run outside the repository, whose global.json that lane's SDK cannot satisfy.
  assert.match(templates, /^template_tmp="\$\(mktemp -d [^\n]*\n(?:#[^\n]*\n)*cd "\$template_tmp"$/m);
  // The second framework also runs after the first failed, without the creator and desktop smoke.
  assert.equal(second?.name, 'Verify generated ${{ matrix.second }} template applications');
  assert.deepEqual(second?.env, { RUNIC_TEMPLATE_FRAMEWORKS: '${{ matrix.second }}', RUNIC_TEMPLATE_CREATOR: '0', RUNIC_TEMPLATE_DESKTOP_SMOKE: '0' });
  assert.equal(steps.find(item => item.uses === './.github/actions/download-artifact')?.id, 'candidates');
  assert.equal(second.if, "${{ !cancelled() && steps.candidates.outcome == 'success' && matrix.second }}");
  const install = steps.findIndex(item => item.uses === './.github/actions/apt-install' && item.with.packages.split(' ').includes('libwebkitgtk-6.0-4'));
  assert.ok(install >= 0 && install < steps.indexOf(step));
  assert.ok(node >= 0 && node < steps.indexOf(step));
  assert.equal(steps[install].if, "matrix.desktop-smoke == '1'");
  const sandbox = steps.findIndex(item => item.run === 'eng/ci/permit-webkit-sandbox.sh');
  assert.ok(sandbox > install && sandbox < steps.indexOf(step));
  assert.equal(steps[sandbox].if, "matrix.desktop-smoke == '1'");
  // I-195: every lane requires the Chromium Content-Security-Policy check, so its browser installs first.
  assert.equal(workflow.jobs.templates.env?.RUNIC_TEMPLATE_BROWSER_CHECK, '1');
  const browser = steps.findIndex(item => item.uses === './.github/actions/install-browser');
  assert.ok(browser >= 0 && browser < steps.indexOf(step));
  assert.equal(steps[browser].if, undefined);
  // Each lane verifies only the variants of its framework, so the --linux-gtk 4 (gtk4 flag) variants must belong to
  // the smoke lane's framework, or their smoke would be skipped silently.
  const smokeFrameworks = strategy.matrix.include.filter(item => item['desktop-smoke'] === '1').map(item => item.first);
  const variants = [...readFileSync(resolve(root, 'tests/templates/Test-Templates.sh'), 'utf8')
    .matchAll(/^\s*"(\w+) (\w+) desktop (\w+)( tests)? gtk4"$/gm)];
  assert.ok(variants.length > 0, 'Test-Templates.sh has no --linux-gtk 4 variant.');
  for (const [, framework] of variants) assert.deepEqual(smokeFrameworks, [framework]);
});

test('native, template and webkit-cdp jobs share the WebKit sandbox permission script', () => {
  const users = Object.entries(workflow.jobs)
    .filter(([, job]) => job.steps?.some(item => item.run === 'eng/ci/permit-webkit-sandbox.sh'))
    .map(([id]) => id);
  assert.deepEqual(users.sort(), ['native', 'templates', 'webkit-cdp']);
  assert.ok(!readFileSync(resolve(root, '.github/workflows/ci.yml'), 'utf8').includes('apparmor_parser'));
});

// I-186/I-187: package managers on hosted runners go through the time-limited paths with mirror fallback and caches
// (eng/ci/README.md, "Ubuntu packages" and "Fedora packages"); an unbounded apt or dnf download has held jobs to their limit.
test('Linux packages install through the bounded, cached paths', () => {
  const files = execFileSync('git', ['ls-files', '-z', '.github'], { cwd: root, encoding: 'utf8' }).split('\0').filter(path => /\.ya?ml$/.test(path));
  for (const path of files) {
    const commands = readFileSync(resolve(root, path), 'utf8').split('\n').filter(line => !/^\s*#/.test(line)).join('\n');
    assert.doesNotMatch(commands, /\bapt-get\s+(update|install)|\bapt\s+install|--with-deps|\bdnf\s+(-\S+\s+)*install/, path);
  }
  // #1129: every install goes through the action, so its archives are cached; the orca job's WebKitGTK and Orca set
  // took over 10 minutes from an uncached, slow mirror.
  const direct = files.filter(path => path !== '.github/actions/apt-install/action.yml' && readFileSync(resolve(root, path), 'utf8')
    .split('\n').some(line => !/^\s*#/.test(line) && line.includes('eng/ci/apt-install.sh')));
  assert.deepEqual(direct, []);
  const orca = workflow.jobs['screen-readers'].steps.find(step => step.with?.packages?.split(' ').includes('orca'));
  assert.equal(orca?.uses, './.github/actions/apt-install');
  const browser = yaml('.github/actions/install-browser/action.yml').runs.steps;
  const apt = browser.find(step => step.uses === './.github/actions/apt-install');
  assert.deepEqual(apt?.with, { packages: '${{ steps.deps.outputs.packages }}', 'install-recommends': 'false' });
  const flatpak = workflow.jobs.packaging.steps.find(step => step.name === 'Install flatpak-builder');
  assert.equal(flatpak?.uses, './.github/actions/apt-install');
  // The real GNOME portal check reuses the dnf cache, and the step keeps its limit rather than growing it.
  const native = workflow.jobs.native.steps;
  const portal = native.findIndex(step => step.run?.includes('bash eng/ci/real-portal.sh'));
  assert.ok(portal >= 0);
  assert.match(native[portal].run, /-v \/var\/cache\/runic-dnf:\/var\/cache\/libdnf5 /);
  assert.equal(native[portal]['timeout-minutes'], 10);
  assert.equal(native[portal - 1].with?.path, '/var/cache/runic-dnf');
  assert.match(readFileSync(resolve(root, 'eng/ci/real-portal.sh'), 'utf8'), /retry\.sh" 1 "\$limit" "\$\{dnf\[@\]\}" install --downloadonly/);
});

// The repository's cache quota is shared: pull request entries evicted main's caches. Only main saves.
test('dependency caches restore everywhere and save only on main', () => {
  const files = execFileSync('git', ['ls-files', '-z', '.github'], { cwd: root, encoding: 'utf8' }).split('\0').filter(path => /\.ya?ml$/.test(path));
  const users = files.filter(path => /uses:\s*actions\/cache(\/\w+)?@/.test(readFileSync(resolve(root, path), 'utf8')));
  assert.deepEqual(users, ['.github/actions/dependency-cache/action.yml']);
  const [save, restore, saveNow] = yaml('.github/actions/dependency-cache/action.yml').runs.steps;
  assert.match(save.uses, /^actions\/cache@/);
  // A lookup (the native server's library jobs run only on a miss) never saves; a deferred save waits for save-now.
  assert.equal(save.if, "github.ref == 'refs/heads/main' && inputs.lookup-only != 'true' && inputs.defer-save != 'true' && inputs.save-now != 'true'");
  assert.match(restore.uses, /^actions\/cache\/restore@/);
  assert.equal(restore.if, "inputs.save-now != 'true' && (github.ref != 'refs/heads/main' || inputs.lookup-only == 'true' || inputs.defer-save == 'true')");
  // #1129: the Ubuntu package archives are saved as soon as they are installed, still only on main.
  assert.match(saveNow.uses, /^actions\/cache\/save@/);
  assert.equal(saveNow.if, "github.ref == 'refs/heads/main' && inputs.save-now == 'true'");
  assert.equal(new Set([save, restore, saveNow].map(step => step.uses.split('@')[1])).size, 1);
  const shared = { path: '${{ inputs.path }}', key: '${{ inputs.key }}', 'restore-keys': '${{ inputs.restore-keys }}',
    enableCrossOsArchive: '${{ inputs.enable-cross-os-archive }}' };
  assert.deepEqual(save.with, shared);
  assert.deepEqual(restore.with, { ...shared, 'lookup-only': '${{ inputs.lookup-only }}' });
  assert.deepEqual(saveNow.with, { path: '${{ inputs.path }}', key: '${{ inputs.key }}', enableCrossOsArchive: '${{ inputs.enable-cross-os-archive }}' });
  const steps = yaml('.github/actions/apt-install/action.yml').runs.steps;
  const apt = steps.filter(step => step.uses === './.github/actions/dependency-cache');
  assert.deepEqual(apt.map(step => [step.with['defer-save'], step.with['save-now']]), [['true', undefined], [undefined, 'true']]);
  assert.equal(apt[0].with.key, apt[1].with.key);
  // #1131: the key ends with the resolved archive versions, resolved after apt-get update and before the restore, so
  // a new package version gets its own entry; the same image's entry, then any image's, restores the unchanged archives.
  const prefix = '${{ steps.apt.outputs.prefix }}', image = '${{ steps.apt.outputs.image }}';
  assert.equal(apt[0].with.key, `${prefix}${image}-\${{ steps.resolve.outputs.versions || 'unresolved' }}`);
  assert.equal(apt[0].with['restore-keys'], `${prefix}${image}-\n${prefix}\n`);
  const order = ['resolve', 'cache', 'install'].map(id => steps.findIndex(step => step.id === id));
  assert.deepEqual(order, [...order].sort((a, b) => a - b));
  assert.ok(order[0] > 0);
  assert.match(steps[order[0]].run, /eng\/ci\/apt-install\.sh --resolve \$\{options\[@\]\+"\$\{options\[@\]\}"\} \$PACKAGES\)\n/);
  assert.equal(steps[order[2]].env.APT_UPDATED, "${{ steps.resolve.outputs.versions != '' }}");
  // Saved right after the install, not after an exact hit, an install with nothing to save or unresolved versions.
  assert.equal(steps.indexOf(apt[1]), order[2] + 1);
  assert.equal(apt[1].if, "steps.cache.outputs.cache-hit != 'true' && steps.install.outputs.archives != '0' && steps.resolve.outputs.versions != ''");
  // Superseded archives stay out of an entry.
  assert.match(readFileSync(resolve(root, 'eng/ci/apt-install.sh'), 'utf8'), /\nif \[ -n "\$\{APT_ARCHIVES:-\}" \]; then "\$\{apt\[@\]\}" autoclean; fi\n/);
});

test('remote actions are pinned to a commit with their release tag', () => {
  const files = execFileSync('git', ['ls-files', '-z', '.github', 'eng/ci/fixtures'], { cwd: root, encoding: 'utf8' })
    .split('\0').filter(path => /\.ya?ml$/.test(path));
  const references = files.flatMap(path => [...readFileSync(resolve(root, path), 'utf8')
    .matchAll(/^\s*(?:-\s*)?uses:\s*(\S+)(.*)$/gm)].map(match => ({ path, action: match[1], comment: match[2].trim() })))
    .filter(item => !item.action.startsWith('./'));
  assert.ok(references.length > 0);
  for (const item of references)
    assert.match(`${item.action} ${item.comment}`, /^[\w.-]+\/[\w./-]+@[0-9a-f]{40} # v\d+\.\d+\.\d+$/, `${item.path}: ${item.action}`);
});

test('an upload that only keeps diagnostics cannot fail a job, one a later job downloads still does', () => {
  // sdk#779's queue run failed only because an upload of passing tests' diagnostics met ETIMEDOUT.
  const files = execFileSync('git', ['ls-files', '-z', '.github'], { cwd: root, encoding: 'utf8' }).split('\0')
    .filter(path => /\.ya?ml$/.test(path));
  const steps = files.flatMap(path => {
    const document = yaml(path);
    return [...Object.values(document.jobs ?? {}).flatMap(job => job.steps ?? []), ...(document.runs?.steps ?? [])]
      .map(step => ({ path, step }));
  });
  // CI's jobs download through .github/actions/download-artifact, which retries once.
  const downloaded = steps.filter(({ step }) => step.uses?.startsWith('actions/download-artifact@') || step.uses === './.github/actions/download-artifact')
    // The release downloads CI's packages by artifact id; CI's own jobs download them by name.
    .map(({ step }) => step.with?.name ?? step.with?.pattern).filter(Boolean);
  const consumed = name => downloaded.some(wanted =>
    new RegExp(`^${wanted.replace(/[.+?^${}()|[\]\\]/g, '\\$&').replace(/\*/g, '.*')}$`).test(name)
    || wanted.replace(/\$\{\{[^}]*\}\}/g, '') === name.replace(/\$\{\{[^}]*\}\}/g, ''));
  const uploads = steps.filter(({ step }) => step.uses?.startsWith('actions/upload-artifact@'));
  assert.ok(uploads.length > 10);
  for (const { path, step } of uploads) {
    // The CI pass marker is read through the API (the plan job) and only lets a later run skip work.
    const kept = consumed(step.with.name) && !step.with.name.startsWith('ci-passed-');
    assert.equal(step['continue-on-error'], kept ? undefined : true, `${path}: ${step.with.name}`);
  }
  for (const name of ['sdk-build-${{ github.run_id }}', 'runic-sdk-${{ github.run_id }}', 'runic-server-${{ matrix.rid }}',
    'runic-desktop-native-server-package-${{ github.run_id }}', 'release-candidate-${{ github.run_id }}'])
    assert.ok(uploads.some(({ step }) => step.with.name === name && step['continue-on-error'] === undefined), name);
});

test('CI tries an artifact download and a .NET SDK install twice', () => {
  // The artifact service and dotnet-install fail a job now and then (B5, eng/ci/README.md "Flakes"). The release
  // workflow downloads the published run's packages once, by artifact id, and is left as it is. The feed exit's token
  // job runs no local action, so it retries its download inline (checked below).
  const files = execFileSync('git', ['ls-files', '-z', '.github'], { cwd: root, encoding: 'utf8' }).split('\0')
    .filter(path => /\.ya?ml$/.test(path) && !['.github/workflows/publish-preview.yml', '.github/workflows/train-feed-exit.yml',
      '.github/actions/download-artifact/action.yml'].includes(path));
  const feedExit = yaml('.github/workflows/train-feed-exit.yml').jobs.open.steps.filter(step => step.uses?.startsWith('actions/download-artifact@'));
  assert.deepEqual(feedExit.map(step => [step.if, step['continue-on-error']]), [
    [undefined, true], ["steps.download.outcome == 'failure'", undefined]]);
  assert.deepEqual(feedExit[0].with, feedExit[1].with);
  for (const path of files) {
    const document = yaml(path);
    const steps = [...Object.values(document.jobs ?? {}).flatMap(job => job.steps ?? []), ...(document.runs?.steps ?? [])];
    assert.deepEqual(steps.filter(step => step.uses?.startsWith('actions/download-artifact@')).map(step => step.with), [], path);
  }
  const download = yaml('.github/actions/download-artifact/action.yml').runs.steps;
  assert.deepEqual(download.map(step => [step.uses?.replace(/@.*/, ''), step.if, step['continue-on-error']]), [
    ['actions/download-artifact', undefined, true],
    [undefined, "steps.first.outcome == 'failure'", undefined],
    ['actions/download-artifact', "steps.first.outcome == 'failure'", undefined],
  ]);
  const setup = yaml('.github/actions/setup-sdk/action.yml').runs.steps;
  const installs = setup.filter(step => step.uses?.startsWith('actions/setup-dotnet@'));
  assert.equal(installs.length, 4);
  // The pinned SDK with the certified .NET 10 SDK beside it (D088.1), then the consumer SDK alone (consumer-dotnet).
  assert.deepEqual(installs.map(step => step.with['dotnet-version']),
    [readToolchain().dotnetSdk, readToolchain().dotnetSdk, '${{ inputs.consumer-dotnet }}', '${{ inputs.consumer-dotnet }}']);
  for (const [first, second] of [installs.slice(0, 2), installs.slice(2)]) {
    assert.equal(first['continue-on-error'], true, first.id);
    assert.equal(second.if, `steps.${first.id}.outcome == 'failure'`);
    assert.deepEqual([second.env, second.with], [first.env, first.with]);
  }
});

test('a recorded retry is opt-in, never for security probes or budget checks, and every job that can retry reports it', () => {
  // B1 of D077.25 (eng/ci/README.md, "Recorded retries").
  const source = readFileSync(resolve(root, 'tests/support/RecordedRetry.cs'), 'utf8');
  const excluded = new RegExp(/GeneratedRegex\("([^"]+)"/.exec(source)[1]);
  const projects = readdirSync(resolve(root, 'tests/dotnet')).filter(name =>
    readFileSync(resolve(root, 'tests/dotnet', name, `${name}.csproj`), 'utf8').includes('<RunicFlakyTests>true</RunicFlakyTests>'));
  assert.ok(projects.length >= 1);
  const files = execFileSync('git', ['ls-files', '-z', '*.cs'], { cwd: root, encoding: 'utf8' }).split('\0')
    .filter(path => path && path !== 'tests/support/RecordedRetry.cs' && /RecordedRetry\(/.test(readFileSync(resolve(root, path), 'utf8')));
  assert.ok(files.length >= 1);
  for (const path of files) {
    assert.ok(projects.some(project => path.startsWith(`tests/dotnet/${project}/`)), `${path}: its project sets RunicFlakyTests`);
    const lines = readFileSync(resolve(root, path), 'utf8').split('\n');
    lines.forEach((line, index) => {
      if (!/RecordedRetry\(/.test(line)) return;
      assert.doesNotMatch(line, /assembly:/, `${path}:${index + 1}: by class or method, not assembly`);
      assert.match(line, /RecordedRetry\(RetryReason\.(Gui|Speech|BrowserConnect|RealClock)\)/, `${path}:${index + 1}`);
      // The class or method it marks, and the categories on the same line.
      const target = lines.slice(index).map(next => /\b(?:class|Task|void)\s+(\w+)/.exec(next)?.[1]).find(Boolean);
      assert.doesNotMatch(target, excluded, `${path}:${index + 1}: ${target} is a security probe or budget check`);
      for (const category of line.matchAll(/Category\("([^"]+)"\)/g)) assert.doesNotMatch(category[1], excluded, `${path}:${index + 1}`);
    });
  }
  // Jobs that run one of these projects name the record before their tests and report it last, also after a failure.
  const runs = new RegExp(`${projects.map(name => name.replace(/\./g, '\\.')).join('|')}|test-managed\\.mjs`);
  const retrying = Object.entries(workflow.jobs).filter(([, job]) => job.steps?.some(step => runs.test(step.run ?? '')));
  assert.deepEqual(retrying.map(([id]) => id).sort(), ['managed', 'native', 'screen-readers', 'wpf']);
  for (const [id, job] of retrying) {
    const start = job.steps.findIndex(step => step.uses === './.github/actions/flaky-tests' && step.with.mode === 'start');
    const first = job.steps.findIndex(step => runs.test(step.run ?? ''));
    assert.ok(start >= 0 && start < first, `${id}: names the record before its first test step`);
    const report = job.steps.at(-1);
    assert.deepEqual([report.uses, report.if, report.with], ['./.github/actions/flaky-tests', 'always()', { mode: 'report', leg: job.steps[start].with.leg }], id);
  }
});

test('quarantined tests run without failing their job, and a release waits while any is quarantined', () => {
  // B2 of D077.25 (eng/ci/README.md, "Quarantine").
  const steps = yaml('.github/actions/flaky-tests/action.yml').runs.steps;
  const start = steps.find(step => step.if === "inputs.mode == 'start'");
  assert.match(start.run, /RUNIC_QUARANTINE=\$GITHUB_WORKSPACE\/eng\/ci\/flakes\.json/);
  const run = steps.findIndex(step => step.run?.includes('eng/ci/quarantine.mjs run'));
  const report = steps.findIndex(step => step.run?.includes('eng/ci/retried-tests.mjs report'));
  assert.ok(run >= 0 && run < report, 'the quarantined tests run before the report');
  assert.deepEqual([steps[run].if, steps[run]['continue-on-error']], ["inputs.mode == 'report' && !cancelled()", true]);
  const preflight = yaml('.github/workflows/publish-preview.yml').jobs.preflight;
  const gate = preflight.steps.findIndex(step => step.run === 'node eng/ci/quarantine.mjs gate');
  assert.ok(gate > 0 && gate < preflight.steps.findIndex(step => step.id === 'ci'), 'before the release finds its CI run');
});

test('package checks without a lockfile resolve third-party npm packages published at least a day ago', () => {
  // D038: sdk#772's queue run met devframe@1.3.0, published 3 s after its install started.
  const scripts = execFileSync('git', ['ls-files', '-z', '*.mjs'], { cwd: root, encoding: 'utf8' }).split('\0')
    .filter(path => path && !path.startsWith('native/') && path !== 'eng/ci/contracts.test.mjs');
  const unlocked = scripts.filter(path => readFileSync(resolve(root, path), 'utf8').includes('"--package-lock=false"'));
  assert.deepEqual(unlocked.sort(), ['eng/verify-packages.mjs', 'packages/web/vite-plugin-runic/consumer/package-consumer.test.mjs',
    'tests/fixtures/application/operations-consumer/package-smoke.mjs', 'tests/web/angular-package-consumer/test-package-consumer.mjs',
    'tests/web/svelte-package-consumers/package-consumers.mjs']);
  for (const path of unlocked) {
    const text = readFileSync(resolve(root, path), 'utf8');
    const installs = text.split('"--package-lock=false"').length - 1;
    assert.equal(text.split('...npmReleaseAgeArguments()').length - 1, installs, path);
  }
  const now = Date.parse('2026-10-31T12:00:00Z');
  assert.deepEqual(npmReleaseAgeArguments(now), ['--before=2026-10-30T12:00:00.000Z', '--min-release-age-exclude=@runic-artifex/*']);
});

// W240-005: the WPF hosts run in a Windows desktop session, then their packed consumer.
test('the WPF lane runs the STA tests and the packed consumer on Windows', () => {
  const job = workflow.jobs.wpf;
  assert.equal(job['runs-on'], '${{ matrix.os }}');
  assert.deepEqual(wpfLegs.map(({ os, rid }) => ({ os, rid })), [{ os: 'windows-2025', rid: 'win-x64' }, { os: 'windows-11-arm', rid: 'win-arm64' }]);
  assert.equal(job['timeout-minutes'], 30);
  // win-arm64 runs the WPF hosts; the architecture-independent generator and packed-consumer steps run on win-x64.
  const hosts = ['dotnet run --project tests/dotnet/Runic.Navigation.Wpf.Tests -c Release',
    'dotnet run --project tests/dotnet/Runic.Application.Views.Wpf.Windows.Tests -c Release'];
  for (const step of job.steps.filter(step => step.run))
    assert.equal(step.if, hosts.includes(step.run) || step.run.includes('HybridNotes.WindowsSmoke') || step.run.includes('source-state.mjs check')
      || step.run === 'eng/ci/windows-dismiss-oobe.ps1'
      ? undefined : "matrix.rid == 'win-x64'", step.name);
  const runs = job.steps.map(step => step.run).filter(Boolean);
  const tests = runs.indexOf('dotnet run --project tests/dotnet/Runic.Navigation.Wpf.Tests -c Release');
  const consumer = runs.indexOf('bun tests/fixtures/navigation/wpf-consumer/package-smoke.mjs');
  assert.ok(tests >= 0 && consumer > tests, runs.join('\n'));
  assert.ok(job.steps.some(step => step.uses === './.github/actions/download-artifact' && step.with?.path === 'artifacts/packages'));
});

// #269 and #270 were reported on Windows: the generator's framework tests and the
// packed WPF Bridge consumer run there as well as on Linux.
test('the WPF lane runs the Bridge generator framework checks on Windows', () => {
  const runs = workflow.jobs.wpf.steps.map(step => step.run).filter(Boolean);
  assert.ok(runs.some(run => run.includes('--treenode-filter "/*/*/CodegenDiagnosticsTests/*Framework*"')), runs.join('\n'));
  assert.ok(runs.some(run => run.includes('--treenode-filter "/*/*/BridgeAttributeNamesTests/*"')), runs.join('\n'));
  assert.ok(runs.includes('bun tests/fixtures/application/wpf-bridge-consumer/package-smoke.mjs'), runs.join('\n'));
});

// The merge queue (eng/ci/README.md, "Merge queue"): `verify` is the ruleset's required check, so it
// must report on merge_group runs, and queue entries must not cancel each other or pull request runs.
test('merge queue entries run CI in their own concurrency groups and report verify', () => {
  assert.deepEqual(workflow.on.merge_group, { types: ['checks_requested'] });
  // Evaluate the concurrency expressions; GitHub's ==, && and || behave like JavaScript's here.
  const evaluate = (expression, github) => expression.replace(/\$\{\{(.*?)\}\}/g, (_, body) =>
    String(Function('github', `return (${body.replaceAll('==', '===')});`)(github)));
  const run = (event_name, ref, run_id) => ({ workflow: 'SDK CI', event_name, ref, run_id });
  const runs = [run('merge_group', 'refs/heads/gh-readonly-queue/main/pr-7-aaaa', 1),
    run('merge_group', 'refs/heads/gh-readonly-queue/main/pr-8-bbbb', 2), run('pull_request', 'refs/pull/7/merge', 3),
    run('push', 'refs/heads/main', 4), run('schedule', 'refs/heads/main', 5)];
  const groups = runs.map(github => evaluate(workflow.concurrency.group, github));
  assert.equal(new Set(groups).size, runs.length, groups.join('\n'));
  assert.equal(groups[0], 'sdk-ci-SDK CI-refs/heads/gh-readonly-queue/main/pr-7-aaaa');
  assert.deepEqual(runs.map(github => evaluate(workflow.concurrency['cancel-in-progress'], github)),
    ['false', 'false', 'true', 'false', 'false']);
  // No job or step is limited to other events, so a queue entry runs the same jobs and verify reports. Only
  // verify's marker of a passed pull request run, after its gate, is pull_request-only ("Merge queue", Reuse).
  const gate = workflow.jobs.verify.steps.findIndex(step => step.run === 'bun eng/ci/gate.mjs');
  const markers = workflow.jobs.verify.steps.slice(gate + 1);
  assert.deepEqual(markers.map(step => step.name), ['Mark the tested base and tree as passed', 'Upload the passed marker']);
  for (const [name, job] of Object.entries(workflow.jobs)) {
    assert.doesNotMatch(String(job.if ?? ''), /event_name|github\.ref/, name);
    for (const step of job.steps ?? []) if (!markers.includes(step))
      assert.doesNotMatch(String(step.if ?? ''), /event_name|github\.ref/, `${name}: ${step.name}`);
  }
  assert.equal(workflow.jobs.verify.name, 'verify');
  assert.equal(workflow.jobs.verify.if, 'always()');
});

// Git Bash reports a crashed Windows process as 127, the code for a missing command; the wrapper reports the NTSTATUS.
test('the Windows native wrapper reports the exit code Windows gave and what Git Bash shows for it', () => {
  assert.deepEqual(describeExitCode(0), { crashed: false, text: 'exit code 0' });
  assert.deepEqual(describeExitCode(2), { crashed: false, text: 'exit code 2' });
  for (const code of [-1073740791, 3221226505]) {
    const { crashed, text } = describeExitCode(code);
    assert.ok(crashed);
    assert.match(text, /^exit code 0xC0000409 \(3221226505\): STATUS_STACK_BUFFER_OVERRUN.*; Git Bash reports 127$/);
  }
  assert.match(describeExitCode(0xc0000005).text, /STATUS_ACCESS_VIOLATION; Git Bash reports 139$/);
  assert.match(describeExitCode(0xc0001234).text, /unknown.*; Git Bash reports 127$/);
  const step = workflow.jobs.native.steps.find(step => step.name === 'Verify Windows message boxes with JIT and NativeAOT');
  assert.equal(step.run.match(/node eng\/ci\/windows-native-run\.mjs /g)?.length, 2);
});

// E1: the train App's key reaches one job only, through the train environment (which admits main only), from a
// workflow that a pull request cannot start; that job runs no repository code.
const TRAIN_TOKEN_JOBS = ['train-feed-exit.yml#open'];
const APP_TOKEN_PIN = 'actions/create-github-app-token@f418cff399f7aef4c2f0ad47e25ca7a6abbdd6fc';
test('only the feed exit\'s open job uses the train environment and the train App\'s key', () => {
  const files = readdirSync(resolve(root, '.github/workflows')).filter(name => /\.ya?ml$/.test(name)).sort();
  const users = [];
  for (const file of files) {
    const text = readFileSync(resolve(root, '.github/workflows', file), 'utf8');
    const parsed = Bun.YAML.parse(text);
    for (const [name, job] of Object.entries(parsed.jobs ?? {})) {
      const environment = typeof job.environment === 'object' ? job.environment?.name : job.environment;
      const named = JSON.stringify(job);
      if (environment === 'train' || /TRAIN_APP_PRIVATE_KEY|create-github-app-token/.test(named)) users.push(`${file}#${name}`);
      if (/TRAIN_APP_PRIVATE_KEY|create-github-app-token/.test(named)) assert.equal(environment, 'train', `${file}#${name} mints the train App's token outside the train environment`);
    }
    if (users.some(user => user.startsWith(`${file}#`))) {
      const triggers = Object.keys(parsed.on ?? parsed[true] ?? {});
      for (const trigger of ['pull_request', 'pull_request_target', 'workflow_run', 'repository_dispatch', 'issue_comment', 'push', 'schedule'])
        assert.ok(!triggers.includes(trigger), `${file} names the train environment and runs on ${trigger}`);
    }
  }
  assert.deepEqual(users, TRAIN_TOKEN_JOBS);
  for (const user of users) {
    const [file, name] = user.split('#');
    const steps = yaml(`.github/workflows/${file}`).jobs[name].steps;
    const tokens = steps.filter(step => step.uses?.startsWith('actions/create-github-app-token@'));
    assert.equal(tokens.length, 1, user);
    assert.equal(tokens[0].uses, APP_TOKEN_PIN);
    assert.equal(tokens[0].with.owner, 'Runic-Artifex');
    assert.equal(tokens[0].with.repositories, 'runic-sdk');
    assert.equal(tokens[0].with['private-key'], '${{ secrets.TRAIN_APP_PRIVATE_KEY }}');
  }
  const pinned = readFileSync(resolve(root, '.github/workflows/train-feed-exit.yml'), 'utf8');
  assert.match(pinned, new RegExp(`uses: ${APP_TOKEN_PIN} # v3\\.4\\.0\\n`));
});

test('the feed exit computes without a token and pushes only a checked patch with git, gh and jq', () => {
  const text = readFileSync(resolve(root, '.github/workflows/train-feed-exit.yml'), 'utf8');
  const exitWorkflow = yaml('.github/workflows/train-feed-exit.yml');
  const { exit, open } = exitWorkflow.jobs;
  assert.deepEqual(Object.keys(exitWorkflow.on), ['workflow_dispatch']);
  assert.equal(exitWorkflow.on.workflow_dispatch.inputs['dry-run'].default, true);
  assert.deepEqual(exitWorkflow.permissions, { contents: 'read' });
  // exit: repository code, no environment, no secret, read-only.
  assert.equal(exit.environment, undefined);
  assert.doesNotMatch(JSON.stringify(exit), /secrets\./);
  assert.deepEqual(exit.permissions, { contents: 'read', actions: 'read' });
  assert.match(exit.if, /github\.ref == 'refs\/heads\/main'/);
  assert.ok(exit.steps.filter(step => step.uses?.startsWith('actions/checkout@')).every(step => step.with['persist-credentials'] === false));
  const tree = exit.steps.find(step => step.id === 'tree').run;
  assert.match(tree, /if \[ "\$DRY_RUN" != true \]; then\n\s+echo "::error title=Feed exit::from is for dry runs only/);
  assert.ok(exit.steps.some(step => /bun eng\/ci\/train-feed\.mjs exit --wait/.test(step.run ?? '')));
  assert.ok(exit.steps.some(step => /bun eng\/ci\/train-feed\.mjs exit-report/.test(step.run ?? '')));
  assert.ok(exit.steps.some(step => /python3 eng\/ci\/runner-wait\.py --cap-only --macos-jobs "\$jobs" --wait-minutes 60/.test(step.run ?? '')));
  // open: only the token action, checkout and download; its shell runs no repository script or package manager.
  assert.match(open.if, /needs\.exit\.outputs\.exit == 'true'/);
  assert.match(open.if, /github\.ref == 'refs\/heads\/main'/);
  assert.match(open.if, /vars\.TRAIN_HANDOFF != 'off'/);
  assert.deepEqual(open.permissions, { contents: 'read' });
  for (const step of open.steps) {
    if (step.uses) assert.match(step.uses, /^actions\/(create-github-app-token|checkout|download-artifact)@[0-9a-f]{40}$/, step.uses);
    if (step.uses?.startsWith('actions/checkout@')) assert.equal(step.with['persist-credentials'], false);
    if (step.run) assert.doesNotMatch(step.run, /\b(bun|bunx|node|npm|npx|pnpm|dotnet|python3?|make)\b|eng\/|\.\/|\bsource\b/, step.name);
  }
  assert.ok(open.steps.some(step => /--force-with-lease=/.test(step.run ?? '')));
  assert.doesNotMatch(JSON.stringify(open), /x-access-token@|extraheader/);
  // One allowlist: defined once for the workflow, read by both jobs.
  assert.equal(text.match(/FEED_EXIT_PATHS:/g).length, 1);
  assert.ok(exitWorkflow.env.FEED_EXIT_PATHS);
  for (const job of [exit, open]) {
    assert.equal(job.env?.FEED_EXIT_PATHS, undefined);
    const checks = job.steps.filter(step => (step.run ?? '').includes('grep -Ev -e "$FEED_EXIT_PATHS"'));
    assert.equal(checks.length, 1);
    assert.match(checks[0].run, /grep -E '\^\\\.github\/'/);
  }
  const allowed = new RegExp(exitWorkflow.env.FEED_EXIT_PATHS);
  for (const path of ['Directory.Packages.props', 'src/Runic.Application/packages.lock.json', 'packages.lock.json',
    'tests/dotnet/X/packages.linux-x64.lock.json', 'tests/fixtures/nix/completions/App/App.csproj', 'tests/fixtures/nix/completions/App/packages.lock.json'])
    assert.ok(allowed.test(path), path);
  for (const path of ['eng/ci/train-feed.mjs', 'src/Directory.Packages.props', 'NuGet.config', 'package.json', 'bun.lock', 'packages.lock.json.orig',
    'tests/fixtures/nix/completions/App/Program.cs', 'src/a/packages/x.lock.json'])
    assert.ok(!allowed.test(path), path);
  // Dispatch inputs reach shell only through env.
  for (const job of [exit, open])
    for (const step of job.steps) assert.doesNotMatch(step.run ?? '', /\$\{\{/, `${step.name ?? step.uses}: an expression inside run`);
});
