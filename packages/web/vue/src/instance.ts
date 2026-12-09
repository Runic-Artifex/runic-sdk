import { hasInjectionContext, inject, provide, type InjectionKey } from "vue";
import { currentInstance, type RaxInstance } from "@runic-artifex/views";

/**
 * The injection key of the Runic Artifex instance (`createRaxInstance` in @runic-artifex/views), for `app.provide`:
 * `createApp(App).provide(raxInstanceKey, instance)` makes it the instance of the whole app.
 */
export const raxInstanceKey: InjectionKey<RaxInstance> = Symbol("rax.instance");

/**
 * Makes `instance` the Runic Artifex instance of the calling component and its descendants: `useView`, `useField`, `useText`,
 * `useBridgeConnection`, `useAppearance` and the other composables below it connect and read through it instead of
 * the page instance. Call it in `setup()`. A guest that renders inside another page, such as an embedded component,
 * calls it in its root component (or provides `raxInstanceKey` on its app).
 *
 * ```ts
 * const instance = createRaxInstance({ bridge });
 * createApp(defineComponent({ setup() { provideRaxInstance(instance); return () => h(App); } })).mount(element);
 * ```
 */
export function provideRaxInstance(instance: RaxInstance): void {
  provide(raxInstanceKey, instance);
}

/**
 * The Runic Artifex instance of the calling component: that of the nearest `provideRaxInstance` (or `raxInstanceKey` on
 * the app). Without one, and outside a component's `setup()`, it is the current instance: that of an enclosing
 * `instance.run`, otherwise the page instance.
 */
export function useRaxInstance(): RaxInstance {
  const provided = hasInjectionContext() ? inject(raxInstanceKey, undefined) : undefined;
  return provided ?? currentInstance();
}
