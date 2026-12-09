import type { FieldError, RaxInstance, RaxTextKey } from "@runic-artifex/views";
import type { m } from "./dist/translations/rax-views.esm-v5/messages.js";
import type * as transport from "./dist/translations/rax-views.esm-v5/transport.js";

/** The rax-views messages, as the generated `m` of a catalog. */
export declare const raxViewsMessages: typeof m;

/** The rax-views catalog's generated transport module. */
export declare const raxViewsTransport: typeof transport;

/**
 * The catalog as an entry of a generated transport's `createReferenceResolver`, so the page resolves the validation texts
 * of RunicArtifex.Application.Views.Translations together with the application's references:
 * `createReferenceResolver([{ transport, messages: m }, raxViewsCatalog])`.
 */
export declare const raxViewsCatalog: Readonly<{ transport: typeof transport; messages: typeof m }>;

/**
 * Formats a `rax-views` text reference, such as a validation error's `text`, in `locale` (the page's when omitted);
 * `undefined` for a reference of another catalog, or one that does not match this catalog.
 */
export declare function resolveRaxViewsText(reference: unknown, locale?: string): string | undefined;

/**
 * The rax-views text of a field error in `locale`, as `configureFieldErrorText` takes it: for an `invalid-text` error
 * with a reason Runic Artifex's parsers report; `undefined` for any other error, so it shows its English message. Lists (the
 * choices, the date and time forms) are joined in the locale.
 */
export declare function raxViewsFieldErrorText(error: FieldError, locale: string | undefined): string | undefined;

/**
 * The rax-views text of Runic Artifex's own page text in `locale`, as `configureRaxText` takes it: the sentences
 * `describeBridgeError` writes (`bridge.*`) and the key names `formatShortcut` writes (`shortcut.*`, `platform.*_key`);
 * `undefined` for a key this version has no message for, so it shows its English text.
 */
export declare function raxViewsText(key: RaxTextKey, locale: string | undefined): string | undefined;

/**
 * Shows Runic Artifex's page text in the window's language, in `instance` or in the current Runic Artifex instance (the page's unless
 * called inside `RaxInstance.run`): field errors (`FieldState.error`, `resolveText`, `describeBridgeError`) with
 * `configureFieldErrorText(raxViewsFieldErrorText)`, and the sentences of `describeBridgeError` and the key names of
 * `formatShortcut` with `configureRaxText(raxViewsText)`. Returns a function that removes both.
 */
export declare function configureRaxViewsText(instance?: RaxInstance): () => void;
