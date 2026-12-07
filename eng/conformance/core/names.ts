// The protocol and format names the stack writes and accepts, in one place (D079.27: `runic.*` becomes `rax.*` in
// the rename minor). The driver writes the `write` names and reads both spellings, so one switch moves it.
export const PREFIX = (process.env.RAX_CONFORMANCE_PREFIX ?? "rax") as "rax" | "runic";  // rax-rename: keep

export const names = {
  adapterProtocol: `${PREFIX}.conformance-adapter/1`,
  receipt: `${PREFIX}.conformance-receipt/1`,
  status: `${PREFIX}.conformance-status/1`,
  cases: `${PREFIX}.conformance-cases/1`,
};

// A format name of either spelling: "runic.views.scenario/1" and "rax.views.scenario/1" are the same format. The rename
// of 0.25 keeps the former spelling here (rename plan P11).
const spellings = ["runic.", "rax."];  // rax-rename: keep
export function sameFormat(actual: string | undefined, local: string): boolean {
  if (!actual) return false;
  const strip = (name: string) => name.slice(spellings.find((prefix) => name.startsWith(prefix))?.length ?? 0);
  return strip(actual) === strip(local);
}
