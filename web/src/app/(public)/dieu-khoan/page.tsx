import { Suspense } from "react";
import { LoadingState } from "@/design";
import { LegalPage } from "@/features/public/legal/LegalPage";
import { CITIZEN_PUBLIC_BUILT } from "@/layout/routes";

export const metadata = { title: CITIZEN_PUBLIC_BUILT["dieu-khoan"]?.title };

// useSearchParams cần ranh giới Suspense khi dựng tĩnh.
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải trang" />}>
      <LegalPage />
    </Suspense>
  );
}
