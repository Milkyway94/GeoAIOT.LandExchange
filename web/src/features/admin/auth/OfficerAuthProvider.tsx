"use client";

import { useEffect, useState, type ReactNode } from "react";
import { Button, ErrorState, LoadingState } from "@/design";
import { isMockingEnabled } from "@/lib/env";
import { exchangeCode, officerOidcConfig, parseCallback } from "./oidc";
import { clearTokens, installOfficerAuth, saveTokens, startOfficerLogin, takePending } from "./session";

type Phase = { kind: "ready" } | { kind: "exchanging" } | { kind: "error"; message: string };

/** Bỏ code, state khỏi thanh địa chỉ để mã uỷ quyền không nằm lại trong lịch sử trình duyệt. */
function stripCallbackParams(target: string): void {
  window.history.replaceState(null, "", target);
}

async function completeLogin(code: string, state: string): Promise<string> {
  const pending = takePending();
  if (!pending || pending.state !== state) {
    throw new Error("Phiên đăng nhập không khớp hoặc đã hết hạn. Vui lòng đăng nhập lại.");
  }
  const cfg = officerOidcConfig(window.location.origin);
  if (!cfg) throw new Error("Chưa cấu hình địa chỉ đăng nhập realm cán bộ.");
  const set = await exchangeCode(cfg, code, pending.verifier, (u, i) => globalThis.fetch(u, i));
  saveTokens(set);
  return pending.returnTo;
}

/**
 * Bọc cổng quản trị: cài middleware gắn token cán bộ, và hoàn tất bước đổi code lấy token khi
 * Keycloak chuyển về /admin?code=…&state=…. Chỉ dựng cây con sau khi xong để /admin/me mang token.
 * Khi chạy với MSW (dữ liệu giả lập) không có Keycloak nên bỏ qua bước này.
 */
export function OfficerAuthProvider({ children }: { children: ReactNode }) {
  const [phase, setPhase] = useState<Phase>({ kind: "exchanging" });

  useEffect(() => {
    installOfficerAuth();
    if (isMockingEnabled()) {
      setPhase({ kind: "ready" });
      return;
    }
    const cb = parseCallback(window.location.search);
    if (!cb) {
      setPhase({ kind: "ready" });
      return;
    }
    if (cb.kind === "error") {
      stripCallbackParams(window.location.pathname);
      setPhase({ kind: "error", message: "Hệ thống xác thực không hoàn tất đăng nhập. Vui lòng thử lại." });
      return;
    }
    let cancelled = false;
    completeLogin(cb.code, cb.state)
      .then((returnTo) => {
        stripCallbackParams(returnTo);
        if (!cancelled) setPhase({ kind: "ready" });
      })
      .catch((err: unknown) => {
        clearTokens();
        stripCallbackParams(window.location.pathname);
        if (!cancelled) setPhase({ kind: "error", message: err instanceof Error ? err.message : "Không hoàn tất được đăng nhập." });
      });
    return () => {
      cancelled = true;
    };
  }, []);

  if (phase.kind === "exchanging") return <LoadingState label="Đang hoàn tất đăng nhập cán bộ" />;
  if (phase.kind === "error") {
    return (
      <div className="a-auth-error">
        <ErrorState blockName="Đăng nhập cán bộ" message={phase.message} />
        <Button size="sm" onClick={() => void startOfficerLogin("/admin")}>
          Đăng nhập lại
        </Button>
      </div>
    );
  }
  return <>{children}</>;
}
