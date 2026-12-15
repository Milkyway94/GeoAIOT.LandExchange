import { Suspense } from "react";
import { LoadingState } from "@/design";
import { ReportsPage } from "@/features/admin/reports/ReportsPage";

export const metadata = { title: "Báo cáo và thống kê" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <ReportsPage />
    </Suspense>
  );
}
