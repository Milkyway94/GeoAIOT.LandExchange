import { Suspense } from "react";
import { LoadingState } from "@/design";
import { SearchPage } from "@/features/public/search/SearchPage";
import { CITIZEN_PUBLIC_BUILT } from "@/layout/routes";

export const metadata = { title: CITIZEN_PUBLIC_BUILT["tra-cuu"]?.title };

// useSearchParams cần ranh giới Suspense khi dựng tĩnh.
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải trang" />}>
      <SearchPage />
    </Suspense>
  );
}
