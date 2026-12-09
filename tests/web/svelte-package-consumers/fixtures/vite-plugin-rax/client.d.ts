export interface RaxRuntimeState {
  readonly connection?: Readonly<{ state?: string; transport?: string }>;
}

export type RaxDiagnosticDetailValue = string | number | boolean | null;
export type RaxDiagnosticDetail = Readonly<Record<string, RaxDiagnosticDetailValue>>;
export declare function reportRaxState(state: RaxRuntimeState): void;
export declare function createRaxDiagnosticReporter(source: string): {
  readonly report: (entry: Readonly<{
    kind: string;
    label: string;
    detail?: RaxDiagnosticDetail;
  }>) => void;
};
export declare function preserveRaxHmrResource<T>(key: string, create: () => T): T;
export declare function disposeRaxHmrResource(
  key: string,
  dispose?: (resource: unknown) => void | Promise<void>,
): Promise<void>;
