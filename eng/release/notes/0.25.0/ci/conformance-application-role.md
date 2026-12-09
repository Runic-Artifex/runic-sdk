- The host conformance corpus (`host/1`) has an `application` role for the host side of a desktop application
  (D089.11, D089.12): the upload endpoint over HTTP (origin, token, 413 before the body, 408, 410 when the window
  closes, the connection after a refusal, the answer's framing headers), an appearance change reaching a connected
  page, a page error reaching the host's log, and a `dev-profile` set for the development host profile (its lines,
  the stop by standard input, the development server's forwarding rules, the inspector variables). The driver plays
  the development tool, the page over `webui-compat/52f9e75` or the native hosts' `native-bridge/1`, and the
  development server; `bun run conformance dotnet-desktop` runs them for Runic Artifex Desktop.
