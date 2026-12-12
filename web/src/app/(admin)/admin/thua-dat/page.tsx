import { Suspense } from "react";
import { LoadingState } from "@/design";
import { ParcelsPage } from "@/features/admin/parcels/ParcelsPage";

export const metadata = { title: "Quản lý thửa đất và hồ sơ pháp lý" };

// useSearchParams trong trang (bộ lọc trên URL) cần ranh giới Suspense khi dựng tĩnh.
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <ParcelsPage />
    </Suspense>
  );
}
