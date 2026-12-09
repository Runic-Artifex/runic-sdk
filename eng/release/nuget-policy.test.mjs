import { test, expect } from 'bun:test';
import { readFileSync } from 'node:fs';
import { checkNugetPush, globMatches, nugetOwnership, nugetPolicy, publishMissing } from './nuget-policy.mjs';
const workspace = JSON.parse(readFileSync(new URL('../workspace.json', import.meta.url), 'utf8'));
// Keyless nuget.org lookups answered from fixtures, so no test reaches nuget.org.
const search = 'https://azuresearch-usnc.nuget.org/query';
const fixtures = {
  'runicartifex.desktop': {owners: ['runic-artifex']},
  'runicartifex.platform.foreign': {owners: ['someone-else']},
  'runicartifex.unlisted': {unlisted: true},
};
const requests = [];
async function nugetFixture(url) {
  requests.push(url);
  const {pathname, searchParams} = new URL(url);
  if (url === 'https://api.nuget.org/v3/index.json')
    return Response.json({resources: [{'@id': search, '@type': 'SearchQueryService/3.5.0'}]});
  if (url.startsWith(`${search}?`)) {
    const id = searchParams.get('q').replace('packageid:', ''), fixture = fixtures[id.toLowerCase()];
    return Response.json({data: fixture && !fixture.unlisted ? [{id, owners: fixture.owners}] : []});
  }
  const flat = pathname.match(/^\/v3-flatcontainer\/([^/]+)\/index\.json$/);
  if (flat) return fixtures[flat[1]] ? Response.json({versions: ['0.7.0-preview.7']}) : new Response('', {status: 404});
  throw new Error(`Unexpected request ${url}`);
}
const ownership = id => nugetOwnership(id, {fetchImpl: nugetFixture});
test('nuget.org ownership lookups need no key and tell new IDs from published ones', async () => {
  expect(await ownership('RunicArtifex.Desktop')).toEqual({exists: true, owners: ['runic-artifex']});
  expect(await ownership('RunicArtifex.Unlisted')).toEqual({exists: true, owners: undefined});
  expect(await ownership('RunicArtifex.New')).toEqual({exists: false});
  expect(requests.every(url => new URL(url).hostname.endsWith('nuget.org'))).toBe(true);
  await expect(nugetOwnership('RunicArtifex.Desktop', {maxAttempts: 1, fetchImpl: async () => new Response('', {status: 500})})).rejects.toThrow('NuGet lookup failed: 500');
});
test('package globs follow nuget.org: * matches any run, case-insensitively', () => {
  expect(globMatches('*', 'RunicArtifex.Tool')).toBe(true);
  expect(globMatches('RunicArtifex.*', 'runicartifex.application.views')).toBe(true);
  expect(globMatches('RunicArtifex.Tool*', 'RunicArtifex.Tool')).toBe(true);
  expect(globMatches('RunicArtifex.*', 'Runic')).toBe(false);
  expect(globMatches('RunicArtifex.*', 'RaxXApplication')).toBe(false);
  expect(globMatches('RunicArtifex.Application', 'RunicArtifex.Application.Views')).toBe(false);
});
test('an ID outside the policy fails the check by name with the remedy; a covered published ID passes', async () => {
  const policy = {owner: 'runic-artifex', packageGlobs: ['RunicArtifex.Desktop', 'RunicArtifex.Navigation'], pushNewPackages: true};
  await checkNugetPush(['RunicArtifex.Desktop'], {policy, ownership, log: () => {}});
  const failure = checkNugetPush(['RunicArtifex.Desktop', 'RunicArtifex.New', 'RunicArtifex.Tool'], {policy, ownership, log: () => {}});
  await expect(failure).rejects.toThrow('- RunicArtifex.New matches none of the policy\'s package globs (RunicArtifex.Desktop, RunicArtifex.Navigation).\n- RunicArtifex.Tool matches none');
  await expect(failure).rejects.toThrow('nothing was published');
  await expect(failure).rejects.toThrow('eng/release/nuget-policy.json');
  await expect(failure).rejects.not.toThrow('- RunicArtifex.Desktop');
});
test('a covered new ID passes with a notice unless the policy may only push new versions', async () => {
  const messages = [], policy = {owner: 'runic-artifex', packageGlobs: ['RunicArtifex.*'], pushNewPackages: true};
  await checkNugetPush(['RunicArtifex.Desktop', 'RunicArtifex.New', 'RunicArtifex.Unlisted'], {policy, ownership, log: message => messages.push(message)});
  expect(messages).toEqual([
    '::notice::RunicArtifex.New is a new nuget.org package ID; the mirrored policy of runic-artifex covers it (glob RunicArtifex.*).',
    '::warning::RunicArtifex.Unlisted has no listed version on nuget.org, so its owners could not be checked.',
  ]);
  await expect(checkNugetPush(['RunicArtifex.New'], {policy: {...policy, pushNewPackages: false}, ownership, log: () => {}}))
    .rejects.toThrow('RunicArtifex.New is a new nuget.org package ID, but the policy may only push new versions');
});
test('an existing ID that runic-artifex does not own fails the check', async () => {
  // An ID that the mirrored policy's globs cover (RunicArtifex.Platform*), so only its owner fails it.
  await expect(checkNugetPush(['RunicArtifex.Platform.Foreign'], {ownership, log: () => {}}))
    .rejects.toThrow('RunicArtifex.Platform.Foreign is owned on nuget.org by someone-else, not by runic-artifex');
});
test('the NuGet check covers only unpublished packages, runs in the dry run, and precedes every push', async () => {
  const packages = [
    {registry: 'npm', name: '@runic-artifex/views'},
    {registry: 'nuget', name: 'RunicArtifex.Desktop'},
    {registry: 'nuget', name: 'RunicArtifex.New'},
  ];
  for (const dryRun of [false, true]) {
    const pushed = [], checked = [];
    await expect(publishMissing(packages, {dryRun, log: () => {}, push: p => { pushed.push(p.name); },
      matches: async p => p.name === 'RunicArtifex.Desktop',
      checkPush: async ids => { checked.push(...ids); throw new Error('refused'); }})).rejects.toThrow('refused');
    expect(checked).toEqual(['RunicArtifex.New']);
    expect(pushed).toEqual([]);
  }
  const pushed = [], checked = [];
  await publishMissing(packages, {dryRun: true, log: () => {}, matches: async () => false,
    checkPush: async ids => { checked.push(...ids); }, push: p => { pushed.push(p.name); }});
  expect(checked).toEqual(['RunicArtifex.Desktop', 'RunicArtifex.New']);
  expect(pushed).toEqual([]);
  await publishMissing(packages, {dryRun: false, log: () => {}, matches: async () => false,
    checkPush: async () => {}, push: p => { pushed.push(p.name); }});
  expect(pushed).toEqual(packages.map(p => p.name));
});
test('the mirrored policy covers every NuGet package of the workspace', () => {
  expect(nugetPolicy.owner).toBe('runic-artifex');
  expect(typeof nugetPolicy.pushNewPackages).toBe('boolean');
  expect(workspace.nuget.length).toBeGreaterThan(0);
  const uncovered = workspace.nuget.map(entry => entry.name).filter(id => !nugetPolicy.packageGlobs.some(pattern => globMatches(pattern, id)));
  expect(uncovered).toEqual([]);
});
test('publish-preview runs the policy check in the dry run and after NuGet login, before publishing', () => {
  const cli = readFileSync(new URL('./cli.mjs', import.meta.url), 'utf8');
  expect(cli).toContain('await publishMissing(candidate.packages, {dryRun,');
  expect(cli.match(/dotnet', \['nuget', 'push'/g)).toHaveLength(1);
  const {candidate, publish} = Bun.YAML.parse(readFileSync(new URL('../../.github/workflows/publish-preview.yml', import.meta.url), 'utf8')).jobs;
  expect(candidate.steps.some(s => s.run?.includes('cli.mjs publish artifacts/packages artifacts/release/packages.json --dry-run'))).toBe(true);
  const steps = publish.steps;
  expect(steps.findIndex(s => s.uses?.startsWith('NuGet/login@'))).toBeLessThan(steps.findIndex(s => s.run?.trim() === 'bun eng/release/cli.mjs publish artifacts/packages artifacts/release/packages.json'));
});
