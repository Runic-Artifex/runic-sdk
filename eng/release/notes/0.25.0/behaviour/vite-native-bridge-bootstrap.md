- **vite-plugin-rax keeps the native hosts' bridge bootstrap at `/_rax/bridge.js`.** A page of the Rust or C++
  desktop host loads `<script src="/_rax/bridge.js"></script>`
  ([the native hosts' bridge wire](../../../specs/desktop/native-bridge-wire.md#the-bootstrap)). `vite build` no longer
  warns that the tag can't be bundled, and the plugin keeps it at the root of the page's origin from every page, in the
  build and while serving, also with base `./`: `../_rax/bridge.js` and `_rax/bridge.js` become `/_rax/bridge.js`,
  as `webui.js` points at the web root. The host answers the route itself under `rax dev`, also with `--browser`.
