import { Suspense } from "react";
import { LoadingState } from "@/design";
import { AdminComplaintsPage } from "@/features/complaints/AdminComplaintsPage";

export const metadata = { title: "Phản ánh, kiến nghị, khiếu nại, tố cáo" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <AdminComplaintsPage />
    </Suspense>
  );
}
