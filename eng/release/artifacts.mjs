import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync, readdirSync, lstatSync } from 'node:fs';
import { resolve } from 'node:path';
import { assertReleaseLinks } from './readme-links.mjs';
import { packageVersion } from '../version.mjs';
import { assertNpmSource } from './npm-inputs.mjs';
import { inspect } from './metadata.mjs';
const workspaceAuthority = JSON.parse(readFileSync(new URL('../workspace.json', import.meta.url), 'utf8'));
// The release-train version. A package may ship on its own version (eng/version.mjs packageVersion).
export const VERSION = workspaceAuthority.version;
// The repository the workflows run in: the GitHub API, gh and the release inventory use it.
export const REPOSITORY = 'Runic-Artifex/sdk';
// The packages' repository URLs and the README links that packing stamps keep the name from before the repository
// rename until the rename commits (rename plan §6.5, R1); a package may name either repository.
export const PACKAGE_REPOSITORY = 'Runic-Artifex/runic-sdk';
export const sha256 = bytes => createHash('sha256').update(bytes).digest('hex');
export const json = path => JSON.parse(readFileSync(path, 'utf8'));
export function authority(workspace) {
  assert.equal(workspace.version, VERSION, 'Synchronize workspace package versions');
  for (const registry of ['nuget', 'npm']) {
    assert(workspaceAuthority[registry].length > 0, `Empty ${registry} authority`);
    assert.deepEqual(workspace[registry].map(p => p.name).sort(), workspaceAuthority[registry].map(p => p.name).sort(), `Inventory differs from current ${registry} authority`);
  }
  const entries = ['nuget', 'npm'].flatMap(registry => workspace[registry].map(p => ({ registry, name: p.name, version: packageVersion(workspace, p.name) })));
  assert.equal(new Set(entries.map(p => p.name)).size, entries.length, 'Duplicate inventory identity');
  return entries;
}
export { inspect };
export function dependencyOrder(packages) {
  const result = [], active = new Set(), done = new Set();
  function visit(p) {
    if (done.has(p.name)) return;
    assert(!active.has(p.name), `Dependency cycle: ${p.name}`); active.add(p.name);
    for (const name of Object.keys(p.dependencies)) { const dep = packages.find(q => q.name === name); if (dep) visit(dep); }
    active.delete(p.name); done.add(p.name); result.push(p);
  }
  packages.forEach(visit); return result;
}
// `inventory` lists {registry, name, version}; a package without a version ships on VERSION. A NuGet package names
// `source` itself; an npm archive names the commit that last changed its inputs, which `npmSource` checks against
// `source` (npm-inputs.mjs assertNpmSource: an ancestor with the same inputs).
export function scan(directory, inventory, source, { npmSource = assertNpmSource } = {}) {
  const packages = [];
  const expected = name => inventory.find(p => p.name === name)?.version ?? VERSION;
  assert.deepEqual(readdirSync(directory).sort(), ['npm', 'nuget'], 'Artifact directory must contain only npm/ and nuget/');
  for (const registry of ['nuget','npm']) {
    for (const file of readdirSync(resolve(directory, registry)).sort()) {
      const path = resolve(directory, registry, file);
      assert(lstatSync(path).isFile() && !lstatSync(path).isSymbolicLink(), 'Artifact must be a regular file');
      assert(file.endsWith(registry === 'npm' ? '.tgz' : '.nupkg'), `Stale extra artifact ${file}`);
      const {readme, ...metadata} = inspect(path, registry);
      if (readme != null) assertReleaseLinks(readme, `${registry}/${file} README`);
      assert(inventory.some(p => p.registry === registry && p.name === metadata.name), `Unexpected package ${metadata.name}`);
      assert.equal(metadata.version, expected(metadata.name), `Mixed version ${metadata.name}`);
      const repository = metadata.repository.replace(/^git\+/, '').replace(/\.git$/, '').replace(/\/$/, '');
      assert([REPOSITORY, PACKAGE_REPOSITORY].some(name => repository === `https://github.com/${name}`), `Obsolete repository ${metadata.name}`);
      if (registry === 'npm') npmSource(metadata.name, metadata.source, source);
      else assert.equal(metadata.source, source, `Missing/stale source revision ${metadata.name}`);
      for (const [name, range] of Object.entries(metadata.dependencies)) {
        assert(!/workspace:|file:|link:/.test(range), `Unpublishable dependency ${name}`);
        if (inventory.some(p => p.name === name)) {
          const exact = registry === 'nuget' ? `[${expected(name)}]` : expected(name);
          assert.equal(range, exact, `Internal ${registry} dependency must pin candidate ${name}: ${range}; expected ${exact}`);
        }
      }
      packages.push({registry, file: `${registry}/${file}`, sha256: sha256(readFileSync(path)), ...metadata});
    }
  }
  assert.deepEqual(packages.map(p=>`${p.registry}:${p.name}`).sort(), inventory.map(p=>`${p.registry}:${p.name}`).sort(), 'Missing/duplicate inventory');
  return dependencyOrder(packages);
}
export function validateCandidate(candidate) {
  assert.equal(candidate.schema, 'runic.preview/1'); assert.equal(candidate.version, VERSION);
  assert.equal(candidate.repository, REPOSITORY); assert.match(candidate.source, /^[a-f0-9]{40}$/);
  assert.match(candidate.ciRunId, /^[1-9][0-9]*$/);
  const {digest, ...body} = candidate;
  assert.equal(digest, sha256(JSON.stringify(body)), 'Candidate manifest was changed');
}
