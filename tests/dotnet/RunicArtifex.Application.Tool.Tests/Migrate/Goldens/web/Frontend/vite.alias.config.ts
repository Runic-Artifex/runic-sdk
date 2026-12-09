import { defineConfig } from "vite";
import { rax as viewsPlugin, type RaxViteOptions } from "@runic-artifex/vite-plugin-rax";

const options: RaxViteOptions = {};
export default defineConfig({ plugins: [viewsPlugin(options)] });
