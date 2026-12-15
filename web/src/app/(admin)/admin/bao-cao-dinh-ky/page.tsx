import { Suspense } from "react";
import { LoadingState } from "@/design";
import { PeriodicReportsPage } from "@/features/admin/periodic/PeriodicReportsPage";

export const metadata = { title: "Báo cáo định kỳ theo biểu mẫu" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <PeriodicReportsPage />
    </Suspense>
  );
}
