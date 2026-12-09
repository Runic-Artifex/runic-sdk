# Working on Runic Artifex SDK

Use the locked development environment described in CONTRIBUTING.md and .envrc.

Match verification to the changed behavior. Run focused tests and relevant
build/type checks locally; GitHub owns the full CI run. Local `bun run ci` is
available for workflow debugging, not a prerequisite for every change.

Do not introduce release gates, evidence formats, mandatory manual checks, or
repeat full verification without identifying a concrete failure they prevent.
Passing the relevant checks completes verification unless new evidence justifies
more work. Track nonblocking limitations as issues.

Pull request CI runs Windows and macOS jobs only for the platforms a change's
paths need (eng/ci/README.md, "Windows and macOS legs"). When a change's effect on
Windows or macOS is unclear, for example shared managed code that a native host
calls, add the `ci:all-platforms` label to the pull request and rerun all jobs.

Use manual checks for affected native/UI behavior that automation cannot cover.
Soaks and matched benchmarks are tools for lifecycle/performance changes and
investigating regressions, not routine publication prerequisites.

The current release policy is eng/release/README.md. Historical readiness plans,
receipts and organization-wide launch documents do not add SDK release gates.
Keep GitHub releases focused on changes, installation, migration and known issues;
retain diagnostic output in Actions artifacts.

Write a change's release notes as fragments, one file per entry under
`eng/release/notes/<version>/<section>/` (for example `features/951.md`,
`fixes/965.md`), never into `eng/release/notes/<version>.md`; only the release pull
request assembles that file. Run `bun eng/release/notes.mjs check`. The sections,
names and commands are in eng/release/README.md, "Release notes".

Prefer improving an application that uses Runic Artifex over adding speculative SDK
abstractions. Record concrete consumer friction and fix it with a focused change.
