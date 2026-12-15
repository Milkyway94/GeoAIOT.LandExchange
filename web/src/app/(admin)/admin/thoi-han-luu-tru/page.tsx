import { Suspense } from "react";
import { LoadingState } from "@/design";
import { RetentionPage } from "@/features/admin/retention/RetentionPage";

export const metadata = { title: "Thời hạn lưu trữ dữ liệu" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <RetentionPage />
    </Suspense>
  );
}
