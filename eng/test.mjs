// Focused local checks. GitHub CI owns the complete cross-platform workflow.
import { existsSync, readFileSync, readdirSync, statSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { root, run, configuration, workspace, viewsRuntime, engineeringTestDirectories } from './run.mjs';
import { managedGroups, managedTests, applicationFixtureCommands, testReportArguments } from './ci/plan.mjs';
export function selection(scope) {
  // The application group also builds and runs the fixtures outside RunicArtifexSdk.Core.slnx, as CI does.
  if (managedGroups.includes(scope)) return {kind: 'managed', paths: managedTests().filter(p => p.group === scope).map(p => p.path),
    frameworks: Object.fromEntries(managedTests().filter(p => p.group === scope).map(p => [p.path, p.frameworks])),
    commands: scope === 'application' ? applicationFixtureCommands(configuration) : []};
  if (scope === 'engineering') return {kind: 'bun', paths: engineeringTestDirectories.flatMap(dir =>
    readdirSync(resolve(root, dir)).filter(name => name.endsWith('.test.mjs')).map(name => `./${dir}/${name}`))};
  if (scope?.startsWith('web/')) {
    const item = workspace.npm.find(p => p.path === `packages/${scope}`);
    if (item && JSON.parse(readFileSync(resolve(root, item.path, 'package.json'))).scripts?.test)
      return {kind: 'web', paths: [item.path]};
  }
  // Every .NET suite is an executable (TUnit generates or hosts its entry point).
  if (scope?.endsWith('.csproj')) {
    const path = resolve(root, scope);
    if (!/<OutputType>Exe<\/OutputType>/.test(readFileSync(path, 'utf8'))) throw new Error(`${scope} is not a test executable.`);
    return {kind: 'managed', paths: [path]};
  }
  if (/\.test\.[cm]?[jt]s$/.test(scope ?? '')) {
    readFileSync(resolve(root, scope));
    return {kind: 'bun', paths: [resolve(root, scope)]};
  }
  throw new Error(`Unknown test scope: ${scope}. Use --list.`);
}
function viewsRuntimeStale() {
  const built = resolve(root, 'packages/web/views/dist/index.js');
  if (!existsSync(built)) return true;
  const sources = resolve(root, 'packages/web/views/src');
  const builtAt = statSync(built).mtimeMs;
  return readdirSync(sources).some(name => statSync(resolve(sources, name)).mtimeMs > builtAt);
}
function main() {
  const [scope, ...extra] = process.argv.slice(2);
  if (!scope || scope === '--list' || scope === '--help') {
    console.log(`Choose a focused check (no tests have run):\n  bun run test <scope>\n\nManaged: ${managedGroups.join(', ')}\nEngineering: engineering or eng/release/contracts.test.mjs\nWeb: ${workspace.npm.filter(p => JSON.parse(readFileSync(resolve(root, p.path, 'package.json'))).scripts?.test).map(p => p.path.replace('packages/', '')).join(', ')}\nSingle .NET suite: tests/dotnet/<name>/<name>.csproj\nFull workflow (optional locally): bun run ci`);
    return;
  }
  const selected = selection(scope);
  process.env.NUGET_PACKAGES ??= resolve(root, '.cache/nuget');
  if (selected.kind === 'bun') run('bun', ['test', '--timeout', '180000', ...selected.paths, ...extra]);
  else if (selected.kind === 'web') {
    run('bun', ['eng/run.mjs', 'build-web']);
    run('bun', ['run', 'test', ...extra], resolve(root, selected.paths[0]));
  } else {
    // Generated-client checks import the built Views runtime package. A build older than its sources would run them
    // against another runtime than the checkout's, so it is rebuilt.
    if (viewsRuntimeStale()) viewsRuntime();
    for (const path of selected.paths) {
      // A suite that also runs on net11.0 (eng/ci/plan.mjs, net11TestFrameworks) runs once per framework.
      const frameworks = selected.frameworks?.[path] ?? [];
      for (const framework of frameworks.length ? frameworks : [null]) {
        const other = framework && framework !== frameworks[0] ? framework : null;
        const args = [...testReportArguments(path, extra, undefined, undefined, other), ...extra];
        run('dotnet', ['run', '--project', path, '-c', configuration, ...(framework ? ['--framework', framework] : []), ...(args.length ? ['--', ...args] : [])]);
      }
    }
    for (const [command, args] of selected.commands ?? []) run(command, args);
  }
}
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main();
