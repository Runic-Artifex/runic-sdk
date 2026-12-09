import { defineConfig } from "vite";
import { runic as viewsPlugin, type RunicViteOptions } from "@runic-artifex/vite-plugin-runic";

const options: RunicViteOptions = {};
export default defineConfig({ plugins: [viewsPlugin(options)] });
