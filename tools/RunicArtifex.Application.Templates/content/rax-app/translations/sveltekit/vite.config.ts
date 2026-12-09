import { defineConfig } from "vite";
import { sveltekit } from "@sveltejs/kit/vite";
import { raxAdapter } from "@runic-artifex/sveltekit";
import { DevTools } from "@vitejs/devtools";
import { rax } from "@runic-artifex/vite-plugin-rax";
import { raxTranslations } from "@runic-artifex/vite-plugin-rax-translations";

export default defineConfig(({ command }) => ({
  plugins: [
    // The Runic Artifex adapter prerenders the page into dist/, the folder the Views build copies to www/. SvelteKit
    // writes relative asset URLs, so the page is relocatable: Runic Artifex Desktop serves each window below its own
    // path. The page names no host, so one build runs on Desktop and CS-WebUI.
    // A production build adds a page policy that allows SvelteKit's inline start script by its hash; Program.cs
    // sends the rest of the Content-Security-Policy outside Development. The Views Bridge needs no
    // 'unsafe-eval': its state arrives as data. The development server adds none.
    sveltekit(command === "build"
      ? { adapter: raxAdapter({ out: "dist" }), csp: { mode: "hash", directives: { "script-src": ["self"] } } }
      : { adapter: raxAdapter({ out: "dist" }) }),
    // Runic Artifex development diagnostics for the client that src/hooks.client.ts loads, and lets `dotnet rax dev`
    // confirm that the development server on its port is the one it started. html: false, because SvelteKit renders
    // the page itself and warns about a transformIndexHtml hook.
    rax({ html: false }),
    // The Vite DevTools dock while Vite serves: the Runic Artifex panel shows each Bridge call with its C# handler and
    // opens it in your editor. vite build leaves it out. To turn the dock off, delete this line.
    DevTools(),
    // Compiles the catalog, translations/rax.json, with the RunicArtifex.Translations.Tool tool of the project's
    // .config/dotnet-tools.json into .rax/translations, and serves it as virtual:rax-translations/app with its types
    // in .rax/translations/virtual.d.ts. The development server compiles a changed, added or removed message again
    // and the page shows it, without a dotnet build.
    raxTranslations(),
  ],
}));
