import { defineConfig } from "vite";
import { rax } from "@runic-artifex/vite-plugin-rax";
import { raxTranslations } from "@runic-artifex/vite-plugin-rax-translations";

// runic() answers dotnet runic dev's /__runic/state; raxTranslations() compiles translations/rax.json.
export default defineConfig({
  plugins: [rax(), raxTranslations({ project: "translations/rax.json", output: ".rax/translations" })],
  resolve: { alias: { runic: "./src/runic-local.ts" } },
});
