import { defineConfig } from "vite";
// The component target is experimental (RAXDESK103): the `rax` of the experimental entry takes it.
import { rax } from "@runic-artifex/vite-plugin-rax/experimental";

// `vite build` builds the widget's page into dist/ and, with the component target, its component into
// dist/_rax_component/: an ES module that defines the widget's custom element, which a host page of the same vendor
// loads into its own document (trusted component mode). The guest serves it, with CORS for that page's origin only.
export default defineConfig({
  // Relocatable: the page, and the component's chunks and assets, resolve against their own address.
  base: "./",
  plugins: [rax({
    component: {
      entry: "src/component.ts",
      // The tag prefix. The build adds a hash of the build, so the element is service-widget-<hash>; the same build from
      // a second widget's origin, as on the dashboard, is defined as service-widget-<hash>-2.
      name: "service-widget",
    },
  })],
});
