"use client";

import type { ReactNode } from "react";
import { setRuntimeConfig, type RuntimeConfig } from "@/lib/runtimeConfig";

/**
 * Nhận cấu hình lúc chạy từ layout gốc (máy chủ) và ghi vào kho mô-đun trước khi dựng cây con, để cả thành phần
 * React lẫn mã ngoài React (session cán bộ) đọc được bằng getRuntimeConfig() (task T4.20).
 */
export function RuntimeConfigProvider({ config, children }: { config: RuntimeConfig; children: ReactNode }) {
  setRuntimeConfig(config);
  return <>{children}</>;
}
