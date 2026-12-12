import { Suspense } from "react";
import { LoadingState } from "@/design";
import { VerifyCodePage } from "@/features/citizen/verify/VerifyCodePage";
import "@/features/citizen/citizen.css";

export const metadata = { title: "Tra cứu mã xác minh" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang mở trang tra cứu" />}>
      <VerifyCodePage />
    </Suspense>
  );
}
