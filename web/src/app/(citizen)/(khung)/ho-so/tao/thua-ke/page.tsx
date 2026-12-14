import { Suspense } from "react";
import { LoadingState } from "@/design";
import { TypedSubmitPage } from "@/features/citizen/submit-types/TypedSubmitPage";

export const metadata = { title: "Nộp hồ sơ thừa kế" };

/** C-19 (SubmitInheritance.dc.html). */
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang mở hồ sơ" />}>
      <TypedSubmitPage caseType="inheritance" />
    </Suspense>
  );
}
