import { fileURLToPath } from "node:url";
import { defineConfig } from "vite";
import { svelte } from "@sveltejs/vite-plugin-svelte";

const webuiOrigin = process.env.RAX_WEBUI_ORIGIN;
const devOrigin = process.env.RAX_DEV_ORIGIN;

export default defineConfig({
  plugins: [svelte(), ...(devOrigin ? [{
    name: "rax-dev-reload",
    apply: "serve" as const,
    transformIndexHtml: () => [{ tag: "script", attrs: { type: "module", src: "/src/dev-reload.ts" } }],
  }] : [])],
  publicDir: fileURLToPath(new URL("../Frontend/public", import.meta.url)),
  build: { outDir: "dist" },
  server: {
    host: "127.0.0.1",
    fs: { allow: [fileURLToPath(new URL("../../..", import.meta.url))] },
    proxy: {
      ...(webuiOrigin ? { "/webui.js": webuiOrigin } : {}),
      ...(devOrigin ? { "/__rax_dev": devOrigin } : {}),
    },
  },
});
