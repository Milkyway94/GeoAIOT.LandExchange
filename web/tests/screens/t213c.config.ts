import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ chụp task T2.13c trên cổng 3215 (không trùng các bộ trước). Ảnh vào reports/screens/T2.13c/.
// Chạy: pnpm exec playwright test -c tests/screens/t213c.config.ts
const PORT = 3215;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t213c.spec.ts"],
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
