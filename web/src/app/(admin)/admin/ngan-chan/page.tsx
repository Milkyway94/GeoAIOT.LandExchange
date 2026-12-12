import { Suspense } from "react";
import { LoadingState } from "@/design";
import { RestrictionsPage } from "@/features/admin/restrictions/RestrictionsPage";

export const metadata = { title: "Ngăn chặn và hạn chế quyền" };

// useSearchParams trong trang (bộ lọc trên URL) cần ranh giới Suspense khi dựng tĩnh.
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <RestrictionsPage />
    </Suspense>
  );
}
