import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {createHash} from 'node:crypto';
import {readFileSync} from 'node:fs';

// Every template frontend installs the shared Views runtime and its framework binding, and the Runic Artifex Vite plugin.
// The keys are the frontends' builds: angular builds with the Angular CLI, angular-vite (--angular-build vite) with
// Vite and the Analog Angular plugin.
export const templateRaxPackages = Object.freeze({
  react: ['@runic-artifex/react', '@runic-artifex/views', '@runic-artifex/vite-plugin-rax'],
  vue: ['@runic-artifex/vue', '@runic-artifex/views', '@runic-artifex/vite-plugin-rax'],
  svelte: ['@runic-artifex/svelte', '@runic-artifex/views', '@runic-artifex/vite-plugin-rax'],
  // SvelteKit builds through its own Vite plugin and the Runic Artifex SvelteKit adapter; vite-plugin-rax adds the
  // development client there (rax({ html: false })), as it does for Angular (raxDevSessionProxy()).
  sveltekit: ['@runic-artifex/svelte', '@runic-artifex/sveltekit', '@runic-artifex/views', '@runic-artifex/vite-plugin-rax'],
  angular: ['@runic-artifex/angular', '@runic-artifex/views', '@runic-artifex/vite-plugin-rax'],
  'angular-vite': ['@runic-artifex/angular', '@runic-artifex/views', '@runic-artifex/vite-plugin-rax'],
});

// The rax-app template keeps one frontend directory per frontend build. angular-vite adds its package.json, lock
// files and Vite files to the Angular frontend's sources.
export const templateFrontends = Object.freeze(Object.keys(templateRaxPackages));
export const templateFrontendDirectory = framework => `rax-app/frontends/${framework}`;

// Runic Artifex packages that another Runic Artifex repository releases on its own (DoctorChecks.IsIndependentlyReleasedNpmIdentity):
// the template pins a published version, so a lock resolves them from npm, not from this repository's candidates.
export const isIndependentRaxPackage = name =>
  name === '@runic-artifex/vite-plugin-rax-translations' || name.startsWith('@runic-artifex/translations');

// --translations replaces the package.json and lock files of the Vite frontends (rax-app/translations/<framework>):
// their page compiles the catalog with the Translations Vite plugin. The Angular CLI imports the ESM the .NET build
// writes and keeps its frontend's files.
export const templateTranslationsVitePlugin = '@runic-artifex/vite-plugin-rax-translations';
export const templateTranslationsFrontends = Object.freeze(templateFrontends.filter(framework => framework !== 'angular'));

// --library <Name> creates a solution whose root is a JavaScript workspace: the application's frontend, the frontend's
// package.json with a dependency on the library's package (rax-app/library/frontends/<framework>), and the library's
// frontend package (rax-app/library/RaxCoreLibrary/Frontend). Its lock files are the workspace root's,
// rax-app/library/workspaces/<framework>, with the root package.json and pnpm-workspace.yaml they resolve. The
// placeholders RaxWindowApp, RaxCoreLibrary and rax-library-starter in their paths and names are the template's
// replacements, as @runic-artifex/rax-app-starter is in every lock.
export const templateLibraryFrontends = templateFrontends;
export const templateLibraryPackage = 'rax-app/library/RaxCoreLibrary/Frontend';
export const templateLibraryPackageName = 'rax-library-starter';
// How the application's frontend depends on the library's package: the workspace protocol, which npm does not have; npm
// links the workspace whose name it has (template.json's libraryDependency).
export const templateLibraryDependency = manager => manager === 'npm' ? '*' : 'workspace:*';

// Every directory of the template with a package.json and its three lock files: the frontends, then their translated
// variants, then the library variants' workspace roots. raxPackages are the candidate packages each lock resolves;
// independentPackages the published ones. A workspace root's members map each member folder below it to the
// package.json the template writes there.
export const templateLockDirectories = Object.freeze([
  ...templateFrontends.map(framework => ({
    framework, translations: false, library: false, directory: templateFrontendDirectory(framework),
    raxPackages: templateRaxPackages[framework], independentPackages: [],
  })),
  ...templateTranslationsFrontends.map(framework => ({
    framework, translations: true, library: false, directory: `rax-app/translations/${framework}`,
    raxPackages: templateRaxPackages[framework], independentPackages: [templateTranslationsVitePlugin],
  })),
  ...templateLibraryFrontends.map(framework => ({
    framework, translations: false, library: true, directory: `rax-app/library/workspaces/${framework}`,
    raxPackages: templateRaxPackages[framework], independentPackages: [],
    members: Object.freeze({
      'RaxCoreLibrary/Frontend': `${templateLibraryPackage}/package.json`,
      'RaxWindowApp/Frontend': `rax-app/library/frontends/${framework}/package.json`,
    }),
  })),
].map(entry => Object.freeze({ ...entry, pnpmWorkspace: templatePnpmWorkspace(entry) })));

// The pnpm-workspace.yaml whose overrides a pnpm lock resolves with, if it exists: pnpm reads none from package.json.
// Neither Angular build has one since its @angular/build depends on a fixed Vite (D072.3; the --angular-build vite
// starter since @angular/build 22.3.0). A library variant's workspace root has its own, which lists the workspace's
// packages.
function templatePnpmWorkspace({ framework, directory, library }) {
  if (library) return `${directory}/pnpm-workspace.yaml`;
  if (framework === 'angular' || framework === 'angular-vite') return null;
  return `${directory}/pnpm-workspace.yaml`;
}

export function readNpmCandidates(archives) {
  return new Map(archives.map(archive => {
    const manifest = JSON.parse(execFileSync('tar', ['-xOf', archive, 'package/package.json'], {encoding: 'utf8'}));
    return [manifest.name, {version: manifest.version, integrity: `sha512-${createHash('sha512').update(readFileSync(archive)).digest('base64')}`}];
  }));
}

// Validate the immutable customer lock before acceptance redirects a download URL.
// These deliberately narrow parsers match our committed npm/pnpm/Bun lock formats;
// an unsupported layout fails closed instead of silently skipping Runic Artifex entries.
export function verifyTemplateLock(text, filename, candidates, { requireRax = true, expectedPackages = [] } = {}) {
  let count = 0;
  const seen = new Set();
  // The independently released packages: npm's own integrity covers them; the template package tests pin their version.
  const independent = new Set();
  function entry(name, version, integrity) {
    if (isIndependentRaxPackage(name)) { independent.add(name); return; }
    const candidate = candidates.get(name);
    assert.ok(candidate, `${filename}: unknown Runic package ${name}`);
    assert.equal(version, candidate.version, `${filename}: stale version for ${name}`);
    assert.equal(integrity, candidate.integrity, `${filename}: stale integrity for ${name}`);
    seen.add(name); count++;
  }
  function declarations(dependencies) {
    for (const [name, version] of Object.entries(dependencies ?? {})) if (name.startsWith('@runic-artifex/') && !isIndependentRaxPackage(name)) {
      assert.ok(candidates.has(name), `${filename}: unknown Runic dependency ${name}`);
      assert.equal(version, candidates.get(name).version, `${filename}: stale dependency for ${name}`);
      assert.ok(seen.has(name), `${filename}: missing resolved Runic package ${name}`);
    }
  }
  if (filename.endsWith('package-lock.json')) {
    const lock = JSON.parse(text);
    assert.ok(lock.packages?.[''], `${filename}: missing root package`);
    for (const [path, value] of Object.entries(lock.packages)) {
      const name = path.slice(path.lastIndexOf('node_modules/') + 'node_modules/'.length);
      // A workspace's link to one of its own packages (a library variant's application frontend) resolves nothing.
      if (!path.includes('node_modules/') || !name.startsWith('@runic-artifex/') || value.link) continue;
      entry(name, value.version, value.integrity);
      assert.equal(new URL(value.resolved).hostname, 'registry.npmjs.org', `${filename}: nonpublic Runic URL`);
    }
    for (const value of Object.values(lock.packages)) for (const field of ['dependencies', 'devDependencies', 'optionalDependencies', 'peerDependencies']) declarations(value[field]);
  } else if (filename.endsWith('pnpm-lock.yaml')) {
    const packages = text.split(/^packages:[ \t]*$/m).slice(1).map(section => section.split(/^snapshots:[ \t]*$/m)[0]).join('\n');
    assert.ok(packages, `${filename}: missing pnpm packages`);
    for (const match of packages.matchAll(/^  '(@runic-artifex\/[^@']+)@([^']+)':\n([\s\S]*?)(?=^  [^ ]|$(?![\s\S]))/gm)) {
      entry(match[1], match[2], match[3].match(/resolution: \{integrity: (sha512-[^}]+)\}/)?.[1]);
    }
    assert.equal(count + independent.size, [...packages.matchAll(/^  ['\"]?@runic-artifex\//gm)].length, `${filename}: unparsed Runic pnpm resolution`);
    for (const match of text.matchAll(/^      '(@runic-artifex\/[^']+)':\n        specifier: ([^\n]+)\n        version: ([^\n(]+)/gm)) {
      if (isIndependentRaxPackage(match[1])) continue;
      declarations({[match[1]]: match[2]});
      assert.equal(match[3], candidates.get(match[1]).version, `${filename}: stale pnpm importer resolution`);
    }
  } else if (filename.endsWith('bun.lock')) {
    // A workspace's own packages (a library variant's application frontend) resolve to their folder.
    const workspacePackages = [...text.matchAll(/^    "(@runic-artifex\/[^"/]+)": \["\1@workspace:[^"]*"\],?$/gm)].length;
    for (const match of text.matchAll(/^    "(@runic-artifex\/[^"/]+)": \[(.+)\],?$/gm)) {
      const record = JSON.parse(`[${match[2]}]`);
      assert.ok(record[0].startsWith(`${match[1]}@`), `${filename}: unexpected Bun resolution`);
      if (record.length === 1 && record[0].startsWith(`${match[1]}@workspace:`)) continue;
      entry(match[1], record[0].slice(match[1].length + 1), record.at(-1));
    }
    assert.equal(count + independent.size + workspacePackages, [...text.matchAll(/^    "@runic-artifex\//gm)].length, `${filename}: unparsed Runic Bun resolution`);
    for (const match of text.matchAll(/^        "(@runic-artifex\/[^"/]+)": "([^"]+)"/gm)) declarations({[match[1]]: match[2]});
  } else throw new Error(`Unsupported template lock: ${filename}`);
  if (requireRax) assert.ok(count > 0, `${filename}: no Runic resolutions verified`);
  for (const name of expectedPackages) assert.ok(seen.has(name) || independent.has(name), `${filename}: missing ${name} resolution`);
  return count;
}

export function verifyPackagedTemplateLocks(nupkg, archives) {
  const candidates = readNpmCandidates(archives);
  const files = JSON.parse(execFileSync('python3', ['-c', 'import zipfile,json,sys\nwith zipfile.ZipFile(sys.argv[1]) as z: print(json.dumps({n:z.read(n).decode() for n in z.namelist() if n.endswith(("package-lock.json","pnpm-lock.yaml","bun.lock"))}))', nupkg], {encoding: 'utf8', maxBuffer: 32 * 1024 * 1024}));
  const expected = new Map(templateLockDirectories.flatMap(entry => ['package-lock.json', 'pnpm-lock.yaml', 'bun.lock']
    .map(lock => [`content/content/${entry.directory}/${lock}`, entry])));
  assert.deepEqual(Object.keys(files).sort(), [...expected.keys()].sort(), 'Packaged template lock inventory differs');
  const entries = Object.entries(files).reduce((total, [filename, text]) => {
    const { raxPackages, independentPackages } = expected.get(filename);
    return total + verifyTemplateLock(text, filename, candidates, { expectedPackages: [...raxPackages, ...independentPackages] });
  }, 0);
  return {locks: expected.size, entries};
}

// Binds a generated template's lock to the acceptance registry, after verifyTemplateLock passed. npm 12 requires
// explicit local tarball URLs, so package-lock.json's Runic Artifex entries point at the registry; pnpm and Bun locks carry no
// URL and resolve the scope's registry from .npmrc. Hashes, versions and dependency declarations stay; the only other
// change is for the independently released Runic Artifex packages (the Translations Vite plugin): the registry passes them
// through from npm, but while one is a train candidate (an archive here) it serves that archive instead, so every
// lock format takes the candidate's integrity, because an upstream commit that changes the plugin's inputs packs the
// same version with different bytes (its gitHead is the commit that last changed them).
export function bindTemplateLock(text, filename, candidates, registry) {
  const train = [...candidates].filter(([name]) => isIndependentRaxPackage(name));
  function candidateIntegrity(name, version) {
    const candidate = candidates.get(name);
    if (version !== candidate.version) throw new Error(`${filename}: ${name} ${version} is locked, but the train candidate is ${candidate.version}`);
    return candidate.integrity;
  }
  function replaceEach(pattern, name, replace) {
    let found = 0;
    const result = text.replace(pattern, (...match) => { found++; return replace(...match); });
    if (text.includes(`${name}@`) && !found) throw new Error(`${filename}: unparsed resolution of ${name}`);
    return result;
  }
  const escape = value => value.replace(/[.*+?^${}()|[\]\\/]/g, '\\$&');
  if (filename.endsWith('package-lock.json')) {
    if (!registry) return text;
    const lock = JSON.parse(text);
    for (const [path, entry] of Object.entries(lock.packages)) {
      const name = path.slice(path.lastIndexOf('node_modules/') + 'node_modules/'.length);
      if (!path.includes('node_modules/') || !(candidates.has(name) || isIndependentRaxPackage(name))) continue;
      entry.resolved = `${registry}/${name}/-/${name.slice(name.lastIndexOf('/') + 1)}-${entry.version}.tgz`;
      if (isIndependentRaxPackage(name) && candidates.has(name)) entry.integrity = candidateIntegrity(name, entry.version);
    }
    return `${JSON.stringify(lock, null, 2)}\n`;
  }
  if (filename.endsWith('pnpm-lock.yaml')) {
    for (const [name] of train) {
      text = replaceEach(new RegExp(`^(  '${escape(name)}@([^'(]+)':\\n    resolution: \\{integrity: )(sha512-[^}]+)\\}`, 'gm'), name,
        (_, prefix, version) => `${prefix}${candidateIntegrity(name, version)}}`);
    }
    return text;
  }
  if (filename.endsWith('bun.lock')) {
    for (const [name] of train) {
      text = replaceEach(new RegExp(`^(    "${escape(name)}": \\["${escape(name)}@([^"]+)", .*, ")(sha512-[^"]+)("\\],?)$`, 'gm'), name,
        (_, prefix, version, integrity, suffix) => `${prefix}${candidateIntegrity(name, version)}${suffix}`);
    }
    return text;
  }
  throw new Error(`Unsupported template lock: ${filename}`);
}
