import { defineConfig, devices } from "@playwright/test";
import { CAN_THO_DEV_ENV } from "./tests/locality-env";

// Chụp ảnh khung hai cổng để verifier so với artboard. Chạy với MSW (dữ liệu giả lập).
const PORT = 3100;

export default defineConfig({
  testDir: "./tests/screens",
  fullyParallel: false,
  workers: 1,
  reporter: "list",
  timeout: 90_000,
  use: {
    baseURL: `http://localhost:${PORT}`,
    locale: "vi-VN",
    timezoneId: "Asia/Ho_Chi_Minh",
    colorScheme: "light",
  },
  projects: [{ name: "chromium", use: { ...devices["Desktop Chrome"] } }],
  webServer: {
    command: `next dev -p ${PORT}`,
    url: `http://localhost:${PORT}/dang-nhap`,
    reuseExistingServer: false,
    timeout: 180_000,
    env: { NEXT_PUBLIC_API_MOCKING: "enabled", ...CAN_THO_DEV_ENV },
  },
});
