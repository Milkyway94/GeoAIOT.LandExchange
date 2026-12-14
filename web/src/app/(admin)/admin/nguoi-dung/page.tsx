import { Suspense } from "react";
import { LoadingState } from "@/design";
import { UsersPage } from "@/features/admin/users/UsersPage";

export const metadata = { title: "Người dùng và phân quyền" };

// useSearchParams trong trang (bộ lọc trên URL) cần ranh giới Suspense khi dựng tĩnh.
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <UsersPage />
    </Suspense>
  );
}
