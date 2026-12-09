import { defineConfig } from "vitest/config";
// Harness bounds only, scaled by RAX_TEST_TIMEOUT_SCALE on slow runners (eng/ci/README.md, "Test timeouts").
import { scaled } from "../../../tests/support/timeouts.mjs";

export default defineConfig({
  test: {
    environment: "happy-dom",
    testTimeout: scaled(5_000),
    hookTimeout: scaled(10_000),
    include: ["test/**/*.test.ts"],
  },
});
