# The native hosts' bridge wire

The wire between a page and a native desktop host (the Rust host `runic-artifex-desktop` and the C++ host
`runic_artifex::desktop`) when the host carries the page's transport (`__raxBridge`, the
[host bridge](../application/README.md#host-bridge-page)) over a WebSocket of its surface. Like Runic Artifex Desktop's
`webui-compat` profile, it is private wire ([wire profile](wire-profile.md)): no application, page or frontend SDK
speaks it except through the host's own script. It is written down because the native hosts share it, so that they
stay alike, and because the development tooling (the Vite plugin, `rax dev --browser`) names its bootstrap route. Its
security rules are [page services](page-services.md#on-the-surfaces-websocket); this note adds the encoding.

**Routes in the 0.25 rename.** Through 0.24 the routes below were spelled `/_runic/…`. The 0.25 rename moved them to <!-- rax-rename: keep -->
`/_rax/…` (`/_rax/bridge`, `/_rax/bridge.js`), with no alias, together with the other `/_runic/` routes. <!-- rax-rename: keep -->

## The socket

- **Route.** `GET /_rax/bridge` with a WebSocket upgrade and no query. Any other request for the route is 404.
- **Subprotocols.** The page offers `rax-bridge.1` and `rax-secret.<secret>`, where `<secret>` is the window's secret:
  16 bytes from the operating system's random generator, written as 32 lower-case hexadecimal digits. An upgrade
  without `rax-bridge.1` is refused; one without `rax-secret.` offers an empty secret. The host selects `rax-bridge.1`,
  so the page's `protocol` never shows the secret.
- **Admission.** One `Origin` field that is the surface origin (in serve-only also the serve origin), and a secret that
  matches a serving window's, compared in constant time; otherwise 403. A socket admitted for a window that is closing
  or gone is closed with 1001.
- **Messages.** Text messages only; a binary message is malformed. The host reassembles a message of at most 4 MiB
  (4,194,304 bytes); a larger one closes the socket with 1009 (message too big). Below that limit, the producer's own
  input limit applies to the message it receives.

## Frames

Each WebSocket message is one frame: a head, one space, and a body.

| Direction | Frame | Meaning |
| --- | --- | --- |
| page → host | `<tag> <message>` | A request of the page's transport. `<tag>` is a decimal integer from 1 to 2⁵³−1 without leading zeros, unique among the page's pending requests; `<message>` is the transport's message. Another head is malformed, and the host drops the frame |
| host → page | `r<tag> <reply>` | The reply to the request with that tag |
| host → page | `p <push>` | A push of the producer |
| host → page | `a <politeness> <text>` | An announcement ([page services](page-services.md#announcements)): `<politeness>` is `polite` or `assertive`; the page's script adds `<text>` as a line of that live region. A host without announcements sends none |
| host → page | `x reload <path>` | A development reload ([development host profile](development-host-profile.md#development-variables)) to `<path>` |

The page's script ignores a frame whose head it does not know, and the host drops a malformed frame; neither closes
the socket for an unknown or malformed frame. Replies and pushes go only to their connection's socket.

**The reload path.** The page acts on `x reload <path>` only for an absolute path of the page's own origin: `<path>`
starts with `/`, its second character is neither `/` (`//other.example/x` is protocol-relative) nor `\` (browsers read
`/\host` as `//host` in `http` URLs), and resolving it against the page's origin keeps that origin, so a tab, carriage
return or line feed inside it, which the URL parser drops, cannot make it protocol-relative (`/\t/other.example` is
`//other.example`). It then replaces the document's location with it. Any other path is ignored. Only the host sends the
frame, and the [navigation lock](page-services.md#navigation-new-windows-and-external-links) would cancel another
origin anyway; the rule says what the frame means.

## Close codes and reconnecting

| Code | Sent by the host when |
| --- | --- |
| 1001 | The window closes, the host stops serving it, or a socket arrives for a window that is closing |
| 1009 | A message is larger than 4 MiB |

The page does not reconnect after 1001, and treats 1000 and 1008 as final too, although the host does not send them. It
does not reconnect when its socket never opened either: a refused upgrade (403) reaches the page as a close without an
`open` event, and a transport does not reconnect after a refusal
([page services](page-services.md#on-the-surfaces-websocket)). After any other close of a socket that opened, it opens a
new socket after 500 ms, which is a new connection of the same document: the page's pending requests fail, and the new
connection starts with `hello`.

## The bootstrap

`GET /_rax/bridge.js` answers a script with `Cache-Control: no-store`.

- **In a window.** While a webview presents the surface, the window's own document-start script installs the bridge
  with the window's secret, and the bootstrap is a comment without credentials. A page that names
  `<script src="/_rax/bridge.js">` works in a window and in a browser: in a window the script returns at once, since
  the bridge is installed.
- **In serve-only** it is the credential-bearing bootstrap of a browser page. It lists the surface origin and the serve
  origin, and each serving window's secret under its page path; `/dir/` and `/dir/index.html` name one path, and the
  first window of a path keeps it. The script picks the secret of `location.pathname` and connects to
  `location.origin`. A window that stops serving leaves the bootstrap. Since every window's secret is in one script of
  one origin, a document of that origin can read the others' ([page services](page-services.md#on-the-surfaces-websocket)).
- **Fetch metadata.** The credential-bearing bootstrap is refused with 403 and no body when `Sec-Fetch-Dest` is present
  and not `script`, whatever the `Referer`, or when `Sec-Fetch-Site` is present and not `same-origin` or `none`, unless
  the `Referer`'s origin is the serve origin. The `Referer` exception covers only the `Sec-Fetch-Site` check, as in
  [presentation host](presentation-host.md#security-policy), where a cross-site load is admitted by its referrer. A
  request without fetch metadata is served; its socket still needs the origin and the secret.

## The page's script

The host's script installs `__raxBridge` in the top-level document only, at
document start: it returns at once unless `window.top === window`, the document's origin is an admitted origin, and no
bridge is installed yet. It defines the global as neither writable nor configurable and keeps the socket and the secret
in its closure.
