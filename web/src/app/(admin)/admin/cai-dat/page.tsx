import { Suspense } from "react";
import { LoadingState } from "@/design";
import { SettingsPage } from "@/features/admin/settings/SettingsPage";

export const metadata = { title: "Cài đặt hệ thống" };

export default function Page() {
  return (
    <Suspense fallback={<LoadingState label="Đang tải màn hình" />}>
      <SettingsPage />
    </Suspense>
  );
}
