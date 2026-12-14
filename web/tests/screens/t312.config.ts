import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ chụp task T3.12 trên cổng 3312 (không trùng 3000 và các bộ trước). Ảnh vào reports/screens/T3.12/.
// Chạy: pnpm exec playwright test -c tests/screens/t312.config.ts
const PORT = 3312;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t312.spec.ts"],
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
