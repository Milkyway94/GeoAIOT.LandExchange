import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ chụp task T3.3 trên cổng 3133 (không trùng các bộ trước). Ảnh vào reports/screens/T3.3/.
// Chạy: pnpm exec playwright test -c tests/screens/t33.config.ts
const PORT = 3133;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t33.spec.ts"],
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
