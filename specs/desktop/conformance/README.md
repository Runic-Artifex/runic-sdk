# Portable conformance formats

Conformance uses deterministic JSON artifacts under version control. A runner
may be implemented in any language, but it must report the contract identity,
scenario or vector ID, implementation identity, supported capabilities, and
one pass, fail, unsupported, or excluded outcome.

## Behavioral scenarios

Behavioral scenarios validate lifecycle, requests, ordering, cancellation,
streaming, security, and errors against
[`scenario.schema.json`](scenario.schema.json).

- `arrange` creates deterministic resources without asserting behavior.
- `steps` performs ordered semantic operations. Operation names belong to the
  scenario format, not to a language API.
- `expect.events` is the exact ordered sequence of normative events.
  Implementation diagnostics are ignored.
- `expect.states` names required terminal resource states.
- `expect.outcomes` contains at most one terminal outcome per invocation or
  request identifier.
- `expect.absentEvents` lists events that must never occur.

[`operations.json`](operations.json) is the closed operation vocabulary. For
each operation it states whether the operation creates or references its
`target`, and whether each argument creates a resource, references an existing
one, or carries a plain value (credentials, origins, client identities,
capability names, paths, response bodies). The schema's operation names and
required arguments match it.

### Self-contained scenarios

Every scenario creates every resource it uses. A runner needs nothing but the
scenario file and never invents a resource or chooses a default:

- `arrange` or an earlier step creates each host, listener, surface, stream,
  request, session, and invocation before an operation, argument, or
  expectation names it. Nothing exists before `arrange` runs.
- Every operation names the resources it acts on: a surface names its `host`;
  every request and session operation names its `surface`; every invocation
  names its `session`. There is no implicit only surface or current session.
- Each identifier names exactly one resource of one kind, and `ids` lists
  exactly the resources the scenario creates.

A runner reports a scenario that references an id it was not told to create
as a failure of the scenario, not as a default to fill in. Contract
verification (`npm run verify:contract`) rejects such scenarios; its invalid
examples are in
[`tests/fixtures/desktop-contract/invalid-scenarios`](../../../tests/fixtures/desktop-contract/invalid-scenarios).

Scenarios inject identifiers, clock values, limits, and policy. They never use
wall-clock sleeps, ephemeral ports, random credentials, CLR exception names,
Effect internals, browser process identifiers, or physical packet boundaries.

### Running the cases

The language-neutral [conformance driver](../../../eng/conformance/README.md) runs the scenarios and vectors as the
corpus `desktop.presentation/1`, through an adapter in the implementation's language
([`rax.conformance-adapter/1`](../../../eng/conformance/PROTOCOL.md#desktop-presentation-desktoppresentation1)).
`bun run conformance dotnet-desktop-presentation` runs RunicArtifex.Desktop; [`cases.json`](cases.json) is the case list and
[`status/dotnet-desktop-presentation.json`](status/dotnet-desktop-presentation.json) the expected outcomes. The driver
hands each operation to the adapter in order and compares what the adapter observed of the host:

- `events` exactly and in order, each by `type` and `subject` and each member of its expected `data` (the adapter may
  report more data); events of `arrange` are not reported;
- `absentEvents`, none of which may match a reported event;
- `states`, each named subject's state;
- `outcomes` exactly: the failed or cancelled terminal outcomes the host reported, one per subject. An outcome is
  normative by its `terminal`, `category` and `code` only (and a `reason` when the scenario gives one): the driver
  compares those. A host's `message` and `retryable` are its own (in .NET, its `DesktopDiagnostic`'s); the driver
  never compares them, and scenarios leave them out (D089.8). A host without a diagnostic type maps its refusals to
  the scenario's category and code: a missing or foreign credential to `authenticationDenied`/`credential-required`,
  a foreign origin to `originDenied`/`origin-not-allowed`. A host that reports nothing for a terminal has no outcome
  for it.

How an adapter reads the operations:

- `host.create` and `surface.create` before `host.start` are created when the host starts, in order, and report
  `host.started` and then each `surface.started`;
- a scenario `policy` is the host's: an adapter whose host cannot enforce it reports the scenario unsupported;
- with `policy.credential: "required"`, `session.connect` admits and authenticates the session at its upgrade
  (`session.authenticated`); without a policy it connects (`session.connected`), and `session.authenticate` authenticates
  it. A `credential` is `valid` (the surface's own), `missing`, or the label a `surface.create` gave another surface's;
- `stream.acceptNext` offers the stream's next chunk and ends when the host took it (`stream.chunkAccepted`); a stream's
  state (`unopened`, `open`, `released`) says whether the host opened it;
- a vector of a profile the adapter does not list is excluded (`profile:<id>`).

The `security` scenarios separate what a host may lack:

- `security.session-admission` is admission alone: a missing credential and a foreign origin are refused, and a
  session with the surface's credential from its origin is admitted. It needs no `clientAdmission` policy and no
  capability, so a host without capabilities runs it;
- `security.credential-own-surface` states isolation as "a credential admits a session only on its own surface": two
  hosts with one surface each, and the first surface's credential is refused on the second. A host with one surface
  per application, whose sessions its credential selects, runs it;
- `security.surface-credential-isolation` is the same rule for a multi-surface host, with both surfaces on one host
  (`surface-isolation`);
- `security.default-admission` is the default policy's single-client admission with an undeclared capability
  refused (`correlated-invocation`).

## Codec vectors

Protocol and serialization use deterministic input/output vectors validated by
[`codec-vector.schema.json`](codec-vector.schema.json). A vector names its
versioned profile and operation, encodes bytes as base64, and expects either one
canonical value or one contract error with category, code, safe message, and
retryability.

Wire-profile vectors may describe `webui-compat/52f9e75` without making that
profile the Runic Artifex Desktop product contract. Any additional profile of Runic Artifex
requires its own vectors and version.

## Evidence separation

Portable scenarios and vectors are normative. The following are retained
outside this directory as implementation evidence:

- .NET public API, trimming, NativeAOT, Kestrel, browser, and WebView results;
- TypeScript type checks, Effect scope/interruption tests, and browser results;
- Windows, Linux, and macOS process smokes;
- CS-WebUI differential classifications; and
- performance and accessibility measurements.

RunicArtifex.Desktop's conformance is the driver's run with its status file ([running the cases](#running-the-cases)).
CS-WebUI comparisons are classified in
[`cs-webui-classification.md`](cs-webui-classification.md), and the native
runner definition and current local evidence are recorded in
[`evidence/platform-matrix.md`](../../../tests/fixtures/desktop/evidence/platform-matrix.md).

The closed example-parity catalog is retained in
[`cs-webui-example-parity.json`](cs-webui-example-parity.json). It maps every
example in the pinned upstream WebUI corpus plus every sample on the maintained
CS-WebUI `main` revision to a Desktop sample, automated behavioral equivalent,
suite-level replacement, or documented non-goal. Contract verification rejects
missing, duplicate, unknown, or dangling mappings.

An unsupported scenario is acceptable only when its capability is explicitly
optional or the implementation profile is excluded. A required v1 capability
reported as unsupported fails conformance.
