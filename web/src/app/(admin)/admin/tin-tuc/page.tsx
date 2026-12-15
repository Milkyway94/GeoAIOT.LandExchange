import { Suspense } from "react";
import { LoadingState } from "@/design";
import { NewsAdminPage } from "@/features/admin/news/NewsAdminPage";

export const metadata = { title: "Quản lý tin tức và thông báo" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <NewsAdminPage />
    </Suspense>
  );
}
