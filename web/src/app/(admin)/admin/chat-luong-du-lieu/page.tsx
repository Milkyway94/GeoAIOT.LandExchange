import { Suspense } from "react";
import { LoadingState } from "@/design";
import { DataQualityPage } from "@/features/admin/data-quality/DataQualityPage";

export const metadata = { title: "Chất lượng dữ liệu địa chính" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <DataQualityPage />
    </Suspense>
  );
}
