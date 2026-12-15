import { Suspense } from "react";
import { LoadingState } from "@/design";
import { FormTemplatesPage } from "@/features/admin/templates/FormTemplatesPage";

export const metadata = { title: "Biểu mẫu và mẫu thông báo" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <FormTemplatesPage />
    </Suspense>
  );
}
