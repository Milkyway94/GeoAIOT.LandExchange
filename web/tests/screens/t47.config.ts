import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ chụp task T4.7 trên cổng 3470 (không trùng 3000 và các bộ trước). Ảnh vào reports/screens/T4.7/.
// Chạy: pnpm exec playwright test -c tests/screens/t47.config.ts
const PORT = 3470;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t47.spec.ts"],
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
