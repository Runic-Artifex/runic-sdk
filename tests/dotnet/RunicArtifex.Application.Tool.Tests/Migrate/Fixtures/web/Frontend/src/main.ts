/// <reference path="../.runic/translations/virtual.d.ts" />
import { createRunicInstance, type RunicInstance } from "@runic-artifex/views";
import * as views from "@runic-artifex/views";
import { m } from "virtual:runic-translations/app";
import manifest from "@runic-artifex/views-translations/runic-translations";
import type { AboutState } from "./generated/runic-clients.js";

const instance: RunicInstance = createRunicInstance({});
const other = views.createRunicInstance({});
const bridge = (window as unknown as { __runicBridge?: unknown }).__runicBridge;
const headers = { "X-Runic-Upload-Token": "token", "X-Acme-Runic": "kept" };
const runic = "a local name the plugin does not own";
const serveOnly = process.env.RUNIC_APPLICATION_SERVE_ONLY;
const isRunicType = /Runic(Window|View)/.test("RunicWindow");
export type { AboutState };
export { isRunicType, instance, other, bridge, headers, runic, serveOnly, m, manifest };
