import { Suspense } from "react";
import { LoadingState } from "@/design";
import { GuidePage } from "@/features/public/guide/GuidePage";
import { CITIZEN_PUBLIC_BUILT } from "@/layout/routes";

export const metadata = { title: CITIZEN_PUBLIC_BUILT["huong-dan"]?.title };

// useSearchParams cần ranh giới Suspense khi dựng tĩnh.
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải trang" />}>
      <GuidePage />
    </Suspense>
  );
}
