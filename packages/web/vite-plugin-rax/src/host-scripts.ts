// The Runic Artifex hosts serve these classic scripts from the web root: CS-WebUI and
// Runic Artifex Desktop serve webui.js and rax-desktop.js, and the host packages copy
// their client scripts into www/, the referenced host's also as the
// host-neutral rax-views.js. Vite cannot bundle them.
const hostScriptNames = new Set([
  "webui.js",
  "rax-desktop.js",
  "runic-cswebui.js",  // rax-rename: keep (the host-named copies removed in 0.23)
  "runic-desktop-views.js",  // rax-rename: keep
  "rax-views.js",
]);

// The native desktop hosts (Rust and C++) serve their bridge bootstrap at this route of the page's origin, one route
// for every page rather than a file of the web root (specs/desktop/native-bridge-wire.md, "The bootstrap"). Vite cannot
// bundle it either. It stays root-relative, so every page loads it as a script of its own origin, as the host's fetch
// rules require.
const nativeBridgeBootstrapRoute = "/_rax/bridge.js";

const scriptTag = /<script\b([^>]*)>/gi;
const sourceAttribute = /(\ssrc\s*=\s*)(["'])([^"']*)\2/i;
const moduleType = /\stype\s*=\s*(["']?)module\1(?=[\s>/]|$)/i;
const ignoreAttribute = /\svite-ignore(?=[\s=>/]|$)/i;

/**
 * The relative prefix from an HTML document to the web root: `./` for a page
 * at the root, `../` for `pages/settings.html`. Desktop serves each
 * window below its own path, so the prefix is relative rather than `/`.
 */
export function webRootPrefix(documentPath: string): string {
  const depth = documentPath.replaceAll("\\", "/").split("/").filter((segment) => segment !== "").length - 1;
  return depth <= 0 ? "./" : "../".repeat(depth);
}

/**
 * Points the host scripts of one page at the web root, whatever folder the
 * page is in. `webui.js`, `./webui.js`, `/webui.js` and `../webui.js` all name
 * the root file. The native hosts' bootstrap stays at its route of the page's
 * origin: `/_rax/bridge.js`, `./_rax/bridge.js` and `../_rax/bridge.js`
 * all become `/_rax/bridge.js`. With `ignore`, the tags also get
 * `vite-ignore`, so the Vite build leaves them alone instead of warning that
 * they cannot be bundled.
 */
export function rewriteHostScripts(html: string, documentPath: string, ignore: boolean): string {
  const prefix = webRootPrefix(documentPath);
  return html.replace(scriptTag, (tag: string, attributes: string) => {
    if (moduleType.test(attributes)) return tag;
    const source = sourceAttribute.exec(attributes);
    if (!source) return tag;
    const url = hostScriptUrl(source[3] ?? "", prefix);
    if (url === undefined) return tag;
    let rewritten = attributes.replace(sourceAttribute, (_match, before: string, quote: string) =>
      `${before}${quote}${url}${quote}`);
    if (ignore && !ignoreAttribute.test(rewritten)) rewritten = ` vite-ignore${rewritten}`;
    return `<script${rewritten}>`;
  });
}

// Where a script URL that names a host script points: the web root's file, or the bootstrap's route. Only `.`, `..`
// and empty segments may come before the name, so `lib/webui.js` and `lib/_rax/bridge.js` are the page's own, and
// so is `//_rax/bridge.js`, a script of another host.
function hostScriptUrl(url: string, prefix: string): string | undefined {
  const segments = url.split("/");
  const name = segments.pop() ?? "";
  let target: string;
  if (hostScriptNames.has(name)) target = `${prefix}${name}`;
  else if (`/${segments.pop()}/${name}` === nativeBridgeBootstrapRoute && !url.startsWith("//")) target = nativeBridgeBootstrapRoute;
  else return undefined;
  return segments.every((segment) => segment === "" || segment === "." || segment === "..") ? target : undefined;
}
