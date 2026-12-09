// One case of the Runic Artifex host protocol corpus: a scenario of the guest, host or application role
// (specs/desktop/host-conformance/README.md). A role the implementation does not have is `excluded`, and a scenario
// whose `requires` names a feature the implementation does not list is `unsupported` (R2 DT-13): a guest's features are
// `describe`'s `features`, a host's its `hostFeatures` (the features of its hello), or `features` when it names none.
// An application scenario's requirements are runner capabilities (`describe`'s `capabilities`, such as `webview`),
// checked first, and Views features (`blobs/1`), which its `connect` step checks in the window's hello reply.
import type { Adapter, Outcome } from "../core";
import { ApplicationRun } from "./application";
import { GuestRun, prepareGuest } from "./guest";
import { HostRun } from "./host";
import { PAGE_TRANSPORTS } from "./page-transport";

export async function runHostCase(adapter: Adapter, scenario: any, supports: Set<string>, roles: Set<string>, timing: { receiveMs: number }): Promise<Outcome> {
  const role: string = scenario.roles[0];
  if (!roles.has(role)) return { outcome: "excluded", detail: `role:${role}` };
  const describe = adapter.describe ?? {};
  if (role === "application") {
    const capabilities = new Set<string>(describe.capabilities ?? []);
    const missing = (scenario.requires ?? []).filter((r: string) => !r.includes("/") && !capabilities.has(r));
    if (missing.length) return { outcome: "unsupported", detail: `the adapter lists no ${missing.join(", ")}`, requires: missing };
    return new ApplicationRun(adapter, scenario, { receiveMs: timing.receiveMs, pageTransport: describe.pageTransport, engine: describe.engine ?? null }).run();
  }
  const features = role === "host" && Array.isArray(describe.hostFeatures) ? new Set<string>([...describe.hostFeatures, ...(describe.capabilities ?? [])]) : supports;
  const missing = (scenario.requires ?? []).filter((r: string) => !features.has(r));
  if (missing.length) return { outcome: "unsupported", detail: `the implementation lists no ${missing.join(", ")}`, requires: missing };
  if (role === "host") return new HostRun(adapter, scenario, { receiveMs: timing.receiveMs, guestActivationMs: Number(describe.guestActivationMs ?? 0) }).run();
  await prepareGuest();
  const transport = PAGE_TRANSPORTS[describe.pageTransport];
  return new GuestRun(adapter, scenario, { receiveMs: timing.receiveMs, transport }).run();
}
