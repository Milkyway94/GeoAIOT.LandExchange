import { Suspense } from "react";
import { LoadingState } from "@/design";
import { TypedSubmitPage } from "@/features/citizen/submit-types/TypedSubmitPage";

export const metadata = { title: "Nộp hồ sơ cho thuê" };

/** C-20 (SubmitLease.dc.html). */
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang mở hồ sơ" />}>
      <TypedSubmitPage caseType="lease" />
    </Suspense>
  );
}
