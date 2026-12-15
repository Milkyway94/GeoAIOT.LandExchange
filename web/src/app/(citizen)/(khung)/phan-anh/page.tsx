import { Suspense } from "react";
import { LoadingState } from "@/design";
import { CitizenComplaintsPage } from "@/features/complaints/CitizenComplaintsPage";

export const metadata = { title: "Phản ánh, kiến nghị, khiếu nại" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải phản ánh, kiến nghị" />}>
      <CitizenComplaintsPage />
    </Suspense>
  );
}
