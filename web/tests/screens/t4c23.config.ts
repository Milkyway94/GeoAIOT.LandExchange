import { defineConfig } from "@playwright/test";
import base from "../../playwright.config";
import { CAN_THO_DEV_ENV } from "../locality-env";

// Bộ chụp task 4 (màn C-23 Sổ cái minh bạch) trên cổng 3423. Ảnh vào reports/screens/T4.C23/.
// Chạy: pnpm exec playwright test -c tests/screens/t4c23.config.ts
const PORT = 3423;

export default defineConfig({
  ...base,
  testDir: ".",
  testMatch: ["t4c23.spec.ts"],
  use: { ...base.use, baseURL: `http://localhost:${PORT}` },
  webServer: {
    command: `next dev -p ${PORT}`,
    url: `http://localhost:${PORT}/so-cai`,
    reuseExistingServer: false,
    timeout: 180_000,
    env: {
      NEXT_PUBLIC_API_MOCKING: "enabled",
      EXPLORER_BASE_URL: "https://explorer.exchange.geoaiot.vn",
      ...CAN_THO_DEV_ENV,
    },
    cwd: "../..",
  },
});
