import { Suspense } from "react";
import { LoadingState } from "@/design";
import { IntegrationsPage } from "@/features/admin/integrations/IntegrationsPage";

export const metadata = { title: "Tích hợp hệ thống" };

// Bộ lọc hàng đợi lỗi nằm trên URL (useSearchParams) nên cần ranh giới Suspense khi dựng tĩnh.
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <IntegrationsPage />
    </Suspense>
  );
}
