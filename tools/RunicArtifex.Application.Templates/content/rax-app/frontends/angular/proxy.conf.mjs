// The Angular development server's proxy configuration (angular.json, serve target, proxyConfig).
// raxDevSessionProxy() answers /__rax/state, which lets `dotnet rax dev` confirm that the server on its port is
// the one it started, and /__rax/diagnostics, where the Runic Artifex development client that src/main.ts loads reports the
// page's Views failures: the server prints them to this terminal. For Runic Artifex Inspect (Alt+Shift+X in the page), it also
// answers /__rax/sources, /__rax/open and /__rax/handlers. Add your own proxy entries next to it.
import { raxDevSessionProxy } from "@runic-artifex/vite-plugin-rax";

export default {
  ...raxDevSessionProxy(),
};
