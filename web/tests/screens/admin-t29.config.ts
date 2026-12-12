import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Cấu hình riêng cho tests/screens/admin-t29.spec.ts: cổng 3129 để không tranh cổng 3100 với lượt chụp
// của task chạy song song. Chạy: pnpm exec playwright test -c tests/screens/admin-t29.config.ts
const PORT = 3129;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: "admin-t29.spec.ts",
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
