import { defineConfig } from "vite";

const webuiOrigin = process.env.RAX_WEBUI_ORIGIN;
const devOrigin = process.env.RAX_DEV_ORIGIN;

export default defineConfig({
  server: {
    host: "127.0.0.1",
    proxy: {
      ...(webuiOrigin ? { "/webui.js": webuiOrigin } : {}),
      ...(devOrigin ? { "/__rax_dev": devOrigin } : {}),
    },
  },
  plugins: devOrigin ? [{
    name: "rax-dev-reload",
    apply: "serve",
    transformIndexHtml: () => [{ tag: "script", attrs: { type: "module", src: "/src/dev-reload.ts" } }],
  }] : [],
});
