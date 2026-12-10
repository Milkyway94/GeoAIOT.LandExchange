import type { ReactNode } from "react";
import { CitizenShell } from "@/layout/CitizenShell";

/**
 * Vùng cần phiên đăng nhập của công dân. Middleware chuyển sang /dang-nhap khi chưa có phiên
 * (docs/07 mục 5.1); API vẫn kiểm quyền ở backend.
 */
export default function CitizenLayout({ children }: { children: ReactNode }) {
  return <CitizenShell>{children}</CitizenShell>;
}
