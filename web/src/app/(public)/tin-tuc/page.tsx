import { Suspense } from "react";
import { LoadingState } from "@/design";
import { NewsPage } from "@/features/public/news/NewsPage";
import { CITIZEN_PUBLIC_BUILT } from "@/layout/routes";

export const metadata = { title: CITIZEN_PUBLIC_BUILT["tin-tuc"]?.title };

// useSearchParams cần ranh giới Suspense khi dựng tĩnh.
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải trang" />}>
      <NewsPage />
    </Suspense>
  );
}
