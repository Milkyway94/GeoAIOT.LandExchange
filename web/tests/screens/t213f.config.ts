import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ chụp task T2.13f trên cổng 3218 (không trùng các bộ trước). Ảnh vào reports/screens/T2.13f/.
// Chạy: pnpm exec playwright test -c tests/screens/t213f.config.ts
const PORT = 3218;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t213f.spec.ts"],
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
