import react from "@vitejs/plugin-react";
import { fileURLToPath } from "node:url";
import { defineConfig } from "vitest/config";
import { CAN_THO_DEV_ENV } from "./tests/locality-env";

export default defineConfig({
  plugins: [react()],
  resolve: {
    alias: { "@": fileURLToPath(new URL("./src", import.meta.url)) },
  },
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: ["./tests/setup.ts"],
    include: ["tests/unit/**/*.test.{ts,tsx}"],
    css: false,
    // Giá trị địa phương đọc lúc chạy (T4.27); test riêng của T4.27 tự đặt bộ khác.
    env: { ...CAN_THO_DEV_ENV },
  },
});
