import { defineConfig } from "vite";
import { runic } from "@runic-artifex/vite-plugin-runic";
import { runicTranslations } from "@runic-artifex/vite-plugin-runic-translations";

// runic() answers dotnet runic dev's /__runic/state; runicTranslations() compiles translations/runic.json.
export default defineConfig({
  plugins: [runic(), runicTranslations({ project: "translations/runic.json", output: ".runic/translations" })],
  resolve: { alias: { runic: "./src/runic-local.ts" } },
});
