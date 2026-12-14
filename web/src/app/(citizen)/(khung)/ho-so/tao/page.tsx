import { Suspense } from "react";
import { LoadingState } from "@/design";
import { SubmitPage } from "@/features/citizen/submit/SubmitPage";

export const metadata = { title: "Nộp hồ sơ giao dịch" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang mở hồ sơ" />}>
      <SubmitPage />
    </Suspense>
  );
}
