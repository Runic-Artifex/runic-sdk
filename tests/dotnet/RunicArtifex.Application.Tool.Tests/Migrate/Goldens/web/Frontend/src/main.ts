/// <reference path="../.rax/translations/virtual.d.ts" />
import { createRaxInstance, type RaxInstance } from "@runic-artifex/views";
import * as views from "@runic-artifex/views";
import { m } from "virtual:rax-translations/app";
import manifest from "@runic-artifex/views-translations/rax-translations";
import type { AboutState } from "./generated/rax-clients.js";

const instance: RaxInstance = createRaxInstance({});
const other = views.createRaxInstance({});
const bridge = (window as unknown as { __raxBridge?: unknown }).__raxBridge;
const headers = { "X-Rax-Upload-Token": "token", "X-Acme-Runic": "kept" };
const runic = "a local name the plugin does not own";
const serveOnly = process.env.RUNIC_APPLICATION_SERVE_ONLY;
const isRunicType = /Runic(Window|View)/.test("RunicWindow");
export type { AboutState };
export { isRunicType, instance, other, bridge, headers, runic, serveOnly, m, manifest };
