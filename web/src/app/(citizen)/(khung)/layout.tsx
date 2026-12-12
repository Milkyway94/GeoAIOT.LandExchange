import { Suspense, type ReactNode } from "react";
import { LoadingState } from "@/design";
import { CitizenGate } from "@/features/citizen/session/CitizenGate";
import { CitizenShell } from "@/layout/CitizenShell";

/** Khung cổng công dân cho các màn cần phiên: đầu trang 6 mục, thanh tab dưới trên điện thoại. */
export default function CitizenShellLayout({ children }: { children: ReactNode }) {
  return (
    <CitizenShell>
      <Suspense fallback={<LoadingState label="Đang tải trang" />}>
        <CitizenGate>{children}</CitizenGate>
      </Suspense>
    </CitizenShell>
  );
}
