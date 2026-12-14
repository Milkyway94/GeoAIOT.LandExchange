import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ chụp task T2.13d trên cổng 3216 (không trùng các bộ trước). Ảnh vào reports/screens/T2.13d/.
// Chạy: pnpm exec playwright test -c tests/screens/t213d.config.ts
const PORT = 3216;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t213d.spec.ts"],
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
