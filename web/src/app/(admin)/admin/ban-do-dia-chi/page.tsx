import { Suspense } from "react";
import { LoadingState } from "@/design";
import { AddressMappingPage } from "@/features/admin/address-mapping/AddressMappingPage";

export const metadata = { title: "Bản đồ chuyển đổi địa chỉ hành chính" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <AddressMappingPage />
    </Suspense>
  );
}
