# Runic Artifex Desktop presentation contract

Contract identity: `rax.desktop.presentation/1`

This directory is the language-neutral authority for Desktop observable
behavior. It defines the presentation-host concepts that every implementation
maps into its own language and runtime idioms. Public .NET types, Effect types,
ASP.NET Core, browser APIs, and the WebUI compatibility packet are mappings or
profiles; none of them defines the product contract.

The contract is the authority for current Desktop behavior. Retained
compatibility behavior is classified against this contract as retained,
intentionally divergent, or not applicable.

## Normative artifacts

- [Presentation host](presentation-host.md) defines vocabulary, ownership,
  lifecycle, transport, streaming, security, and error semantics.
- [Ownership map](ownership.md) assigns every cross-product capability to one
  Runic Artifex product.
- [Language mappings](language-mappings.md) maps the semantics to .NET and
  TypeScript+Effect without making either API normative.
- [Conformance requirements](milestones.md) states the implementation and
  integration requirements for the shared contract.
- [Wire-profile decision](wire-profile.md) selects and isolates the v1
  browser framing profile.
- [Desktop page services](page-services.md) are what an embedded window gives
  its page besides the transport: drag regions, navigation and external links,
  announcements, high contrast, region install, and the rule for a page channel
  over the webview's own messages or the surface's WebSocket.
- [The native hosts' bridge wire](native-bridge-wire.md) is the private wire the
  Rust and C++ hosts share for that WebSocket and its bootstrap.
- The [development host profile](development-host-profile.md) is the
  environment a host reads under the development tool and the lines it writes.
- [Conformance](conformance/README.md) selects portable scenario and codec
  vector formats.
- [Shortcut cases](fixtures/shortcuts.json) are the keyboard shortcut text,
  display and key-event matching that `DesktopShortcut` and the page's
  `matchesShortcut` both check.
- [Menu entry cases](fixtures/menu-entries.json) are the title and command id
  rules that the Desktop menu bar and status icon menus both check.
- [In-page menu bar routes](menu-bar-page.md) are the reserved Bridge routes a
  page uses to render the menu bar and run its items, with the shared
  [state cases](fixtures/menu-bar-page.json).
- The [server corpus](server/README.md) states what the HTTP and WebSocket
  server under a host must, should and may do, with vectors the
  conformance driver runs against runic-artifex-server (`bun run conformance rax-server`).
- The [Runic Artifex host protocol](host-protocol.md) (`rax-host/1`, experimental) is
  how a host application shows a guest application's windows, with its own
  [conformance scenarios](host-conformance/README.md). It versions
  independently of this contract.

The schemas and committed examples under `conformance/` are normative test
inputs. Test reports, platform receipts, performance measurements, WebUI
differential results, and language-specific API baselines are evidence, not
contract sources.

Run `npm run verify:contract` to validate the contract identity and version,
the committed schemas and operation vocabulary, every scenario and vector
fixture, that every scenario creates each resource it uses, Markdown artifact
links, and the closed authored fixture set. The engineering CI job runs it
through `eng/verify-desktop-contract.test.mjs`. This is repository-local format
verification; language implementations still supply their own conformance and
platform evidence.

## Change rules

Contract version `1` may gain clarifications and new optional capabilities that
do not change existing observable outcomes. A change to required lifecycle,
ordering, cancellation, security, serialization, or error behavior requires a
new contract version and explicit migration guidance.

Wire profiles version independently. In particular,
`webui-compat/52f9e75` describes retained WebUI framing; it does not define the
Desktop product contract.
