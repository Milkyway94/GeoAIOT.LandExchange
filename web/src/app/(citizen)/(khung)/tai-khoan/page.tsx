import { Suspense } from "react";
import { LoadingState } from "@/design";
import { AccountPage } from "@/features/citizen/account/AccountPage";

export const metadata = { title: "Tài khoản" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải tài khoản" />}>
      <AccountPage />
    </Suspense>
  );
}
