import { defineConfig } from "vite";
import { svelte } from "@sveltejs/vite-plugin-svelte";
import { DevTools } from "@vitejs/devtools";
import { rax } from "@runic-artifex/vite-plugin-rax";

export default defineConfig({
  // Relative asset URLs keep the published www folder relocatable, and Runic Artifex
  // Desktop serves each window below its own path. The page names no host, so
  // one build runs on Runic Artifex Desktop and CS-WebUI.
  base: "./",
  plugins: [
    svelte(),
    rax(),
    // The Vite DevTools dock while Vite serves: the Runic Artifex panel shows each Bridge call with its C# handler and
    // opens it in your editor. vite build leaves it out. To turn the dock off, delete this line.
    DevTools(),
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
