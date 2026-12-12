import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Cấu hình riêng cho tests/screens/admin-t211.spec.ts: cổng 3211, không trùng 3100 (cấu hình chung) và 3129 (T2.9).
// Chạy: pnpm exec playwright test -c tests/screens/admin-t211.config.ts
const PORT = 3211;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: "admin-t211.spec.ts",
  use: { ...base.use, baseURL: `http://localhost:${PORT}` },
  webServer: {
    command: `next dev -p ${PORT}`,
    url: `http://localhost:${PORT}/admin`,
    reuseExistingServer: false,
    timeout: 180_000,
    env: { NEXT_PUBLIC_API_MOCKING: "enabled" },
    cwd: "../..",
  },
});
