export const raxPrerenderedPageOptions = Object.freeze({
  prerender: true as const,
});

export const raxSpaPageOptions = Object.freeze({
  ssr: false as const,
  prerender: false as const,
});
