import { assertInInjectionContext, inject, InjectionToken, type Injector, type Provider } from "@angular/core";
import { defaultInstance, type RaxInstance } from "@runic-artifex/views";

/**
 * The Runic Artifex instance (`createRaxInstance` in `@runic-artifex/views`) that the `inject*` helpers, `ViewOutlet` and the
 * `raxText` pipe connect and read through. Without a provider it is the default instance: the page instance, on
 * `globalThis.__raxBridge`, as before instances existed, or in a component bundle its element's.
 */
export const RAX_INSTANCE = new InjectionToken<RaxInstance>("RAX_INSTANCE", {
  providedIn: "root",
  factory: () => defaultInstance(),
});

/**
 * Provides `instance` as the {@link RAX_INSTANCE} of an injector: `injectView`, `injectField`, `injectText`,
 * `injectBridgeConnection`, `injectAppearance` and the other helpers below it use it instead of the page instance. A
 * guest that renders inside another page, such as an embedded component, adds it to its application's or its root
 * component's `providers`.
 *
 * ```ts
 * const instance = createRaxInstance({ bridge });
 * bootstrapApplication(App, { providers: [provideRaxInstance(instance)] });
 * ```
 */
export function provideRaxInstance(instance: RaxInstance): Provider {
  return { provide: RAX_INSTANCE, useValue: instance };
}

/** Options of {@link injectRaxInstance}. */
export interface InjectRaxInstanceOptions {
  /** Required outside an injection context. */
  readonly injector?: Injector;
}

/**
 * The Runic Artifex instance of the injection context: the nearest {@link provideRaxInstance}, or the default instance
 * (`defaultInstance()`: the page instance, or in a component bundle its element's).
 */
export function injectRaxInstance({ injector }: InjectRaxInstanceOptions = {}): RaxInstance {
  if (injector) return instanceOf(injector);
  assertInInjectionContext(injectRaxInstance);
  return inject(RAX_INSTANCE, { optional: true }) ?? defaultInstance();
}

/** @internal The Runic Artifex instance of `injector`. */
export function instanceOf(injector: Injector): RaxInstance {
  return injector.get(RAX_INSTANCE, null) ?? defaultInstance();
}

/** @internal The Runic Artifex instance of the injection context, or the default instance outside one. */
export function contextInstance(): RaxInstance {
  try { return inject(RAX_INSTANCE, { optional: true }) ?? defaultInstance(); }
  catch { return defaultInstance(); }
}
