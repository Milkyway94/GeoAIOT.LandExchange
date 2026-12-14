import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ chụp task T3.15 trên cổng 3315 (không trùng 3000 và các bộ trước). Ảnh vào reports/screens/T3.15/.
// Chạy: pnpm exec playwright test -c tests/screens/t315.config.ts
const PORT = 3315;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t315.spec.ts"],
  use: { ...base.use, baseURL: `http://localhost:${PORT}` },
  webServer: {
    command: `next dev -p ${PORT}`,
    url: `http://localhost:${PORT}/dang-nhap`,
    reuseExistingServer: false,
    timeout: 180_000,
    env: { NEXT_PUBLIC_API_MOCKING: "enabled" },
    cwd: "../..",
  },
});
