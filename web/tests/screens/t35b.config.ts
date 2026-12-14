import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ kiểm tràn ngang task T3.5b trên cổng 3235 (không trùng 3000 và các bộ trước). Ảnh vào reports/screens/T3.5b/.
// Chạy: pnpm exec playwright test -c tests/screens/t35b.config.ts
// SCREENS_PHASE=truoc|sau đặt tiền tố tên ảnh (mặc định "sau").
const PORT = 3235;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t35b.spec.ts"],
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
