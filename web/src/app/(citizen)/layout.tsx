import type { ReactNode } from "react";
import "@/features/citizen/citizen.css";

/**
 * Vùng cần phiên đăng nhập của công dân. Middleware chuyển sang /dang-nhap khi chưa có phiên hoặc phiên hết hạn
 * (docs/07 mục 5.1); API vẫn kiểm quyền ở backend. Khung trang đặt ở (khung)/layout.tsx; màn hoàn thiện hồ sơ lần
 * đầu có khung riêng theo Onboarding.dc.html.
 */
export default function CitizenLayout({ children }: { children: ReactNode }) {
  return <>{children}</>;
}
