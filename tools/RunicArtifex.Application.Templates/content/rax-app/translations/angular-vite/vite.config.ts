import { defineConfig } from "vite";
import angular from "@analogjs/vite-plugin-angular";
import { DevTools } from "@vitejs/devtools";
import { rax } from "@runic-artifex/vite-plugin-rax";
import { raxTranslations } from "@runic-artifex/vite-plugin-rax-translations";

export default defineConfig({
  // Relative asset URLs keep the published www folder relocatable, and Runic Artifex
  // Desktop serves each window below its own path. The page names no host, so
  // one build runs on Runic Artifex Desktop and CS-WebUI.
  base: "./",
  plugins: [
    // Compiles the Angular components ahead of time with tsconfig.app.json, and the tests with tsconfig.spec.json.
    // liveReload updates an edited component template in place. vite build checks no types: the build and typecheck
    // scripts run ngc for that.
    angular({ liveReload: true }),
    rax(),
    // The Vite DevTools dock while Vite serves: the Runic Artifex panel shows each Bridge call with its C# handler and
    // opens it in your editor. vite build leaves it out. To turn the dock off, delete this line.
    DevTools(),
    // Compiles the catalog, translations/rax.json, with the RunicArtifex.Translations.Tool tool of the project's
    // .config/dotnet-tools.json into .rax/translations, and serves it as virtual:rax-translations/app with its types
    // in .rax/translations/virtual.d.ts. The development server compiles a changed, added or removed message again
    // and the page shows it, without a dotnet build.
    raxTranslations(),
  ],
  build: {
    // Every HTML page a Window opens is a build input. For a second Window, add
    // "settings.html" here and open it with RaxWindowOptions { StartPage = "settings.html" }.
    rolldownOptions: { input: ["index.html"] },
    outDir: "dist",
    emptyOutDir: true,
    target: "es2022"
  }
});
