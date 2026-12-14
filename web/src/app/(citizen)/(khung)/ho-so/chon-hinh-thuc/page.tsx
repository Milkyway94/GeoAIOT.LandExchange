import { Suspense } from "react";
import { LoadingState } from "@/design";
import { TypeSelectPage } from "@/features/citizen/submit-types/TypeSelectPage";

export const metadata = { title: "Chọn hình thức giao dịch" };

/** C-17 (TransactionTypeSelect.dc.html). */
export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải hình thức giao dịch" />}>
      <TypeSelectPage />
    </Suspense>
  );
}
