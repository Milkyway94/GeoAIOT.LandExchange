import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";

// Bộ chụp task T4.20 trên cổng 3420 (không trùng 3000 và các bộ trước). Ảnh vào reports/screens/T4.20/.
// Chạy: pnpm exec playwright test -c tests/screens/t420.config.ts
const PORT = 3420;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t420.spec.ts"],
  use: { ...base.use, baseURL: `http://localhost:${PORT}` },
  webServer: {
    command: `next dev -p ${PORT}`,
    url: `http://localhost:${PORT}/dang-nhap`,
    reuseExistingServer: false,
    timeout: 180_000,
    // Cấu hình bản triển khai đọc lúc chạy (T4.20): giá trị giả lập để thấy liên kết cổng quản trị ở /dang-nhap.
    env: { NEXT_PUBLIC_API_MOCKING: "enabled", NEXT_PUBLIC_PORTAL: "", ADMIN_PORTAL_URL: "https://quan-tri.gia-lap.invalid/admin" },
    cwd: "../..",
  },
});
