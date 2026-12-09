// The experimental entry (docs/experimental.md, "npm packages"): APIs that may change or be removed in a minor release.
// Importing this entry is the opt-in.
//
// Hosted regions (0.18): a host page shows a hosted guest application's Window in a region of its own document; the
// .NET side is the experimental family RAXDESK103.
export {
  defineHostedRegion,
  hostedRegionTag,
  type HostedRegionSizing,
  type HostedRegionState,
  type HostedRegionStateChangeDetail,
  type HostedRegionTitleChangeDetail,
  type RaxHostedRegionElement,
} from "./hosted-region.js";

// The close drain (0.19) graduated in 0.22 (RAXDESK105): `onBridgeDraining` is a root export. This entry kept a
// deprecated re-export for one minor (D069.3); 0.23 removed it (#1166).

// Trusted component mode (0.18; in `./experimental` since 0.21): a guest's Views as a custom element in a host page's
// own document, the runtime that the `component` build target of `@runic-artifex/vite-plugin-rax` bundles; the .NET
// side is the experimental family RAXDESK103.
export {
  connectComponentBridge,
  defineRaxComponent,
  type RaxComponentBridge,
  type RaxComponentConnection,
  type RaxComponentContext,
  type RaxComponentDefinition,
  type RaxComponentElement,
  type RaxComponentEndpoint,
  type RaxComponentMount,
  type RaxComponentOptions,
  type RaxComponentStyle,
} from "./component.js";
