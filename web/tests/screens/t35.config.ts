import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ chụp task T3.5 trên cổng 3135 (không trùng các bộ trước). Ảnh vào reports/screens/T3.5/.
// Chạy: pnpm exec playwright test -c tests/screens/t35.config.ts
const PORT = 3135;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t35.spec.ts"],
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
