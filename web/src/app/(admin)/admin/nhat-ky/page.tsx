import { Suspense } from "react";
import { LoadingState } from "@/design";
import { AuditLogPage } from "@/features/admin/audit/AuditLogPage";

export const metadata = { title: "Nhật ký kiểm toán và bảo mật" };

// useSearchParams trong trang (bộ lọc trên URL) cần ranh giới Suspense khi dựng tĩnh.
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <AuditLogPage />
    </Suspense>
  );
}
