"use client";

import { useState } from "react";
import { Button } from "@/design";
import { getRuntimeConfig } from "@/lib/runtimeConfig";

/**
 * Nút chuyển sang trang đăng nhập realm cán bộ (Keycloak, PKCE). Sàn không có ô mật khẩu nào:
 * yếu tố thứ nhất, thứ hai đều nhập trên trang của Keycloak (QT-A2).
 */
export function OfficerLoginButton() {
  const [error, setError] = useState<string | null>(null);
  // CẦN CHỐT: T2.1 — địa chỉ issuer realm cán bộ của bản triển khai (OFFICER_OIDC_ISSUER, đọc lúc chạy).
  const configured = Boolean(getRuntimeConfig().officerOidcIssuer);
  if (!configured) {
    return <p className="state__text">Bản triển khai này chưa cấu hình địa chỉ đăng nhập của hệ thống xác thực cán bộ.</p>;
  }
  async function go(): Promise<void> {
    setError(null);
    try {
      const { startOfficerLogin } = await import("./session");
      await startOfficerLogin(`${window.location.pathname}${window.location.search}`);
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : "Không mở được trang đăng nhập.");
    }
  }
  return (
    <>
      <Button size="sm" onClick={() => void go()}>
        Đăng nhập cổng quản trị
      </Button>
      {error ? (
        <p className="field__error" role="alert">
          {error}
        </p>
      ) : null}
    </>
  );
}
