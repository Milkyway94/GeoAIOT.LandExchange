import { resolve } from "node:path";
import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Chạy lại ba bộ chụp admin-t29, citizen-t28, admin-t211 cho task T2.13 trên cổng 3213 (không trùng 3100, 3129, 3211).
// Ảnh vào reports/screens/T2.13/<bộ>/, không ghi đè ảnh của task cũ.
// Chạy: pnpm exec playwright test -c tests/screens/t213.config.ts
const PORT = 3213;
process.env.SCREENS_OUT_DIR = resolve(__dirname, "..", "..", "..", "reports", "screens", "T2.13");

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["admin-t29.spec.ts", "citizen-t28.spec.ts", "admin-t211.spec.ts"],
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
