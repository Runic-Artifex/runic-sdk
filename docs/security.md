# Security guide for Runic Artifex applications

This guide is for authors of applications built with Runic Artifex. It explains which
defaults Runic Artifex applies, which options relax them, and which decisions stay with
the application. Package READMEs have the details; this page links to them. To
report a vulnerability in Runic Artifex itself, follow [`SECURITY.md`](../SECURITY.md).

## The trust model

A Runic Artifex application has two halves:

- **The .NET process** runs with the user's rights. It owns state, files,
  platform services and privileged actions.
- **The page** renders that state in a WebView or a browser. It is your code,
  but it also runs npm dependencies and renders data that can come from
  anywhere. Treat it as semi-trusted: script that runs in the page, through a
  cross-site scripting bug or a compromised dependency, can call every Bridge
  member that the window exposes.

The Bridge is therefore the boundary. Runic Artifex decides who may connect to it and
bounds what arrives over it. Your ViewModels decide what a connected page may do.

## Validate every Bridge input in .NET

- **Settable state and commands are your API.** A public setter or a command is
  callable from the page with any value its type can hold, not only the values
  your UI offers. Give state that the page only reads a private setter
  ([read-only and settable state](../packages/dotnet/RunicArtifex.Application.Views/README.md#read-only-and-settable-state)).
  Check ranges, lengths, identifiers and formats in the setter or command, and
  report problems with
  [structured validation](../packages/dotnet/RunicArtifex.Application.Views/README.md#structured-validation).
  The generated TypeScript types do not validate anything at run time.
- **Input size is bounded.** Each window decodes a Bridge input up to one limit,
  1 MiB in UTF-8 by default, and answers a larger one as invalid input before it
  reaches the ViewModel. Exact number strings are at most 4 096 characters, and a
  window runs at most 64 awaited command calls at once. Lower the limit for a
  window that only takes small values; raise it only for one that needs it
  ([Bridge input limit](../packages/dotnet/RunicArtifex.Application.Views/README.md#bridge-input-limit)).
- **Privileged steps need a decision the page cannot make.** A command that
  deletes, overwrites, sends or elevates should act on what the user chose in
  native UI, such as a file from `IFileDialogs`, or ask for confirmation from
  .NET. Do not take a file path, a program or an argument for a privileged action
  from the page. Privileged actions run only programs declared at build time;
  check page-derived arguments with `PrivilegedActionDeclaration.AcceptsArguments`
  first ([privileged actions](../packages/dotnet/RunicArtifex.Platform/README.md#privileged-actions)).
- **Links and files from the page.** `IDesktopFileLauncher.LaunchUriAsync`
  accepts only absolute `http`, `https`, `mailto` and `ms-settings` URIs, and
  refuses `mailto` attachments. Still check a link the page supplies before you
  open it. `LaunchAsync` with `DesktopFileOperation.Open` refuses programs,
  scripts, installers and similar types on Windows and macOS, but those lists are
  best effort: for a downloaded file or a name the page supplies, use `Reveal` or
  `ChooseApplication`
  ([opening links](../packages/dotnet/RunicArtifex.Platform/README.md#opening-links)).
- **Activations are untrusted.** A URL opened with your application's scheme, a
  file opened with it and a notification activation can come from any web page or
  local process. Check them against the application's own state before acting
  ([opening files and URLs](../packages/dotnet/RunicArtifex.Platform/README.md#opening-files-and-urls)).

## Embedded windows and installed browsers

Runic Artifex Desktop opens a window in the platform's embedded WebView by default:
WebView2 on Windows, WKWebView on macOS, WebKitGTK on Linux. An installed browser
is used only when the application asks for one, or as an explicit
`EmbeddedThenBrowser` fallback. The two differ in what Runic Artifex can enforce.

| | Embedded window | Installed browser |
| --- | --- | --- |
| Who receives the session credential | Only documents of the surface's origin and its `AdditionalOrigins`, through a document-start script | Only the browser that Runic Artifex launched: a one-time launch code binds the surface to it with an `HttpOnly` cookie |
| Navigation to other origins, new windows, downloads, developer tools | Runic Artifex's web content policy: external links open in the default browser, downloads are refused, developer tools only in Development | The browser's own behaviour; Runic Artifex cannot apply the policy |
| Camera and microphone | Granted only with `AllowedPermissions`, and only to the presented origin | Not granted by Runic Artifex; the browser asks the user, or a fallback opens without the grant |
| Surfaces of one listener | Isolated from each other | Share an origin, so one surface's page can read another's credential |

In an installed browser, other users of a Linux machine cannot use the launch
code: Runic Artifex refuses a request from another user's process. On macOS that check
is not available, so another local process that reads the browser's command line
can use the code first. The browser then shows an error and opening the window
fails visibly, rather than the surface being taken over silently.

A browser that restarts itself at launch (Edge with a Windows compatibility layer,
or leaving elevation) hands the launch address to a new copy. The code then stays
valid for that copy until the connection deadline, as it would for a browser that
starts slowly; it is still single-use and is withdrawn at the deadline or when the
window closes. Runic Artifex does not keep Edge elevated (`--do-not-de-elevate`) to avoid
the restart.

For a page that shows less-trusted content, or an application that runs on
machines shared with other users, prefer embedded windows. If such an
application can run in a browser, give the less-trusted surface its own listener
and origin with `DesktopSurfaceOptions.UseIsolatedListener`. The
[Desktop security notes](../packages/dotnet/RunicArtifex.Desktop/README.md#security-notes)
describe each case, including the remaining risks.

## Surfaces and admission

A Desktop surface defaults to a loopback listener, same-origin admission,
a 256-bit random session credential per surface, one client at a time, redacted
failures and non-cacheable bootstrap content. Each of these
`DesktopSecurityPolicy` and host options relaxes a default; treat each one as a
security decision:

- `NetworkExposure = AllInterfaces` makes the surface reachable from the network.
- `AdditionalOrigins` admits pages of other origins, such as a development
  server.
- `AllowMissingOrigin` admits clients that send no `Origin`, such as tools other
  than a browser.
- `ClientAdmission = Multiple` admits several clients, and in an installed
  browser keeps the surface address on the browser's command line.
- `RequireSessionCredential = false` admits any client that passes the other
  checks.

The credential is the surface's secret: never log it, store it or show it to page
content. A `DesktopSurfaceOptions.Resources` handler receives decoded request
paths that can contain `..`; map them to known files, never to the file system
unchecked.

## Blobs and uploads

A `RaxBlob` crosses as a capability URL and a `RaxUpload` as an upload over
HTTP (Views feature `blobs/1`, `specs/application/README.md`, "Blobs and
uploads"):

- A blob URL carries 192 random bits, is served only for its window and only
  while a state member, the View or the window holds it. On a Desktop surface it
  is also served only to the window's browser client (its cookie, and the launch
  code of an installed browser); CS-WebUI serves it from a loopback listener of
  the window that cannot see WebUI's clients, so there it is a bearer URL of the
  window. Do not put a blob URL where other pages or logs can read it.
- A blob response is `nosniff` and carries a sandboxing
  `Content-Security-Policy` beside the host's own (Desktop's
  `frame-ancestors` stays in force), so serving untrusted HTML or SVG as a blob
  does not run it as the application. Cross-site loads (`Sec-Fetch-Site:
  cross-site`) are refused. CS-WebUI's endpoint also serves loopback peers only,
  which matters on Windows, where http.sys routes requests by their `Host`;
  outside Windows, a relayed connection is checked for its client's address.
  Its URLs name `localhost`, and it holds both loopback addresses of
  `localhost` on its port (`::1` and `127.0.0.1`). After it starts, it connects
  to each address and gives up the port unless its own listener answers that
  connection, so it does not use a port where another process listens on, or
  passes on connections from, either address. On Linux, no other process can
  listen on either address while it does. On macOS, sockets on the wildcard
  addresses can listen beside it but receive no connections to either loopback
  address. On Linux and macOS, a blob load or an upload sent to the endpoint
  therefore does not reach another process. On Windows the endpoint checks this
  when it starts, and http.sys keeps it so afterwards for processes without
  administrator rights: it refuses every such process, of the same user or
  another, a URL under the endpoint's. That holds only where no URL reservation
  (`netsh http add urlacl`) names the port. The endpoint reads the reservations
  when it starts and does not use a port that one names (event 2104); a
  reservation that an administrator adds after that is not covered.
- On Windows, CS-WebUI's endpoint is an http.sys listener. Outside Windows, it
  is Runic Artifex's own minimal HTTP/1.1 server (since 0.22), on the loopback address
  that .NET resolves `localhost` to, with the relay on the other one. It resets
  a client whose address is not loopback before reading anything from it. Its
  parser refuses what another parser could read differently: `400` for bare CR
  or LF, folded fields, a target with a dot segment (also percent-encoded), a
  `Host` other than the endpoint's own name and port, `Content-Length` together
  with `Transfer-Encoding`, a repeated or malformed `Content-Length`, and a
  repeated `Host`, `Origin`, `Referer`, `Sec-Fetch-*`, `Content-Type`, `Range`,
  `If-Range`, `Expect`, `Upgrade` or upload field; `501` for a transfer coding
  other than `chunked`; `417` for an `Expect` other than `100-continue`. A
  malformed chunked body resets the connection. A request body is never read
  as a request: an unread body up to 4 MiB is discarded by its framing, and a
  longer one closes the connection. http.sys has its own parser, which
  normalises paths and joins repeated fields, so the two platforms answer such
  malformed requests differently. The Unix server's limits are:
  - 8 KiB for the request line, 32 KiB for the head and 100 fields (`414`,
    `431`);
  - 10 seconds for a head after its first byte (`408`);
  - 5 seconds for a new connection's first byte, and 30 seconds idle between
    requests;
  - 60 seconds for each read of a body, and 30 seconds for each write;
  - a body no larger than the window's upload limit;
  - 100 requests per connection and 128 connections.

  At the connection limit, the oldest connection without a request in the
  endpoint's handler is closed to make room. Another local user who opens
  connections can therefore slow the window's blob loads, but cannot hold the
  slots against them: keeping a request in the handler takes a blob URL or an
  upload token. Two residuals are accepted. Under such a flood, the browser's
  idle kept-alive connections are the first to be closed, so its next request
  on one fails and is retried on a new connection, which costs latency, not the
  load. And a request with a body that the endpoint refuses without a response
  body (another origin's upload, `405`) can lose its answer to eviction while
  the rest of its body is discarded; a page never receives those. The relay on
  the other loopback address has the same bounds: 128 connections, the one idle
  longest closed at the limit, and 2 seconds for a client to close its side
  after the endpoint closed the connection, so a client that never closes its
  socket cannot hold the process's file descriptors. A failed accept, as when
  the process runs out of file descriptors, is retried after a pause (event
  2105), also when logging that event fails.
- An upload needs the page's origin (one without `Origin` is refused) and a
  token that only the connection's `hello` received; it is limited per upload and per window, dropped after 30
  seconds without data, and decodes only for that connection, once. An upload
  that fails, also one whose client goes away, frees its slot, its space and its
  partial file. Its bytes, media type and file name are untrusted: validate the
  content before you use it, and never use `FileName` as a path.
- Uploads are stored in a new folder of each window with mode 0700 and a random
  name. Its base is the temporary directory only when no other user can change
  entries of it (owned by the user, or sticky as `/tmp`); otherwise a private
  folder of the user's cache. The host creates each file exclusively and reads
  it through that handle, never through its path again, so a symbolic link put
  in its place is never followed. Folders left by a crash are swept by a later
  run after a day without changes.

## Framing and Content-Security-Policy

Since 0.11.0 every Desktop surface response sends
`Content-Security-Policy: frame-ancestors 'self'`, followed by the surface's
`AdditionalOrigins`, and `X-Frame-Options: SAMEORIGIN`, so a page of another
origin cannot frame the application. A content handler that sets its own
`Content-Security-Policy` header sends it as a second header, so the framing
policy stays in force.

The one exception is a hosted guest's frame surface in region mode: it sends
`frame-ancestors` with the one host page origin that its host named over the
host channel, and no `X-Frame-Options`
([hosted windows in a region](#hosted-windows-in-a-region)).

Add a Content-Security-Policy for your pages' scripts as a defence in depth
against injected script. Set `RaxDesktopHostOptions.ContentSecurityPolicy`
(Views on Desktop), `RaxViewHost.ContentSecurityPolicy` (WPF),
`DesktopSurfaceOptions.ContentSecurityPolicy` (a Desktop surface) or
`AssetRoutingOptions.ContentSecurityPolicy` (Runic Artifex Assets adapters); each is
sent with HTML responses. New `rax-app` projects set one outside
`Development`:

```text
default-src 'self'; script-src 'self'; object-src 'none'; base-uri 'self'; frame-ancestors 'none'
```

A host page that shows guests as components also admits the guests' origin
([components in a host page](#components-in-a-host-page)). A host page that shows
a guest's window in a region allows the frame with `frame-src http:`: the frame
comes from `[::1]`, which a CSP host source cannot name
([hosted windows in a region](#hosted-windows-in-a-region)).

`script-src 'self'` covers the Bridge on every host, in embedded WebViews and
installed browsers alike. Runic Artifex's bridge and bootstrap scripts and the Bridge
WebSocket come from the page's own origin, Bridge calls are data, and since
0.11.0 the Views Bridge's state also arrives as data that the served bridge
script parses with `JSON.parse`, without evaluating script. In embedded
windows the credential arrives in a document-start script, which page policies
do not block. The policy blocks inline, foreign and evaluated scripts
(`eval`, `new Function`). Leave `'unsafe-eval'` out unless something else
needs it:

- `DesktopSurface.ExecuteJavaScriptAsync` evaluates its script in the page
  with the `Function` constructor. Under a policy without `'unsafe-eval'` it
  fails with `InvalidOperationException`. It is meant for tests and
  diagnostics.
- On CS-WebUI, an application's own `RunJavaScript`/`ExecuteJavaScript` calls,
  and WebUI's `SetSize`/`SetPosition` while a browser window is connected,
  evaluate script and need `'unsafe-eval'`. CS-WebUI serves `SetRootFolder`
  files without headers of its own, so give such a page a
  `<meta http-equiv="Content-Security-Policy">` policy; a `<meta>` policy cannot
  carry `frame-ancestors`. Keep any copy of the CS-WebUI client (`rax-views.js`)
  that the application keeps itself current: a copy from before 0.11.0 receives
  no state under any policy.

`'self'` matches the same-origin `ws:` connection of the Bridge in current
WebView2, WKWebView, WebKitGTK, Chromium and Firefox. An older WebKitGTK that
does not needs `connect-src 'self' ws://127.0.0.1:*`.

The policy does not cover development. A development server is another
origin, and Vite's development client needs inline scripts and styles and its
own WebSocket, so `rax-app` projects send no policy in `Development`
(`dotnet rax dev`). Allow a development server only in development builds.
Frameworks that emit inline scripts need their own CSP support: the SvelteKit
starter uses `kit.csp` hash mode, and the Angular starter allows inline styles
and turns off critical-CSS inlining. Check the policy in each WebView you ship
on.

## Permissions

Sensitive WebView permissions stay denied unless the window opts in with
`DesktopWindowOptions.AllowedPermissions`. `MediaCapture` grants camera and
microphone to the presented origin only, in WebView2, WKWebView and WebKitGTK
windows; a browser fallback opens without it, and an explicitly selected
Chromium-based browser asks the user. Request only the grants a window needs, and
ask for capture before showing frames of other origins. See the
[Desktop README](../packages/dotnet/RunicArtifex.Desktop/README.md) for the
diagnostics that report grants a presentation cannot apply.

## Release builds

- **Developer tools** in an embedded window (F12, Inspect Element, Safari's Web
  Inspector) are available only when `DOTNET_ENVIRONMENT` (or else
  `ASPNETCORE_ENVIRONMENT`) is `Development`
  ([links, new windows, downloads and developer tools](../packages/dotnet/RunicArtifex.Desktop/README.md#links-new-windows-downloads-and-developer-tools)).
- **Engine debugging endpoints** are separate. A variable in the process's
  environment can open one whatever the developer tools setting says:
  `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS` (`--remote-debugging-port`) for
  WebView2, `WEBKIT_INSPECTOR_SERVER` or `WEBKIT_INSPECTOR_HTTP_SERVER` for
  WebKitGTK. They are the engine's, not Runic Artifex's: `DesktopWebContentPolicy.DevTools`
  does not close WebKitGTK's and is not documented to close WebView2's.
  Outside Development the GTK 3 and GTK 4 hosts remove both WebKit variables
  from the process's environment before they create their first web view, and
  the WebView2 host removes `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS` before it
  creates its WebView2 environment. So a release started with one of them set
  opens no debugging endpoint and passes the variable on to none of the
  processes it starts later. The whole WebView2 variable goes, since its other
  switches can open debugging or extension access too. Arguments that the
  application passes itself (`DesktopWindowOptions.BrowserArguments`) are not
  changed. See
  [the browser's developer tools per engine](debugging.md#the-browsers-developer-tools-per-engine).
- **CS-WebUI's DevTools Protocol port** is Runic Artifex's own switch, not the
  engine's: RunicArtifex.Desktop (since 0.22) and the CS-WebUI host (since 0.23,
  #1221) add `--remote-debugging-port` to an installed Chromium browser's
  command line only in Development, when `RAX_WEBUI_REMOTE_DEBUGGING_PORT`
  asks for it, and only in an untrimmed build. Outside Development the
  variable is ignored, so a build started with it opens nothing unless it also
  runs in Development: the gate is the environment, not the build
  configuration. A `--remote-debugging-port`, or `--remote-allow-origins`, in
  the application's own `BrowserArguments` or CS-WebUI custom parameters
  (`WebUiWindow.SetCustomParameters`) applies in every environment; do not
  ship either.
- **Failure detail** (exception type, message and stack) reaches the page only in
  Development, or when a window sets `IncludeFailureDetail`. Detail can contain
  paths and application data; do not enable it for a distributed build
  ([failure detail in development](../packages/dotnet/RunicArtifex.Application.Views/README.md#failure-detail-in-development)).
- Do not ship with `DOTNET_ENVIRONMENT=Development`, and ship without debug
  symbols.

## Development server

`dotnet rax dev` serves the application's entry page from a frontend
development server on a free loopback port. On a shared machine, another user
could bind that port first. Since 0.11, `dev` gives the server a random value
for each start and accepts the server only when it answers with that value, so
another process's page is never served as the application's entry.
`@runic-artifex/vite-plugin-rax` answers it; every frontend that
`dotnet new rax-app` generates, including SvelteKit and Angular, is set up
for it. A project without the plugin, for example one created before 0.11, is
not checked: `dev` then relies on the server exiting when its port is taken.
Add the plugin as the
[`dotnet rax dev` documentation](../tools/RunicArtifex.Tool/README.md) describes
for your frontend.

The development pages that `dev` writes into the output's `www/` load their
script from that loopback port. Once `dev` has stopped, another local process
could bind the port and serve the application script to a Window started from
that output without a build. Since 0.23, `dev` replaces those pages when it
stops with a page whose content security policy refuses every script and
request; the next build copies the frontend's pages back. A `dev` killed by
force, which cannot run its stop, leaves its pages until the next build:
build before you run the output after such an end.

The development server is not a boundary against other users of the same
machine. Loopback admits every local account, and Vite serves the frontend
sources to any of them. Runic Artifex's development endpoints add little to that: the
reads are judged by address, not by account. The actions that change something
check the account on Linux: `/__rax/open` and Runic Artifex Translations' in-page
editing write route accept a loopback client only when its socket belongs to
the account that runs the server. macOS and Windows offer no such check to an
unprivileged process, so there any local account that reaches the server can
open a listed file in your editor and write translation sources. On a shared
machine, run the dev server only for projects that the other accounts may see
([vite-plugin-rax, "Security"](../packages/web/vite-plugin-rax/README.md#runic-artifex-inspect-from-another-machine)).

Since 0.22, a Window under `dev` with a Vite or Angular development server falls
back to the server for what its own origin cannot serve. Its origin serves only
`www/`, so a file that the page builds a URL to at run time, such as
`<img src="brand/logo.svg">`, would otherwise 404 (#1085).

- **Forwarding.** A Desktop Window forwards a `GET` or `HEAD` that
  neither `www/` nor the application's `Resources` answer to the server, and
  serves the answer from its own origin.
- **Redirects.** A path on the Window's listener outside every Window's own
  path, such as the Vite DevTools dock's `/__devtools/`, gets a redirect to
  the same path on the server instead. A CS-WebUI Window redirects whatever
  its folder lacks. WebUI's own redirect from `/` or a folder to its index
  file keeps the query string since CsWebUi 2.5.0-beta.4.11 (cs-webui#33,
  webui-dev/webui#729).
- **When.** Only in the `Development` environment, only with the address that
  `dev` passes (`http://127.0.0.1:<port>/`, never `localhost`), and only when
  the Window serves its build folder, not the embedded frontend archive. A
  trimmed or NativeAOT publish contains no fallback: the
  `RunicArtifex.Application.DevelopmentServerForwarding` feature switch is off there,
  and the trimmer removes the code. Only the publish turns it off; a build of a
  project that sets `PublishAot` or `PublishTrimmed` keeps the fallback. The
  gate is the process environment, not the host's `IHostEnvironment`: an app
  started with `--environment Production` but with `DOTNET_ENVIRONMENT=Development`
  in its environment still forwards.
- **What is admitted.** Requests from a loopback peer that names a loopback
  `Host`, and only same-origin or user-initiated fetches
  (`Sec-Fetch-Site`): another site's page and another machine get 404, and a
  DNS-rebinding page (a `Host` that is not loopback) gets 421. On CS-WebUI, WebUI's single-client cookie and a
  window that listens on loopback only stand for these checks.
- **Which targets.** A target is built from the server's address and a plain
  path: no empty, `.` or `..` segment, and no encoded or literal slash or
  backslash. It then has to keep the server's host, port and base path, so
  nothing is fetched from, or redirected to, another host.
- **Which endpoints.** A path whose first segment starts with `__` or `@` names
  one of the server's endpoints, such as Vite's `/__open-in-editor`,
  `/@fs/`, or vite-plugin-rax's `/__rax/sources` and `/__rax/state`.
  Those judge the browser's `Origin` and `Sec-Fetch-Site`, which a forwarded
  request does not carry, so none of them is forwarded. Only the dock's
  `__devtools` and `__devtools-assets` are redirected, at the root, where the
  browser itself asks the server; the dock's `/__devtools/embedded.js` is
  answered with a one-line module that imports it from the server.
- **What is not sent or passed on.** No cookies, credentials or `Origin` go to
  the server. Its redirects are not followed, and only successful answers
  return, with their type, cache headers and `nosniff`, up to 256 MiB and two
  minutes. WebSockets are not forwarded; Vite's client and the dock connect to
  the server themselves.

Another local process that learns a Window's random path reads through it what
it could read from the server directly, as described above.

On Linux, `dev` also opens two debugging endpoints for the Window's WebKitGTK
pages, as the
[`dotnet rax dev` documentation](../tools/RunicArtifex.Tool/README.md#debug-the-pages-javascript-on-linux)
describes. Both listen on loopback only, and both can script the Window's page
and its Bridge:

- **Runic Artifex's CDP adapter (port 9222).** It refuses requests that carry an
  `Origin` or a `Host` that is not an IP address or `localhost`, so web pages
  in a browser cannot reach it. Loopback admits every local user, so `dev`
  also closes each connection whose other end belongs to another user. It
  finds that user in `/proc/net/tcp` and reports the refusal in a `[dev]` line.
  The adapter connects only to a WebKit inspector port whose listener belongs
  to the same user, and `dev` warns when another user holds 9222.
- **WebKit's `inspector://` server.** It belongs to WebKit, so `dev` cannot
  filter its clients. Any local user can connect to it, also while a debugger
  is attached: WebKit serves one client and lets a new one take its place
  (WebKitGTK 2.54). Runic Artifex's CDP adapter then detaches the debugger and sends
  nothing more, but a replaced client of WebKit's own, such as GNOME Web's
  `inspector://` page, can crash the Window when it sends again.

Since 0.22, on every operating system, a CS-WebUI Window's installed Chrome
or Edge can open its Chrome DevTools Protocol endpoint, so an IDE's JavaScript
debugger can attach to the page
([CS-WebUI pages in a JavaScript debugger](debugging.md#cs-webui-pages-in-a-javascript-debugger)).
It opens only when an IDE asks: `dotnet rax dev --debug-endpoint`, which
an IDE passes when it starts `dev`, `--no-window` for the Window the IDE starts, or the
template's `(CS-WebUI script debugging)` launch profile, on port 9225. A
terminal `dotnet rax dev` opens none. It is the browser's endpoint, so:

- **What it exposes.** Whoever connects controls the page completely: they
  run script in it and so call the Window's Bridge as you, read what it shows,
  navigate it, and read its cookies and storage. The browser profile is the
  Window's own, generated per run, so your everyday browser's data is not in
  it; on Desktop only the user can open it (mode 0700, on Windows an ACL
  that grants only the user and SYSTEM), and an application's `ProfilePath`
  replaces it. On
  CS-WebUI it is a new 0700 directory for the run, not WebUI's shared
  `.WebUI` profile: no other WebUI application joins that browser, and the
  Window deletes the profile when the browser exits.
- **Who can reach it.** Chromium binds it to 127.0.0.1, so other machines
  cannot. Since Chromium 111 it refuses WebSocket clients that send an
  `Origin`, so web pages in a browser cannot attach, and it answers `/json`
  only for a `Host` that is an IP address or `localhost`, against DNS
  rebinding. Any local process can attach, also another user's: unlike
  Runic Artifex's adapter on Linux, Runic Artifex cannot check the account of a connection
  to a port that the browser owns.
- **When it is open.** Only in Development, only with the variable, and
  while that window's browser runs. Runic Artifex never adds it outside Development.
  If the Window process crashes, its browser keeps the endpoint open until
  you close that browser window.
- **A fixed port** (9225) can be held by another user first. The Window then
  uses a free port and warns; it reports a fixed port only after
  `/json/version` answers on 127.0.0.1 and, on Linux, no other user listens
  there. On CS-WebUI, the browser process the Window started must also hold
  that listener (read from `/proc`, `GetExtendedTcpTable` or `lsof`). `dev --no-window` warns and lists 9225 as unavailable when something
  holds it. Attach to `127.0.0.1`, not `localhost`, which can resolve to
  `[::1]`.
- **The session file** (`debugEndpoints`) and `[dev] Debugging:` name the
  port. That is no secret: the endpoint has no credential, and a local
  process could find the port by trying.

On a machine that you share with other users, run `dev` with
`--no-debug-endpoint`, which opens none of these, and do not use the script
debugging profiles there. `--no-debug-endpoint` wins over `--debug-endpoint`.

`dotnet rax dev --browser` serves the Window's pages to a browser through a
proxy on port 9224
([the page in Chrome](debugging.md#the-page-in-chrome-dotnet-rax-dev---browser)).
Whoever it admits uses the Window as you do, Bridge included. Since 0.23
(#1187):

- **An origin for each session** (D077.15). The address is
  `http://<label>.localhost:9224/`, with 26 random lowercase letters and digits
  (130 bits) as the label, new for each `dev` run and the same across its
  Window restarts. So the pages, service workers, storage and cookie of an
  earlier session or another project, a script that a compromised npm
  dependency left behind for example, are another origin's and do not reach a
  later session's code, bootstrap or Bridge. Chromium browsers and Firefox
  resolve names under `.localhost` to the loopback interface themselves.
- **Both loopback addresses.** Chromium connects to `[::1]` first, and any
  local user can listen there. Since 0.23.0, `dev` listens on 127.0.0.1 and
  `[::1]` with the same rules, and takes a port only when it is free on both:
  when another program holds 9224 on either address, the address moves to a
  port free on both, and the `[dev] Browser:` line says so. The CDP adapter on
  Linux does the same, as a debugger told `localhost` may also try `[::1]`
  first. A system without IPv6 has no `[::1]` for anyone to take, and `dev`
  listens on 127.0.0.1 alone.

- **One browser, by a one-time code.** A request with the current code admits
  its browser, also from another site: the code page that `dev` writes is a
  `file:` document. The code is compared in constant time. The admitted browser
  gets a new cookie of `dev`'s (host-only, with no `Domain`; `HttpOnly`,
  `SameSite=Strict`, random per admission), and the code is replaced. The cookie takes over when that
  browser's next navigation, which the admission's page makes, presents it:
  then the previous browser's cookie ends and the proxy closes its open
  WebSocket connections. A request that only carries the code (a `file:` page
  that frames or opens the code page, for example) ends no admission.
- **Where the code and the label are.** In `dev`'s `[dev] Browser:` output, and
  in `obj/rax/dev-browser.html`, readable only by you: mode 0600 on Linux and
  macOS, an access list of your account alone with no inherited entries on
  Windows. `dev` writes it atomically, rewrites it after each admission and
  deletes it when it stops. The session file names that page, and lists the
  address with `*` for the label, because other users may be able to read it.
  The label is in no process argument and no other `dev` line; the Window gets
  it in its environment, which other users cannot read.
- **Every other request** needs the session's own `Host`,
  `<label>.localhost:<port>` (which also keeps out DNS rebinding), the admitted
  browser's cookie, no `Origin` other than the address's own, and a
  `Sec-Fetch-Site` of `none` or `same-origin` when it has one. A request to
  `127.0.0.1:9224`, `localhost:9224` or another label gets 403, which names no
  label. So a web page in a browser cannot reach the Window through it, and a
  local process without the label and the code or the cookie gets 403. On Linux
  the address also refuses connections of other users (`/proc/net/tcp`).
- **The label, the code and the cookie are bearer secrets.** Browsers do not
  scope cookies by port: the admitted browser sends `dev`'s cookie with every
  request to `<label>.localhost` on any port, and `SameSite=Strict` does not hold
  it back there (it is the same site). Someone who knew the label could get your
  browser to load `<label>.localhost` on a port of theirs, collect the cookie and
  replay it to 9224 from outside a browser, where requests carry no `Origin` or
  `Sec-Fetch-Site`. That is why the label is kept like the code. On Linux the
  peer check also refuses another user's replay; macOS and Windows cannot tell a
  loopback connection's user, so there the secrets alone keep other local users
  out.
- **What the Window admits.** `dev` tells the serve-only Window the address's
  origin (`RAX_APPLICATION_SERVE_ORIGIN`). Desktop admits that origin
  for its surfaces and connects their Bridge through the proxy; Runic Artifex's
  CS-WebUI host admits it at its upload endpoint. Each host takes the variable
  only in serve-only mode, not in a guest, and only as an `http` origin on
  `localhost` or one label under `.localhost`, with a port and nothing after it.
  The proxy passes `Origin` on unchanged, gives the Window its own `Host`, and
  keeps its own cookie out of what it forwards. On a Desktop page's Bridge
  socket it offers the Window no compression and replaces the Window's close
  command with the Bridge's token refusal, and it answers a Bridge socket of a
  Window that has gone with that refusal itself: the page reloads, and the new
  Window admits it as any page, with its own credential. A CS-WebUI page's WebUI
  connection goes to the Window's port directly, as before.

## Hosted application windows

A Desktop application can show another Desktop application's windows: the **host** starts the
**guest**, which serves its pages without a window of its own, and opens a native window of its own for each of the
guest's Windows. The two talk over the [Runic Artifex host protocol](../specs/desktop/host-protocol.md), which is
experimental (`RAXDESK103`). What Runic Artifex enforces:

- **Both sides opt in.** A guest can be hosted only through a code path of its own, reached by a parameter the
  application defines; Runic Artifex has no well-known flag or environment variable for it. A host starts a guest only by
  an explicit call.
- **The channel is the parent's alone.** The host passes a random nonce on the guest's standard input, and the guest
  passes a random key on its standard output: neither appears on a command line or in the environment. The guest's
  channel listens on loopback only, accepts one connection that proves both, and then stops listening. It refuses
  every upgrade that carries an `Origin` header, so no web page can reach it, and every `Host` that is not its
  loopback address. The host trusts the channel, and every answer to its `hello`, only after the guest proved that it
  knows the nonce, so a process that took the port of a guest that exited cannot pose as it. Connections that have not
  proved themselves get a few seconds and a small first message, and a new one replaces the oldest, so another local
  user cannot keep the host out by holding connections open; the host retries a connection that was closed.
- **Pages stay apart.** The guest's page binds to its own surface with a one-time launch code, as an installed
  browser does; the host injects no credential into it, does not admit its origin as one of its own and gives each
  guest session a data store of its own, not persisted, so the guest never receives the host's cookies. A guest's
  page shown in a region of a host page is admitted differently; see
  [hosted windows in a region](#hosted-windows-in-a-region).
- **The guest gets its own windows only.** The channel names windows by ids of the guest's own; it cannot list the
  host's windows, run script in the host's pages or navigate a hosted window away from its own origin. The host's
  policy (`IRaxHostedWindowPolicy`) can refuse or limit every request, and the protocol bounds message sizes, waiting
  requests, menus and dialogs.
- **No elevated guests, no orphans.** A guest refuses hosted mode when it runs elevated, or when it cannot show that
  it runs as the same user as its parent: it compares real and effective user ids on Linux and macOS and the token's
  user on Windows, also checking that its parent is not a newer process that reused a gone parent's id, and refuses
  when it cannot read its parent's. The one exception, the elevated pair, needs both sides to opt in; see
  [elevated hosts and guests](#elevated-hosts-and-guests). It exits when its host goes away and never shows a window of its own; the host
  ends the guest's process tree when it stops. On Windows that tree is a job object that ends with the host, also when
  the host crashes; on Linux and macOS a host that crashes leaves its guests to exit on the end of their standard
  input.
- **The guest gets no more than the host's own windows.** A guest's request for the camera and microphone is granted
  only as far as the host grants its own windows, unless the host's policy grants more.
- **Menus and dialogs: shown by the host, owned by the guest's window, with the guest's texts.** A guest's menus and
  context menus carry ids of the guest's own, never command ids: choosing an item only tells the guest which one, and
  an id names one item for the window's lifetime, so a click on a bar that the guest just replaced runs that item or
  nothing. A hosted window never shows the host application's own menus, and on macOS the host's About, Settings and
  Quit and its reserved shortcuts stay the host's. A guest's file dialogs and message boxes are the host's own
  dialogs, owned by the guest's window and closed with it; the host hands the guest the selected paths and keeps no
  access to them. A guest's context menu shows only in the active window, inside it, and the host bounds the rate of a
  window's menu requests and the dialogs a guest shows at once (`RaxHostedLimits`: 20 menu requests a second per
  window, one dialog per guest, by default).
- **Clipboard, links and files: the host's rights, the user's choices.** With `window-services/1` a guest uses the
  host's clipboard, monitors and launcher, which act with the host's rights. The clipboard holds what the user copies in
  every application, passwords included, so the host reads and writes it for a guest only while the user works in the
  guest's window: it is active, and not within two seconds after any of the guest's requests that can activate one of
  its windows, such as opening, presenting, maximizing or leaving full screen, closing an owned window, which activates
  its owner, or the end of one of its dialogs. A guest that brings its window to the front cannot use that focus to read
  what the user just copied, replace it or open links; the user's own later switch to the window, a choice in its native
  menu bar or in a context menu shown while the user worked in it, or a drop onto it gives it back. A shortcut of its
  menus does not, since a key the guest's page leaves unhandled runs it, and neither does an answer to the guest's own
  dialog or context menu. An activation the desktop deferred, such as macOS activating a window the guest presented
  only when the user next switches to the host, is the guest's too, however late it comes. The guest's windows,
  its first one included, therefore start guest-activated: a link the user clicks in a guest's fresh window is
  refused until the user switches to it. A host that started the guest at the user's request can set
  `RaxGuestStartInfo.UserStarted`, which makes the first activation of the guest's first window the user's; leave it
  off otherwise, since the guest chooses when it opens that window. Activations right after any guest's request count
  as a guest's, also for another guest's window, so one guest cannot hand another, or a second instance of itself, the
  user's activation; a host policy's own prompt counts as a guest's dialog. A write
  is also allowed within a second after the user left the window, for a copy that closes it. The host never tells a
  guest when the clipboard changes: a guest in the background cannot snoop on it or replace what the user copies
  elsewhere (threat T14). A guest the user works in can read what the clipboard holds, as any focused application can;
  a host that does not trust a guest refuses reads, or narrows writes to plain text, in
  `IRaxHostedWindowPolicy.ServiceAsync`, which also sees `RaxHostedServiceRequest.IsGuestActivated`. The host opens
  for a guest only `http`, `https` and `mailto` links and files the user gave it through the host (its open dialogs and
  drops, not a save dialog's destination, whose content the guest wrote), only while it is still the same file and only
  for the window the user works in, with the host launcher's own rules (no programs or scripts on Windows and macOS, no
  `mailto` attachments), at most five per ten seconds by default: a guest cannot start a program, open a settings page
  or flood the desktop with browser tabs unless the host's policy widens this (T15). The paths of a drop come from the
  host's platform, never from a page; the drop's target label and effect are routing hints (T16). `RaxHostedLimits`
  bounds a guest's clipboard and monitor requests (20 a second), its launches, its requests that can activate a window
  (2 a second after a burst of 3) and its announcements (2 a second after a burst of 5).
- **Screen reader announcements.** A guest's announcements speak through the host's window, so assistive technology
  attributes them to the host application. Only the window the user works in announces assertively, interrupting the
  screen reader; another window's announcements are polite, and their rate is bounded (T17). A host that does not trust
  a guest refuses or rewords them in `IRaxHostedWindowPolicy.Present`.
- **Appearance and locale.** A guest's pages show the host's appearance (contrast, forced colours, reduced motion, text
  scale) and follow its locale, which the host sends; they never read the guest process's own desktop settings.
- **What a guest can still word.** The guest chooses the titles, messages, details and button labels of its dialogs
  and the titles of its menus and items, and nothing marks them as the guest's: a message box titled "HostApp —
  Update required" with a single Install button, or a File item "Quit HostApp", looks like the host's own. On macOS
  (a sheet) and GTK 4 (no title) only the box's attachment to the guest's window tells. This is the residual spoofing
  risk of threat T5: a host that does not trust a guest marks or refuses its texts in its policy, such as with the
  guest's name before each dialog title (`IRaxHostedWindowPolicy.DialogAsync`, `Menu`), or refuses its message
  boxes.

What it means for the guest application: **any process of the same user** that knows the guest's parameter can host
it, see its pages and answer its dialogs, as such a process can already read its memory
([what Runic Artifex does not protect against](#what-runic-artifex-protects-and-what-it-does-not)). `RaxGuestOptions.AcceptHost`
filters hosts by name and version for the product's sake; it is not a security boundary. A host can forge what its
dialogs return and decide its windows' close, so a guest acts only on the files a dialog returned, as with its own
dialogs. A host should treat a guest like any other program it starts: start only the executables it chose, and keep
the policy's limits for guests it does not ship itself.

### Hosted windows in a region

With `region/1`, a host shows a guest's Window in a region of one of its own pages instead of in a window of its own:
the guest's page loads in a frame from the guest's own loopback origin
([regions](../specs/desktop/host-protocol.md#regions-region1)). What Runic Artifex enforces:

- **No script access either way.** The host page and the guest's page have different origins, so neither can read or
  script the other's document, address or storage. The frame's `sandbox` takes away top-level navigation, pop-ups,
  `alert` and `confirm`, and downloads.
- **A credential the host page never holds.** The guest admits its frame with a one-time frame launch code, which only
  the host's backend receives, over the channel, and with the frame token that the code redirects to. The token travels
  in the address's fragment, which never reaches a server or a `Referer`, and the guest's page removes it from the
  address at once. It admits one connected page at a time and dies when the region detaches; a spent code presented
  again revokes it. The host page can show the guest's page or keep it from loading, but never act as it (threat T21).
- **No cookies cross.** Frame admission uses no cookie. The guest serves the frame from the loopback family that the
  host page does not use, `[::1]` for a page on `127.0.0.1`, so the frame is cross-site to the host page: no cookie of
  the host page's origin reaches the guest, and Chromium and WebView2 run the frame in a process of its own (T22). A
  same-site frame would receive every cookie of the host page's origin, `HttpOnly` ones included. Where the other
  family is not available, such as without IPv6, an embedded host lets the guest fall back to the same family and logs
  a warning, since its web view profile holds only its own cookies; a browser host refuses, since the user's browser
  holds the cookies of other local applications.
- **Framing by the host's page only.** A frame surface allows framing (`frame-ancestors`) only by the origin that the
  host named over the channel. Another page, a rogue loopback server included, cannot frame the guest, and a guest
  still cannot frame its host's pages.
- **Focus stays the user's.** `present` brings the host window forward but never takes the focus from the host page.
  Focus that entered the region without the user's Tab or click, such as by the guest page's script, is the guest's:
  the clipboard and launches stay refused until the user moves the focus into the region (T20).
- **The host window's rules.** The guest's dialogs are owned by the host window. A guest shows no menu bar in a
  region. Files dropped onto the frame go to the guest, as `files-dropped` under the host's policy, never to the host
  page. The frame gets only the permissions that the host's policy granted the guest's Window, not the host window's.
- **What each side learns.** The host page learns the guest's title and document-edited flag, as the host's backend
  passes them on, and its region's state. The guest learns its region's size and scale and when the focus enters it,
  never the host page's content or the region's place in it.

What it means for applications:

- **Storage in a region is session-scoped.** A region's frame keeps `localStorage` and IndexedDB in the host window's
  web view profile or browser, partitioned under the host page's site, where they can outlive the session; window
  mode's data store per host session does not apply. Runic Artifex's page runtime uses `sessionStorage` only. Do not keep
  secrets in a guest's persistent storage.
- **Clickjacking is a residual (T19).** The host page can lay elements over the frame, make it transparent or move it
  under the pointer just before a click. For the host as a whole that gives nothing: a guest trusts its host as it
  trusts its own native dialogs (T7). A *compromised* host page, one with injected script or one that renders remote
  content, can however trick a click into an attached guest. It cannot attach a guest, which takes a code that only the
  host's backend receives. Do not embed guests in host pages that render untrusted content. A guest can guard a
  sensitive confirmation itself, such as with IntersectionObserver v2 visibility on Chromium. Runic Artifex adds no input
  guard.
- **Tokens in logs.** An engine's console message for a framing that `frame-ancestors` blocked can carry the frame's
  full address with its token. Runic Artifex's hosts forward no engine console messages; the page messages they do log, page
  errors (`client-errors/1`), have frame launch codes and frame tokens redacted, as do the guest's own logs. A token in a
  log is useless while its frame is connected, and it dies at detach.
- **Browser (serve-only) hosts.** A serve-only application can host guests and show their windows in regions of its
  pages, which run in the user's browser ([browser hosts](../specs/desktop/host-protocol.md#browser-hosts)). The rules
  above hold, and the frame must be cross-site. Its `frame-ancestors` names the origin with which the host page
  connected, which the host's surface admitted, so another tab or another local application's page can neither frame
  the guest's page nor open its connection, which also needs the frame token. What differs from a host's own web view:
  the guest's storage lives in the user's browser profile; browser extensions that may read loopback pages can read and
  script the guest's frame as they can any page; another local application's cookies that allow cross-site use
  (`SameSite=None`) on the other loopback name can reach the guest's frame surface, which ignores every cookie; and the
  host page can open the frame's address in a tab of its own instead of a frame, where it still cannot read or script
  the guest's page. The guest gets no dialogs, menus or window services there, and **an elevated guest refuses a
  browser host's page**.
- **Elevated guests admit elevated peers only.** An elevated guest admits connections to every one of its listeners,
  its channel, its page surfaces and its frame and component surfaces, only from loopback peer processes that run
  elevated. An installed browser, or another process of the user that does not run elevated, then cannot render or
  drive the elevated guest's page, also with a code or token it obtained (T23). The guest looks up each connection's
  process before it reads the request and closes a refused one without a response (event 2029,
  `elevated-peer-refused`): on Windows the owning process of the connection, held open while its token is read, and on
  Linux the socket's owner, which must be root. On macOS, where Runic Artifex cannot look up a connection's process, an
  elevated guest refuses region mode, and its other listeners keep the elevated pair's protections without the check.
  Residual: on Windows a process that inherited or was handed a socket from an elevated process passes, as that
  process chose to; Windows services that run as SYSTEM or another service account pass too, since they have High
  integrity or above.

### Components in a host page

With `region-component/1` (**trusted component mode**), a region shows a guest's Window as a component in the host
page's own document instead of in a frame: the host page loads the guest's component module, built by the `component`
target of `@runic-artifex/vite-plugin-rax`, and the guest's Views render with the host page's theme and layout
([component mode](../specs/desktop/host-protocol.md#component-mode-region-component1)). Most of what frame mode holds
does not hold here, by design:

- **One realm.** Host page and component share one JavaScript realm. The guest's code can read and change the host
  page, use its Bridge as the page does, patch its globals and use every permission the host page has. The host page
  can read the component's state and holds its token, so it can act as the guest's page. A shadow root separates
  styles, not code (T24).
- **Both sides opt in.** The guest's application allows it per host with `RaxGuestOptions.AllowComponentEmbedding`,
  and the host's policy decides it per window with `RaxHostedWindowDecision.EmbedComponent`. Without either, the
  window can still show in a frame. Both filters read what the other side says about itself: they choose products, they
  do not authenticate them. **Embed components only of applications of your own vendor**, whose code you would ship in
  your own page.

What Runic Artifex still enforces:

- **The token reaches the host's page alone.** The guest mints a component token for each attach and sends it only
  over the authenticated host channel. The host passes it only to the page that declared the region. It is never in a
  URL and dies when the region detaches or attaches again.
- **Origin and token.** The guest admits the component's WebSocket only with the host page's origin as `Origin` and the
  token as its subprotocol, one page at a time. A browser cannot forge `Origin`, so another page, such as another local
  application's page in your browser, cannot connect as the component even with a leaked token. A process that is not
  a browser can send any `Origin`, but needs the token (T25).
- **CORS for the host page alone.** The guest serves its component build, and its blobs and uploads, cross-origin only
  to the host page's origin, and only while the component is attached (T26). A blob URL embedded with no CORS, as by an
  `<img>`, works by its URL alone while attached: the URL is a capability, as in a window.
- **No guest script, no navigation.** The component's connection never runs script that the guest sends and never
  navigates the host page.
- **Elevated guests.** An elevated guest offers component mode only with elevated-peer admission on its listeners
  (event 2029 for a refused peer); on macOS, where Runic Artifex cannot check peers, it refuses component mode.

What it means for applications:

- **Content-Security-Policy.** The host page must allow the guest's origin for scripts and connections. Runic Artifex serves an
  embedded host's components from `127.0.0.1` on a port that changes with each run, so a host page's policy adds
  `http://127.0.0.1:*` to `script-src` and `ws://127.0.0.1:*` to `connect-src`:

  ```text
  default-src 'self'; script-src 'self' http://127.0.0.1:*; connect-src 'self' ws://127.0.0.1:*; object-src 'none'; base-uri 'self'; frame-ancestors 'none'
  ```

  That admits any local server's scripts, not just the guest's, should the page ever run injected script: weigh it
  as the cost of component mode, and keep such host pages free of untrusted content. A component served from the host
  page's own site receives the cookies of the host page's origin with its connection, which an embedded host's profile
  holds only of the host itself. A browser host's components come from `[::1]`, which a policy can admit only with
  `http:` and `ws:`, since CSP sources cannot name an IPv6 address; prefer frame mode there.
- **Prefer frame mode** for a guest of another vendor, for a guest the user installs separately, and for a host page
  that renders remote or user content.

### Appearance in a region

With `region-appearance/1` (0.19), a host gives a region window an appearance of its own, such as a wizard step in the
design the user picked: members that replace the host's desktop values for that window's pages
([appearance in a region](../specs/desktop/host-protocol.md#appearance-in-a-region-region-appearance1)). What Runic Artifex
enforces:

- **Only the host's application sets it.** The override comes from the host's backend, over the authenticated channel
  (`RaxHostedRegionOptions.Appearance`, `RaxHostedRegion.SetAppearanceAsync`). No page message sets or changes it:
  a compromised host page cannot restyle a guest (T29), and the guest cannot send an override back.
- **One window.** The guest applies it to that region window's pages only, a component's included. The guest's other
  Windows, the windows the region window owns and the host's own pages keep the desktop's appearance.
- **Bounded values.** `textScale` is from 0.5 to 4 and colours are `#rrggbb`; the guest reads any other value as the
  desktop's (T27). A host can still choose an unreadable palette, as it can lay out the frame badly: a guest trusts its
  host (T7).
- **What each side learns.** The host page receives only the override's colour scheme, which its own host chose, to
  set the frame's `color-scheme`. Desktop members merged with the override follow the locality rule: a guest that
  pushes `null` for pages other computers can reach keeps them `null` (T28).

What it means for applications:

- **Style from the appearance, not media queries.** `prefers-contrast`, `forced-colors` and `prefers-reduced-motion`
  cannot be set on a frame from outside, and whether a frame's `prefers-color-scheme` follows its `color-scheme` is best
  effort until it is recorded for every engine. A guest page reads its appearance from the Views appearance store, which
  takes the host-decided members over the engine's, and maps it to hooks of its own, such as a `data-contrast`
  attribute. Runic Artifex sets none on the guest page's root. A component's media queries are the host page's.
- **Forced colours win.** A desktop that forces colours keeps forcing them in the frame, whatever the override says,
  since the engine paints them.

### File access

File access is not handed over: a guest receives the paths the host's dialog returned, not the host's access to them,
and opens them with its own rights. Where the operating system grants access through its picker, a sandboxed host or
guest (an App Sandbox on macOS, a Flatpak or Snap on Linux) can receive paths it cannot open, or a host can return
paths that only it could open; the guest then reports the error of the open. Run hosts and guests that use dialogs
unsandboxed, or with the same file access.

### Elevated hosts and guests

Administrative tools whose host and guest both need administrator rights, such as an installer that hosts a check
tool, can opt into the **elevated pair**: the host sets `RaxGuestStartInfo.AllowElevatedGuest` and the guest
`RaxGuestOptions.AllowElevatedHost`. A guest started by an elevated process inherits its elevation. What Runic Artifex
enforces:

- **Only this pair.** An elevated guest is hosted only when its parent process, the one that started it and not a newer
  process that reused its id, runs as the same user and runs elevated itself: on Windows its token is elevated or has
  an integrity level of High or above, on Linux and macOS its effective user id is 0, and on Linux its capability
  sets hold every capability the guest holds. The guest reads this from its parent's token, user ids and capability
  sets; the offer's opt-in only says that the host allows it, and never counts as evidence. An
  elevated guest without its own opt-in, or whose host did not allow it, refuses with `guest-elevated` as before; one
  whose parent does not run elevated refuses with `guest-elevated-host-not-elevated`; one whose parent is another
  user, or cannot be read, with `guest-other-user`. The guest logs the accepted pair as event 2025.
- **Linux capabilities count.** On Linux a guest that holds capabilities without running as root, a non-empty
  effective or permitted set (`CapEff`, `CapPrm` in `/proc/self/status`) from `setcap` or ambient capabilities, runs
  elevated too and refuses with `guest-elevated`. The pair needs a root parent, so such a guest is never hosted; run it
  without capabilities, or as root in an elevated pair.
- **Only an elevated host.** A host that does not run elevated cannot allow an elevated guest: the start fails with
  `host-not-elevated` before any process starts. The host starts an elevated guest only from a fully qualified path,
  never by looking it up in `PATH` or the current directory.

What the user's processes that do not run elevated can still do, and what they cannot:

- **Read the pair's secrets: no.** The nonce, the channel key and the Windows' launch codes travel only on the pipes
  between the two elevated processes and over the authenticated channel. On Windows a process of Medium integrity
  cannot read the memory of a High-integrity process or duplicate its handles, and UIPI keeps it from sending most
  window messages or input to the elevated windows. On Linux and macOS a process that does not run as root cannot
  trace a root process or read its memory, open file descriptors or environment; it can still see its command line
  and that it runs, so never pass a secret there.
- **Reach the guest's listeners: yes, without effect.** Any local process can connect to the guest's loopback channel
  listener and its surfaces. The channel refuses a connection without the key and the host proof, and stops listening
  once the host connected; a surface admits only the client that used a launch code, and on Linux refuses another
  user's process outright. Such a process can occupy the channel's unauthenticated connections until the host
  connects, as another user can (threat T12).
- **See and copy: yes.** It can capture the screen the elevated windows draw on and read the clipboard, which the host
  serves the guest as for any guest.
- **Become the host through a launcher: only with the user's consent.** The guest checks who its parent is, not where
  its standard input and output lead. An elevating launcher that relays another process's pipes, such as `sudo` in a
  pipeline on Linux and macOS, or Windows `sudo` in inline mode, makes the launcher the elevated parent and the
  unelevated process at the other end of the pipes the host. Starting it takes the user's authentication, as any
  elevation does.
- **Replace what the host starts: only if the location allows it.** The elevated guest runs whatever the executable,
  and the libraries its runtime loads from its directory, contain. Install host and guest where only administrators or
  root can write, such as `Program Files` or a root-owned directory, never in the user's profile, `Downloads` or a
  temporary directory: a process that can replace the guest's files runs code with the guest's rights. Runic Artifex checks
  that the path is fully qualified, not who can write to it.
- **Read the guest's pages in the host's web view: as far as the engine prevents it.** The elevated host's web view
  starts its processes from the host's token; the engine's own sandboxed processes, such as WebView2's renderers, run
  with fewer rights than the host, and how far the operating system keeps unelevated processes out of them is the
  engine's design, not Runic Artifex's.

## CS-WebUI windows

`RunicArtifex.Application.Views.CsWebUi` adds no admission of its own. Who can connect
to a CS-WebUI window is decided by native WebUI: its local server, the token it
writes into `webui.js` and its single-client default. That default admits the
first local client that loads the window's page. A local process that reaches
the window's port before the browser does, on a shared machine also another
user's process, becomes the window's client: it receives the page, WebUI's
authentication cookie and the `webui.js` token, so it can call the window's
Bridge, and WebUI refuses the browser's page. `SetPublic(true)`,
serve-only mode (`RAX_APPLICATION_SERVE_ONLY=1`), multi-client configuration
and your own WebUI build are security decisions. A window that serves an
embedded frontend through a file handler keeps WebUI's authentication cookie on,
which WebUI otherwise turns off for the whole process. Runic Artifex does not review native
WebUI's admission; for untrusted content or shared machines, prefer Desktop
([CS-WebUI security](../packages/dotnet/RunicArtifex.Application.Views.CsWebUi/README.md#security)).
In Development, `dotnet rax dev` and the template's script debugging profile
open the browser's DevTools Protocol endpoint on loopback
([development server](#development-server)).

## Frontend packages and packed assets

- **Lock files.** By default the build installs frontend packages only from a
  lock file ([`RAXBRIDGE026`](diagnostics.md#raxbridge026)); commit it, and commit
  `packages.lock.json` for NuGet.
- **Packed assets are public.** Every file of the frontend build output that the
  asset packer includes ships to every user, and anyone can read it. Keep
  secrets out of the frontend: `.env` values that the bundler inlines, keys and
  source maps you do not want to publish. The
  [packer README](../tools/RunicArtifex.Assets.Packer/README.md) lists what it leaves
  out by default; exclude more with `RaxAssetsDistExclude`, and check what an
  archive contains before you ship it.
- **Keep the lock file current.** A new application starts from the template's lock
  file, after which its dependencies are yours to update. Applications created
  from the 0.24.0 template resolve `cross-spawn` 7.0.x, which has published
  advisories (GHSA-w3gc-668g-rf8f, GHSA-m6qr-m48x-3xhh, GHSA-ghv9-86vm-4v8m);
  update it to 7.1.1 or later with your package manager (`npm update cross-spawn`,
  `pnpm update cross-spawn` or `bun update cross-spawn`). Templates from 0.25 on
  ship 7.1.1.

## What Runic Artifex protects, and what it does not

Runic Artifex protects:

- the Bridge from clients other than the window's own page: other local users,
  other browser tabs and sites, and the network, with the defaults above;
- the ViewModel from oversized and malformed Bridge input;
- embedded windows from navigating away from the application, opening new
  WebView windows, downloading and exposing their developer tools or an
  engine debugging endpoint that the environment asks for in Release (see
  [release builds](#release-builds));
- platform calls from unsafe arguments: link schemes, `mailto` attachments,
  executable file types (best effort) and undeclared privileged programs.

Runic Artifex does not protect against:

- malware running as the same user, which can read the process's memory, its
  files and the session credential;
- script injected into your own page, which acts with the page's Bridge access
  (validate inputs and add a Content-Security-Policy);
- a compromised dependency of your application or its build;
- vulnerabilities of the WebView, the browser or the operating system; keep
  WebView2, WebKitGTK and browsers updated;
- options that relax a default, such as network exposure or multiple clients;
- signing, notarizing and distributing your application, which the application
  owns.

Runic Artifex's own packages carry build-provenance attestations; see
[verifying releases](../SECURITY.md#verifying-releases).
