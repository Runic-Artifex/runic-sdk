// The release of @runic-artifex/views, compared with the `release` a Runic Artifex producer names in its hello reply, or else
// with the version of a producer under one of Runic Artifex's names (specs/application, "Handshake"). `bun run version:bump`
// rewrites it with the package version.
export const viewsVersion = "0.26.0";

/** The Views protocol this runtime implements (specs/application/README.md). */
export const bridgeProtocol = 5;

/** The `client.name` this runtime sends in `hello`. */
export const clientName = "@runic-artifex/views";

/**
 * The names of Runic Artifex's producer: today's, and the one the rename of 0.25 gives it. During the rename window
 * (specs/application, "Rename window") a client treats both as Runic Artifex's producer. Without a `release` in the hello reply,
 * only such a producer's `implementation.version` is compared with {@link viewsVersion}.
 */
export const raxProducerNames: readonly string[] = ["Runic.Application.Views", "RunicArtifex.Application.Views"];  // rax-rename: keep
