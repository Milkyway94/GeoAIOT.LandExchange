"use client";

import { usePathname, useSearchParams } from "next/navigation";
import type { ReactNode } from "react";
import { ButtonLink, ErrorState, LoadingState } from "@/design";
import { useCitizenSession } from "./useCitizenSession";

/**
 * Cửa vào vùng cần phiên của cổng công dân. Middleware đã chặn ở máy chủ; cửa này chờ đọc token từ cookie
 * httpOnly để gắn vào lời gọi API, và xử lý trường hợp phiên vừa hết hạn trên trình duyệt.
 */
export function CitizenGate({ children }: { children: ReactNode }) {
  const session = useCitizenSession();
  const pathname = usePathname();
  const search = useSearchParams();
  if (session.isPending) return <LoadingState label="Đang kiểm tra phiên đăng nhập" />;
  if (session.isError) {
    return <ErrorState blockName="Phiên đăng nhập" onRetry={() => void session.refetch()} />;
  }
  if (!session.data) {
    const qs = search.toString();
    const back = encodeURIComponent(qs ? `${pathname}?${qs}` : pathname);
    return (
      <div className="state">
        <p className="state__title">Bạn cần đăng nhập bằng VNeID</p>
        <p className="state__text">Phiên đăng nhập đã hết hạn hoặc chưa có. Đăng nhập lại để tiếp tục.</p>
        <div className="state__action">
          <ButtonLink href={`/dang-nhap?quay_lai=${back}`} size="sm">
            Đăng nhập bằng VNeID
          </ButtonLink>
        </div>
      </div>
    );
  }
  return <>{children}</>;
}
