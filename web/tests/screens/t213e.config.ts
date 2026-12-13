import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ chụp task T2.13e trên cổng 3217 (không trùng các bộ trước). Ảnh vào reports/screens/T2.13e/.
// Chạy: pnpm exec playwright test -c tests/screens/t213e.config.ts
const PORT = 3217;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t213e.spec.ts"],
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
