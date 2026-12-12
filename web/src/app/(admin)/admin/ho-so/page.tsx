import { Suspense } from "react";
import { LoadingState } from "@/design";
import { CasesPage } from "@/features/admin/cases/CasesPage";

export const metadata = { title: "Danh sách hồ sơ giao dịch" };

// useSearchParams trong trang (bộ lọc trên URL) cần ranh giới Suspense khi dựng tĩnh.
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <CasesPage />
    </Suspense>
  );
}
