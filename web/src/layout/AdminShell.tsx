"use client";

import { usePathname } from "next/navigation";
import type { ReactNode } from "react";
import { ApiError, errorMessage } from "@/api/errors";
import { ButtonLink, ErrorState, ForbiddenState, LoadingState } from "@/design";
import { AdminSidebar } from "./AdminSidebar";
import { canAccess, findAdminScreen } from "./routes";
import { useOfficer } from "./useOfficer";

// CẦN CHỐT: T2.1 — địa chỉ đăng nhập realm cán bộ của Keycloak (D-08). Đặt qua biến môi trường.
const OFFICER_LOGIN_URL = process.env.NEXT_PUBLIC_OFFICER_LOGIN_URL ?? "";

interface AdminShellProps {
  children: ReactNode;
}

function SessionRequired() {
  return (
    <div className="cd a-block">
      <div className="state state--forbidden" role="alert">
        <p className="state__title">Cần đăng nhập bằng tài khoản cán bộ</p>
        <p className="state__text">
          Cán bộ đăng nhập trên trang của hệ thống xác thực nội bộ, có xác thực hai yếu tố, chỉ từ mạng
          cơ quan. Phiên hiện tại chưa có hoặc đã hết hạn.
        </p>
        {OFFICER_LOGIN_URL ? (
          <div className="state__action">
            <ButtonLink href={OFFICER_LOGIN_URL} size="sm">
              Đăng nhập cổng quản trị
            </ButtonLink>
          </div>
        ) : null}
      </div>
    </div>
  );
}

/** Khung cổng quản trị: thanh dọc 256px, thanh tiêu đề 60px, nội dung. */
export function AdminShell({ children }: AdminShellProps) {
  const pathname = usePathname();
  const officer = useOfficer();
  const screen = findAdminScreen(pathname);
  const title = screen?.title ?? "Cổng quản trị";

  let body: ReactNode;
  if (officer.isPending) {
    body = <LoadingState label="Đang tải thông tin cán bộ" />;
  } else if (officer.isError) {
    const err = officer.error;
    if (err instanceof ApiError && err.kind === "unauthorized") body = <SessionRequired />;
    else if (err instanceof ApiError && err.kind === "forbidden") body = <ForbiddenState what="vào cổng quản trị" />;
    else body = <ErrorState blockName="Thông tin cán bộ" message={errorMessage(err)} onRetry={() => void officer.refetch()} />;
  } else if (screen && !canAccess(officer.data.roles ?? [], screen.roles)) {
    // Chỉ là thể hiện; backend chặn theo mã quyền và phạm vi dữ liệu (8.6 F7, docs/07 mục 5.2).
    body = (
      <div className="cd a-block">
        <ForbiddenState what={`vào màn “${screen.title}”`} />
      </div>
    );
  } else {
    body = children;
  }

  return (
    <div className="a-shell">
      <a href="#noi-dung" className="skip-link">
        Bỏ qua điều hướng
      </a>
      <AdminSidebar officer={officer.data} />
      <div className="a-main">
        <header className="a-topbar">
          <h1 className="a-title">{title}</h1>
        </header>
        <main id="noi-dung" className="a-content">
          {body}
        </main>
      </div>
    </div>
  );
}
