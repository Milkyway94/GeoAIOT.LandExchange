import { Suspense } from "react";
import { LoadingState } from "@/design";
import { CasesPage } from "@/features/cases/CasesPage";

export const metadata = { title: "Hồ sơ của tôi" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải hồ sơ" />}>
      <CasesPage />
    </Suspense>
  );
}
