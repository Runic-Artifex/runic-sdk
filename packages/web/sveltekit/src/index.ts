import adapterStatic from "@sveltejs/adapter-static";
import { access, readFile, writeFile } from "node:fs/promises";
import { isAbsolute, posix, relative, resolve, sep } from "node:path";
import type { Adapter } from "@sveltejs/kit";

export type RaxSvelteKitMode = "prerendered" | "spa";

interface RaxSvelteKitSharedOptions {
  /** Emits an entrypoint relocatable under a generated Runic Artifex Desktop surface namespace. Defaults to false. */
  readonly desktop?: boolean;
  /** The output directory for pages and assets. Defaults to `build`. */
  readonly out?: string;
  /** Writes precompressed `.br` and `.gz` copies of the output. Defaults to false. */
  readonly precompress?: boolean;
  /** Fails the build when a route is neither prerendered nor covered by a fallback. Defaults to true. */
  readonly strict?: boolean;
}

/** A prerendered application: every page is an HTML file. */
export interface RaxSvelteKitPrerenderedOptions extends RaxSvelteKitSharedOptions {
  readonly mode?: "prerendered";
  /**
   * The output-relative HTML file the host opens, for a multi-page application. Defaults to the
   * page of `/`, or the only page.
   */
  readonly entrypoint?: string;
  readonly fallback?: never;
}

/** A single-page application: one fallback HTML file renders every route in the browser. */
export interface RaxSvelteKitSpaOptions extends RaxSvelteKitSharedOptions {
  readonly mode: "spa";
  /** The output-relative fallback HTML file, which is also the entrypoint. Defaults to `200.html`. */
  readonly fallback?: string;
  readonly entrypoint?: never;
}

/**
 * Options of {@link raxAdapter}. The mode decides which fields apply, so a field the mode would
 * ignore, such as `fallback` without `mode: "spa"`, does not type-check.
 */
export type RaxSvelteKitAdapterOptions = RaxSvelteKitPrerenderedOptions | RaxSvelteKitSpaOptions;

export function raxAdapter(options: RaxSvelteKitAdapterOptions = {}): Adapter {
  const mode = options.mode ?? "prerendered";
  const desktop = options.desktop ?? false;
  const out = options.out ?? "build";
  const fallback = options.mode === "spa" ? (options.fallback ?? "200.html") : undefined;
  const delegate = adapterStatic({
    pages: out,
    assets: out,
    ...(fallback ? { fallback } : {}),
    precompress: options.precompress ?? false,
    strict: options.strict ?? true,
  });
  return {
    name: "@runic-artifex/sveltekit",
    async adapt(builder) {
      if (desktop && mode === "spa" && builder.config.router.type !== "hash") {
        throw new Error(
          "The Runic Artifex SvelteKit SPA adapter requires router.type to be 'hash' so its output remains relocatable under a Desktop surface namespace.",
        );
      }
      await delegate.adapt(builder);
      const pages = [...builder.prerendered.pages.entries()]
        .map(([route, page]) => ({ route, file: page.file }))
        .sort((left, right) => left.route.localeCompare(right.route));
      const entrypoint = mode === "spa"
        ? fallback!
        : selectPrerenderedEntrypoint(pages, options.mode === "spa" ? undefined : options.entrypoint);
      await assertOutputFile(out, entrypoint);
      if (desktop) {
        await makeDesktopEntrypointRelocatable(
          out,
          entrypoint,
          mode === "spa" ? builder.config.appDir : undefined,
        );
      }
    },
  };
}

async function makeDesktopEntrypointRelocatable(
  out: string,
  entrypoint: string,
  appDir: string | undefined,
): Promise<void> {
  const file = resolve(out, entrypoint);
  const html = await readFile(file, "utf8");
  if (/<script\b[^>]*\bsrc\s*=\s*["'][^"']*rax-desktop\.js["'][^>]*>/i.test(html)) {
    throw new Error(
      "The Runic Artifex SvelteKit Desktop adapter owns bootstrap insertion; remove the manual rax-desktop.js script.",
    );
  }
  const normalizedEntrypoint = entrypoint.replaceAll("\\", "/");
  const entryDirectory = posix.dirname(normalizedEntrypoint);
  const bootstrapPath = toDocumentRelativePath(posix.relative(entryDirectory, "rax-desktop.js"));
  let relocatable = html;
  if (appDir !== undefined) {
    const absolutePrefix = `/${appDir}/`;
    const relativePrefix = `${toDocumentRelativePath(posix.relative(entryDirectory, appDir))}/`;
    relocatable = relocatable.replaceAll(absolutePrefix, relativePrefix);
  }
  const openingHead = /<head(?:\s[^>]*)?>/i.exec(relocatable);
  if (openingHead?.index === undefined) {
    throw new Error("The Runic Artifex SvelteKit Desktop entrypoint must contain a head element.");
  }
  const insertion = openingHead.index + openingHead[0].length;
  relocatable = `${relocatable.slice(0, insertion)}\n<script src="${bootstrapPath}"></script>${relocatable.slice(insertion)}`;
  await writeFile(file, relocatable, "utf8");
}

function toDocumentRelativePath(path: string): string {
  return path.startsWith(".") ? path : `./${path}`;
}

function selectPrerenderedEntrypoint(
  pages: readonly Readonly<{ route: string; file: string }>[],
  requested: string | undefined,
): string {
  if (requested !== undefined) {
    if (!isOutputRelative(requested)) {
      throw new Error("The Runic Artifex SvelteKit adapter entrypoint must be an output-relative HTML file.");
    }
    if (!pages.some((page) => page.file === requested)) {
      throw new Error(`The Runic Artifex SvelteKit adapter entrypoint \"${requested}\" is not a prerendered page.`);
    }
    return requested;
  }
  const root = pages.find((page) => page.route === "/");
  if (root !== undefined) return root.file;
  if (pages.length === 1) return pages[0]!.file;
  throw new Error(
    "The Runic Artifex SvelteKit adapter needs an explicit entrypoint for a prerendered app without exactly one page or '/'.",
  );
}

async function assertOutputFile(out: string, entrypoint: string): Promise<void> {
  if (!isOutputRelative(entrypoint)) {
    throw new Error("The Runic Artifex SvelteKit adapter entrypoint must be an output-relative HTML file.");
  }
  const output = resolve(out);
  const file = resolve(output, entrypoint);
  if (relative(output, file).startsWith(`..${sep}`) || relative(output, file) === "..") {
    throw new Error("The Runic Artifex SvelteKit adapter entrypoint escapes the output directory.");
  }
  try {
    await access(file);
  } catch {
    throw new Error(`The Runic Artifex SvelteKit adapter entrypoint \"${entrypoint}\" was not emitted to \"${out}\".`);
  }
}

function isOutputRelative(file: string): boolean {
  return file.length > 0 && !isAbsolute(file) && !file.split(/[\\/]/).includes("..");
}
