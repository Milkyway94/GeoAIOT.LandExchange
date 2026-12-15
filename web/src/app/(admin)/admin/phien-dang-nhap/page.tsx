import { Suspense } from "react";
import { LoadingState } from "@/design";
import { OfficerSessionsPage } from "@/features/admin/sessions/OfficerSessionsPage";

export const metadata = { title: "Phiên và thiết bị của cán bộ" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <OfficerSessionsPage />
    </Suspense>
  );
}
