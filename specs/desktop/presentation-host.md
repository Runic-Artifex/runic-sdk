# Presentation host contract

The key words **must**, **must not**, **should**, and **may** describe normative
requirements for `rax.desktop.presentation/1`.

## Scope

Runic Artifex Desktop owns browser and embedded-WebView presentation hosting, local UI
transport, connected presentation sessions, request-scoped content delivery,
and platform-window adapters. It carries application-owned payloads without
interpreting their domain meaning.

Desktop does not define application commands, domain events, revisions,
asset manifests, localization, build or HMR behavior, framework state, or
WebUI API compatibility. Those boundaries are fixed in the
[ownership map](ownership.md).

## Vocabulary and ownership graph

```text
host
├── listener (one or more)
└── surface (zero or more)
    ├── window (zero or more)
    ├── presentation session (zero or more)
    │   └── invocation (zero or more)
    └── request (zero or more)
```

- A **host** owns listener resources, immutable default policy, surfaces, and
  terminal shutdown.
- A **listener** accepts network requests. A listener may serve multiple
  isolated surfaces.
- A **surface** is an isolated presentation namespace containing content
  routes, low-level capabilities, sessions, and optional windows.
- A **window** is one installed-browser or embedded-WebView presentation of a
  surface. A server-only surface has no window.
- A **presentation session** is one authenticated, ordered, bidirectional
  transport connection to one surface. A stable client identity, when enabled,
  is not a session identity.
- A **request** is one inbound content request. It ends at response completion,
  requester disconnect, rejection, failure, or enclosing-scope shutdown.
- An **invocation** is one correlated low-level presentation operation over a
  session and has exactly one terminal outcome.
- A **frame** is one logical transport unit after reassembly and before
  profile-specific encoding.
- A **stream** is an ordered response body whose producer observes
  backpressure and cancellation.
- A **capability** is a named, bounded presentation operation advertised or
  admitted for a session.
- A **policy** is immutable configuration evaluated at an explicit scope. It
  is not mutable process-global state.

Every resource has an implementation-independent identifier in diagnostics and
conformance scenarios. Identifiers are opaque and need not share a representation
across languages.

## Isolation

- A credential admits a session only on its own surface. A host whose
  sessions are selected by their credential, with one surface per
  application, meets this by construction.
- A multi-surface host, such as Desktop, must support more than one
  surface without requiring one listener per surface. A host with one surface
  per application is not required to.
- Routes, credentials, sessions, capabilities, content, and window operations
  of one surface must not be observable through another surface unless an
  explicit application-owned integration connects them.
- An isolated-listener option may exist for policy or platform requirements.
  Per-window listeners must not be the accidental default architecture.
- Closing one surface on a shared listener must not interrupt another surface.

## Lifecycle

Host, surface, window, session, request, and invocation creation and terminal
operations are asynchronous in the semantic model. A language may provide a
synchronous convenience only when it preserves the same ordering,
cancellation, and UI-thread safety.

Starting an already-running resource with the same immutable configuration may
be idempotent. Starting it with different immutable configuration must fail
with `conflict`; implementations must not silently mutate a live listener or
security boundary.

Closing a surface must:

1. prevent new surface requests, sessions, windows, and invocations;
2. signal `surfaceClosing` cancellation to active requests and invocations;
3. close its sessions and request its windows to close;
4. detach its routes and release surface-owned resources; and
5. reach `closed` exactly once without stopping a shared listener used by
   another surface.

Closing a host must:

1. prevent new listener admission and resource creation;
2. close every surface according to the surface sequence;
3. stop and release listener and host-owned resources; and
4. reach `closed` exactly once.

Natural browser, WebView, transport, and application shutdown must converge on
the same scoped close operations. Disposing or closing from inside an active
callback must not wait on that callback in a cycle.

## Windows and platform capabilities

A surface may be opened in an installed browser, an embedded WebView, or no
window. Window capabilities such as native handles, focus, framing, geometry,
visibility, minimization, maximization, and drag regions are explicitly
reported. Unsupported capabilities return `unavailable`; they must not appear
to succeed.

A window that reports its state exposes its current bounds, whether it is
maximized or full-screen, the monitor that holds most of it where the host
knows, and a restorable placement: its bounds when last neither maximized nor
full-screen, and whether it is maximized or full-screen (a kiosk window does not
record full screen). The last state
stays readable after the window closes. Bounds are the window's frame,
including the decorations the platform draws around its content, on every
platform, and use the units the window's own
move and resize operations take, so a placement is specific to the platform and
machine that produced it; a platform that cannot report a position reports
none rather than a guess. A host may restore a saved frame in two steps: it
places the window, then corrects the placement once the platform's decorations
are known. A window manager that places the content rather than the frame is a
limit of that platform. Opening with a saved placement must leave the window
inside the work area of a monitor that exists at that time: the work area the
saved bounds overlap most, or the nearest one, with the window shrunk to fit.
A saved placement never makes opening fail. A placement saved full-screen opens
full-screen on the monitor of its fitted bounds, where the window can enter
full screen, and leaves full screen to those bounds.

A host lists its monitors in the units of its windows' bounds, so a monitor's
work area moves a window onto it as is, and identifies each with an opaque
identifier that stays the same for that monitor during the session (the host's
run); an identifier need not survive a restart or match another host's. A
monitor's name is for display only. Watching
monitors reports the current list first and the whole list after each change;
a failed read ends the watch with its result. Placing a window on a monitor
centers it on that monitor's work area, shrunk to fit; an identifier of a
monitor that is not connected is a caller error, except when opening, where the
platform chooses instead.

A window that reports file drops delivers each drop of files with absolute
local paths taken from the platform's drag and drop, never from page content,
and keeps the page's own drag events working; dropping a file must not navigate
the window. A page may add a routing label for the element under the drop. The
label is untrusted: it is attached only to a drop the native window reported,
and must never be treated as a path or used for an access decision.

An application menu bar is declared by the host, never by page content: its
items name commands by id, which the key window's command target runs, or else
the application's, with the item's command parameter. An item is enabled only
while a target can run its command, and the platform's standard menu shortcuts
stay with the standard menus. A window shows the bar natively, leaves it to the
page, which runs items through the same command path, or shows none; it reports
where the bar is. A native bar is shown in the window or, where the desktop has a
global menu, in that menu; a host without a global-menu export (on Linux, over
D-Bus) shows it in the window and reports `window`, and adds the export only
when it is asked for. A context menu returns the chosen item to the caller and never
runs a command itself. A
shortcut is written once with a platform-neutral primary modifier: Command on
Apple platforms, Ctrl elsewhere. The shared shortcut cases are in
[fixtures/shortcuts.json](fixtures/shortcuts.json).

A key goes to the page first, then to the bar's shortcuts, on every host and
platform: the host matches a menu shortcut only for a key that the page saw and
left alone, that is, that no page listener cancelled (where the engine reports
the keys the page did not handle, one it reports). Editing keys in an editable
target belong to the page on every platform: a key that a focused text field,
text area or editable element acts on, such as Ctrl+Backspace, runs no menu
shortcut even when no listener cancelled it, and a host may leave such keys
unreported. The reserved shortcuts never reach the bar: on Windows and Linux
Ctrl+Z, Ctrl+Y, Ctrl+Shift+Z, Ctrl+X, Ctrl+C, Ctrl+V and Ctrl+A, which the
focused control keeps, and Alt+F4 and F10, which the window keeps; on macOS the
key equivalents of the standard menus (Command+Z, Shift+Command+Z, Command+X,
Command+C, Command+V, Command+A, Command+Q, Command+H, Option+Command+H,
Command+W and Command+M). While a page holds the
`app` [shortcut lease](menu-bar-page.md#shortcut-lease), the host's own matching
is suspended.

A host shows a window's dialogs and message boxes owned by that window. It may
serialise the dialogs of different windows, so that one window's dialog waits
until another's closed (on Windows a modal loop runs one at a time per thread). A
message box without a cancel button may give no answer until the user chooses
one of its buttons (Windows' task dialog cannot be dismissed then), or may answer
`None` when the user dismisses it (as GTK does on Escape).

A WebView2 window without a user data folder of the application's gets a
generated one per window, created owner-only: on Windows a protected access
control list that grants only the current user and SYSTEM and inherits nothing
from the temporary folder, elsewhere mode 0700. The host marks each folder it
generates with the generated-profile marker (an empty file named
`RunicArtifex.GeneratedProfile`) and removes it when the run ends. For as long as it
uses the folder, the host holds the marker open without sharing: on Windows
with no share mode, elsewhere with an exclusive `flock`, taken before the file
has its name. A crashed run leaves its folders, so a host sweeps them at a later
start: it removes a folder in the user's temporary folder that carries the
marker, whose marker it can itself open without sharing (no host uses the
folder) and whose contents have not changed for a day, never a link, a reparse
point or a folder the application named. The marker is the contract between
hosts: any Runic Artifex host may remove such a folder, whichever host created it.

Closing a window closes only resources owned by that presentation. It does not
implicitly terminate its surface when other windows, sessions, or a server-only
owner keep the surface alive. The application or host adapter decides whether
the last window closing should close the surface.

## Requests and streaming responses

Content resolution produces response metadata and exactly one body mode:
empty, fixed bytes, or stream. Asset identity, archive lookup, cache policy,
localization, and development content remain external product inputs.

- Status and headers become immutable when the response is committed.
- A `HEAD` request emits the same applicable metadata as `GET` and no body.
- Stream chunks preserve producer order. Transport packet boundaries are not
  semantic chunk boundaries.
- A producer must not be asked for another chunk until the consumer has
  accepted the previous chunk or granted bounded capacity.
- Requester disconnect, caller cancellation, deadline, surface close, and host
  close cancel the producer with distinct reasons.
- After commitment, a stream failure terminates the body and is reported
  diagnostically; it must not replace the committed status with a second
  response.
- A response body and its resources are released exactly once after success,
  failure, or cancellation.

## Sessions, frames, and invocations

Authentication and origin admission occur before a session may use a
capability. Each direction preserves frame order. Implementations serialize
writes or provide equivalent ordering; correlated invocations may progress
concurrently without interleaving the bytes of logical frames.

A frame reaches a handler only after transport reassembly, authentication,
profile validation, and configured size-limit validation. Malformed,
unauthenticated, or oversized input must have a defined reject or close outcome
and must never invoke a capability.

Correlation identifiers are opaque. Every accepted invocation ends exactly
once as `succeeded`, `failed`, `cancelled`, `timedOut`, or `unavailable`. A late
terminal frame is ignored and recorded diagnostically.

An application-owned payload may be opaque content carried by a Desktop
presentation operation. Desktop must not inspect or regenerate application
commands, events, schemas, revisions, or controller semantics.

Transport loss ends the presentation session and completes every pending
invocation exactly once as `transportClosed`. Reconnection creates a new
session identifier and repeats origin, credential, and capability admission.
There is no implicit invocation resumption or ordering guarantee across
sessions. A stable client identity may correlate diagnostics, but it grants no
authority and does not turn the new connection into the old session. Higher-level application layers may resynchronize their own state after
the new session is authenticated.

The concrete wire profile is negotiated or selected by configuration. The
8-byte WebUI packet is the `webui-compat/52f9e75` profile. Lifecycle and error
requirements apply to that profile and to any configured profile where they can
be expressed.

## Payloads and serialization

Opaque binary payloads carry an explicit content type. A Desktop-owned
structured envelope also carries a profile-owned schema identity and is encoded
as UTF-8 JSON unless its profile declares another versioned encoding.

Desktop validates only its own transport envelope and presentation-capability
schemas. Application-owned payloads remain opaque; their schema identities and
contents are validated only by the owning product.
Desktop-owned structured decoders must reject invalid UTF-8, duplicate object
keys, unknown required envelope schema identities, and configured depth,
string, collection, or frame limits. They must not infer structured data from
arbitrary bytes. Language implementations may expose richer native values only
through an explicit profile-owned schema mapping.

## Cancellation

Cancellation is a terminal semantic outcome, not a guarantee that a remote
peer received a cancellation message. The observable causes are:

- `callerCancelled`
- `requesterDisconnected`
- `deadlineExceeded`
- `sessionClosed`
- `surfaceClosing`
- `hostStopping`

The nearest cause already observed wins. An implementation must propagate the
cause to the owned handler or producer and release the resource exactly once.
Cancellation encoded inside an opaque application payload remains the
application layer's responsibility.

## Security policy

The safe default policy is loopback-only binding, same-origin admission,
required session credentials with at least 128 bits of cryptographically secure
random entropy, deny-by-default capabilities, single-client admission,
scoped-root content access, redacted failures, and no cache for
credential-bearing bootstrap content.

Non-loopback binding, additional origins, anonymous sessions, multiple clients,
or relaxed content access require explicit policy. Loopback location alone
must not be treated as authentication. Credentials must not appear in URLs,
public errors, or retained diagnostics; the one-time browser launch code below is
not a credential.

A loopback listener rejects every HTTP request whose `Host` is not a loopback
address or `localhost` at the bound port, so a DNS-rebinding page cannot read
its responses as same-origin content. Any listener answers a request with more
than one `Host` header field line with 400 (Bad Request) before that check, as
RFC 9112 §3.2 requires, so no server has to choose which line to check.
Credential-bearing bootstrap scripts are
refused to browser loads whose fetch metadata names another destination than
`script`, or a site other than `same-origin` or `none`. A cross-site load is
admitted only when its referrer is an explicitly additional origin. Requests
without fetch metadata are served; they still need origin and credential
admission to open a session. A non-loopback listener cannot distinguish a
rebinding name from a legitimate network name and exposes its bootstrap
credentials to every peer that can reach it.

An embedded host that can run a document-start script receives the credentials
in that script instead. The script runs in every frame before page scripts and
exposes them only to documents whose origin is the surface origin or an
additional origin and whose ancestor documents all have such an origin; a
document whose top-level document's origin cannot be read is refused. While
such a host presents the surface, fetchable bootstrap
scripts carry no credentials. The built-in WebView2, WKWebView, and WebKitGTK
hosts support this. Installed browsers and custom hosts without the capability
still fetch credential-bearing scripts, protected by the `Host` and
fetch-metadata checks; a browser that omits fetch metadata cannot be
distinguished from a non-browser client.

An installed browser's command line is readable by other users of Linux and
macOS, so it must not carry the surface address. A host that launches a browser
for a surface with required session credentials and single-client admission
passes it a one-time launch code instead, at `<surface>/_rax_launch/<code>`.
The launch code is not a session credential: it carries no authority after its
first use. The first request with the code binds the surface to that client
through the client cookie and is redirected to the entry. From then on, for the
surface's lifetime or until the next launch, credential-bearing bootstrap
scripts and WebSocket upgrades are refused to every other client
(`client-not-bound`), whatever credential or `Origin` they present. When the
host can identify the user owning the requesting socket (Linux, through
`/proc/net/tcp`), a request for the code from another user is refused without
using the code (`browser-launch-foreign-user`). When the used code is presented
again by a client that is not bound, the binding is revoked, the surface's
sessions are closed, a pending presentation fails, and the conflict is reported
(`browser-launch-conflict`); neither client keeps the surface. A launch with
multiple-client admission keeps the surface address on the command line. Because
the browser sends the binding cookie only to same-site requests, an additional
origin that is cross-site to the surface cannot load its bootstrap in an
installed browser.

A credential is scoped to one surface and one host lifetime. It must not admit
a session on another surface, remains invalid after its surface or host closes,
and is replaced when policy requests rotation. Rotation prevents new use of the
old credential and closes sessions admitted by it before the rotation completes.
Credentials are not persisted by default.

Surfaces that share a listener share an origin and differ only by path. In an
embedded host only the presented surface's documents receive its credential.
In an installed browser, a document of one surface can load another
same-origin surface's bootstrap and read that surface's credential, so the
per-surface scope holds there only for surfaces with their own listener
(`UseIsolatedListener`).

Every surface response carries `Content-Security-Policy: frame-ancestors
'self'` followed by the additional origins, and `X-Frame-Options: SAMEORIGIN`,
so that other origins cannot frame surface documents. The one exception is a
hosted guest's frame surface, which sends `frame-ancestors` with the single
host page origin that its host named and no `X-Frame-Options`
([frame admission](host-protocol.md#frame-admission)).

Browser origins are compared as canonical `(scheme, ASCII host, effective
port)` tuples; paths, queries, fragments, and user information are not origin
components. A browser handshake with a missing, invalid, or unlisted origin is
rejected unless explicit non-browser policy applies. Credential, origin, and
capability rejection closes or refuses the attempted session/invocation before
an application handler runs and returns the corresponding stable error.

Path resolution must reject traversal, encoded traversal, and resolved targets
outside the configured root. Host, header, request, frame, message, collection,
and stream-buffer limits are explicit policy and fail closed.

## Errors and diagnostics

Public errors have a stable category, stable code, safe message, and
retryability. The contract categories are:

- `invalidArgument`
- `invalidState`
- `invalidFrame`
- `limitExceeded`
- `authenticationDenied`
- `originDenied`
- `capabilityDenied`
- `notFound`
- `conflict`
- `cancelled`
- `timedOut`
- `transportClosed`
- `hostStopping`
- `unavailable`
- `operationFailed`

Language exceptions, stack traces, platform error text, credentials, and
payload contents are not public error fields. They may appear only in
policy-controlled diagnostics. Compatibility profiles may collapse an error
when required by their wire contract, but evidence must classify that as an
intentional compatibility limitation.
