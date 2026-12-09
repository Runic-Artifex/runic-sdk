import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";
import { templateFrontendDirectory, templateFrontends } from "../../eng/release/template-locks.mjs";

// A Vite plugin can generate modules a type check needs, such as the Runic Artifex Translations
// virtual:rax-translations/... declarations, which exist only once Vite has run. On a clean
// checkout the template's build must therefore bundle before it type-checks
// (translations#84).
for (const framework of templateFrontends.filter(name => name !== "angular")) {
  test(`${framework} template builds with Vite before its type check`, () => {
    const manifest = JSON.parse(readFileSync(new URL(`../../tools/RunicArtifex.Application.Templates/content/${templateFrontendDirectory(framework)}/package.json`, import.meta.url), "utf8"));
    // The build bundles, then runs the same steps as the typecheck script (SvelteKit's syncs its types first).
    const steps = script => script.split("&&").map(step => step.trim());
    assert.deepEqual(steps(manifest.scripts.build), ["vite build", ...steps(manifest.scripts.typecheck)]);
  });
}
