// The experimental entry (docs/experimental.md, "npm packages"): APIs that may change or be removed in a minor release.
// Importing this entry is the opt-in.
//
// The `component` build target (0.18; here since 0.21) of trusted component mode, whose runtime is in
// `@runic-artifex/views/experimental`; the .NET side is the experimental family RAXDESK103.
import { experimentalComponentOption, type RaxComponentOptions } from "./component.js";
import { rax as stableRax, type RaxVitePlugin, type RaxViteOptions } from "./index.js";

export type { RaxComponentOptions } from "./component.js";

/** The options of the experimental entry's {@link rax}: the root entry's, and the `component` build target. */
export interface RaxExperimentalViteOptions extends RaxViteOptions {
  /**
   * Adds the `component` build target (trusted component mode): `vite build` also builds the guest's Views as an ES
   * module that defines a custom element, into `_rax_component/` of the build output. Requires base `./`. The
   * development server serves the page only.
   */
  readonly component?: RaxComponentOptions;
}

/** The root entry's `rax`, with the experimental options of {@link RaxExperimentalViteOptions}. */
export function rax(options: RaxExperimentalViteOptions = {}): RaxVitePlugin {
  const { component, ...stable } = options;
  return stableRax({ ...stable, [experimentalComponentOption]: component } as RaxViteOptions);
}
