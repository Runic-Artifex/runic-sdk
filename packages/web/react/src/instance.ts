import { createContext, createElement, useContext, type ReactNode } from "react";
import { defaultInstance, type RaxInstance } from "@runic-artifex/views";

// The Runic Artifex instance of a subtree (`createRaxInstance` in @runic-artifex/views). Without a provider it is the page
// instance, on `globalThis.__raxBridge`, as before instances existed.
const RaxInstanceContext = createContext<RaxInstance | undefined>(undefined);

export interface RaxInstanceProviderProps {
  /** The instance whose Views, connection state, text and appearance the subtree's hooks use. */
  readonly instance: RaxInstance;
  readonly children?: ReactNode;
}

/**
 * Makes `instance` the Runic Artifex instance of its subtree: `useView`, `useField`, `useText`, `useBridgeConnection`,
 * `useAppearance` and the other hooks below it connect and read through it instead of the page instance. A guest that
 * renders inside another page, such as an embedded component, wraps its root in it.
 *
 * ```tsx
 * const instance = createRaxInstance({ bridge });
 * root.render(<RaxInstanceProvider instance={instance}><App /></RaxInstanceProvider>);
 * ```
 */
export function RaxInstanceProvider({ instance, children }: RaxInstanceProviderProps): ReactNode {
  return createElement(RaxInstanceContext.Provider, { value: instance }, children);
}

/** The Runic Artifex instance of the calling component: that of the nearest `RaxInstanceProvider`, or the default instance (`defaultInstance()`): the page instance, or in a component bundle its element's. */
export function useRaxInstance(): RaxInstance {
  return useContext(RaxInstanceContext) ?? defaultInstance();
}
