import { Suspense } from "react";
import { LoadingState } from "@/design";
import { PrivacyRequestsPage } from "@/features/admin/privacy/PrivacyRequestsPage";

export const metadata = { title: "Yêu cầu của chủ thể dữ liệu" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <PrivacyRequestsPage />
    </Suspense>
  );
}
