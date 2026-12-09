// The experimental entry (docs/experimental.md, "npm packages"): importing it is the opt-in. Hosted regions (0.18): the
// .NET side is the experimental family RAXDESK103.
export { default as RaxHostedRegion } from "./views/RaxHostedRegion.svelte";
export type { HostedRegionStatus } from "./views/hosted-region-status.js";
export type {
  HostedRegionSizing, HostedRegionState, HostedRegionStateChangeDetail, RaxHostedRegionElement,
} from "@runic-artifex/views/experimental";
