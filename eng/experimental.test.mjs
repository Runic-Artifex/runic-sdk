import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { test } from "node:test";
import { root } from "./run.mjs";

// Every [Experimental] diagnostic links to its entry in docs/experimental.md at the release
// tag (W250-015). The URL itself is built by eng/build/release-links.targets.
const sources = execFileSync("git", ["ls-files", "packages/dotnet/*.cs"], { cwd: root, encoding: "utf8" })
  .trim().split("\n").map(file => [file, readFileSync(resolve(root, file), "utf8")]);
const docs = readFileSync(resolve(root, "docs/experimental.md"), "utf8");

test("every Experimental attribute sets a documentation UrlFormat", () => {
  const attributes = sources.flatMap(([file, text]) =>
    [...text.matchAll(/\[(?:System\.Diagnostics\.CodeAnalysis\.)?Experimental\(([^\]]*)\)\]/g)].map(([, args]) => ({ file, args })));
  const missing = attributes.filter(({ args }) =>
    !/UrlFormat = RaxReleaseLinks\.ExperimentalUrlFormat$/.test(args));
  assert.deepEqual(missing, [], "Set UrlFormat = RaxReleaseLinks.ExperimentalUrlFormat");
});

test("docs/experimental.md has an entry for every experimental diagnostic ID, or says there is none", () => {
  // A constant counts only where an [Experimental] attribute names it; other diagnostic IDs (for example a runtime
  // error's RaxBridgeContractException.DiagnosticId) are not experimental.
  const constants = sources.flatMap(([, text]) => [...text.matchAll(/const string (\w*Id) = "(RUNIC[A-Z]+\d{3})"/g)]
    .map(([, name, id]) => ({ name, id })));
  const ids = new Set([
    ...constants.filter(({ name }) => sources.some(([, text]) => new RegExp(`Experimental\\((?:[\\w.]+\\.)?${name}\\b`).test(text)))
      .map(({ id }) => id),
    ...sources.flatMap(([, text]) => [...text.matchAll(/Experimental\("(RUNIC[A-Z]+\d{3})"/g)].map(match => match[1])),
  ]);
  // RAXASSETS001 graduated in 0.10.0 (D029.3); RAXDESK103 (hosted application windows) is experimental through 1.0
  // (D055.8); RAXDESK104 (the side panel) and RAXDESK105 (the close drain) graduated in 0.22.0 (D068.8). A new
  // family adds its ID here.
  assert.deepEqual([...ids].sort(), ["RAXDESK103"]);
  if (ids.size === 0) assert.match(docs, /^No \.NET API is experimental\./m);
  for (const id of ids) {
    // The anchor keeps the ID's case, which the compiler substitutes into UrlFormat.
    assert.ok(docs.includes(`<a id="${id}"></a>`), `docs/experimental.md has no anchor for ${id}`);
    assert.match(docs, new RegExp(`^## ${id}$`, "m"), `docs/experimental.md has no section for ${id}`);
  }
});

test("experimental help links name the release tag, not main", () => {
  const targets = readFileSync(resolve(root, "eng/build/release-links.targets"), "utf8");
  assert.match(targets, /<RaxReleaseTag [^>]*>v\$\(PackageVersion\)<\/RaxReleaseTag>/);
  assert.match(targets, /<RaxReleaseSourceUrl [^>]*>\$\(RepositoryUrl\)\/blob\/\$\(RaxReleaseTag\)\/<\/RaxReleaseSourceUrl>/);
  assert.match(targets, /<RaxExperimentalHelpLinkBase [^>]*>\$\(RaxReleaseSourceUrl\)docs\/experimental\.md#<\/RaxExperimentalHelpLinkBase>/);
});

// A graduated family's ID is never reused: it stays listed as retired and no source marks an API with it.
const retired = ["RAXASSETS001", "RAXDESK100", "RAXDESK101", "RAXDESK102", "RAXDESK104", "RAXDESK105", "RAXNAV001", "RAXWPF001"];

test("graduated diagnostic IDs are retired, not reused", () => {
  const section = docs.slice(docs.indexOf('<a id="retired"></a>'));
  assert.ok(section.length < docs.length, "docs/experimental.md has no retired-ID section");
  for (const id of retired) {
    assert.ok(!sources.some(([, text]) => text.includes(`"${id}"`)), `${id} is retired but a source still uses it`);
    assert.match(section, new RegExp(`\\| \`${id}\` \\|`), `docs/experimental.md does not list ${id} as retired`);
    assert.doesNotMatch(docs, new RegExp(`^## ${id}$`, "m"), `docs/experimental.md still has a section for ${id}`);
  }
});

test("the WPF Views package graduated: no experimental attribute and no suppression targets", () => {
  const project = "RunicArtifex.Application.Views.Wpf";
  const files = execFileSync("git", ["ls-files", `packages/dotnet/${project}`], { cwd: root, encoding: "utf8" }).trim().split("\n");
  assert.ok(!files.includes(`packages/dotnet/${project}/buildTransitive/${project}.targets`), "the RAXWPF001 suppression targets came back");
  const csproj = readFileSync(resolve(root, `packages/dotnet/${project}/${project}.csproj`), "utf8");
  assert.doesNotMatch(csproj, /RAXWPF001|\.targets" Pack/);
  // RaxWebView.CreateWindowHostFactory() graduated with RunicArtifex.Desktop's custom window hosts (RAXDESK100) in 0.10.0.
  const marked = sources.filter(([file]) => file.startsWith(`packages/dotnet/${project}/`))
    .flatMap(([file, text]) => [...text.matchAll(/\[Experimental\("(\w+)"[^\]]*\]\s*(?:\/\/\/.*\s*)*public [^(]*?(\w+)\(/g)]
      .map(([, id, member]) => `${file.split("/").pop()} ${member} ${id}`));
  assert.deepEqual(marked, []);
});

// D029.4: every npm `./experimental` export graduated in 0.10.0. A new npm experiment adds the
// subpath, its source and its docs/experimental.md entry together.
test("each npm ./experimental entry has its source and its row in the docs", () => {
  const manifests = execFileSync("git", ["ls-files", "packages/web/*/package.json"], { cwd: root, encoding: "utf8" })
    .trim().split("\n");
  assert.ok(manifests.length >= 6);
  const section = docs.slice(docs.indexOf('<a id="npm-packages"></a>'), docs.indexOf("The APIs below graduated."));
  for (const file of manifests) {
    const manifest = JSON.parse(readFileSync(resolve(root, file), "utf8"));
    const exported = "./experimental" in (manifest.exports ?? {});
    const source = resolve(root, file.replace(/package\.json$/, "src/experimental.ts"));
    const tracked = execFileSync("git", ["ls-files", source], { cwd: root, encoding: "utf8" }).trim() !== "";
    assert.equal(tracked, exported, `${file}: ./experimental and src/experimental.ts go together`);
    assert.equal(section.includes(`\`${manifest.name}\``), exported, `${file}: docs/experimental.md lists the package exactly when it has ./experimental`);
  }
});
