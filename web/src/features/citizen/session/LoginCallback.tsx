"use client";

import { useQueryClient } from "@tanstack/react-query";
import { useRouter, useSearchParams } from "next/navigation";
import { useEffect, useRef, useState } from "react";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { ButtonLink } from "@/design";
import { clearLoginAttempt, readLoginAttempt } from "./loginAttempt";
import { safeReturnPath } from "./session";
import { SESSION_QUERY_KEY, storeSession } from "./useCitizenSession";

export type CallbackFailure = "cancelled" | "state_mismatch" | "level_insufficient" | "idp_unavailable";

/** Phân loại lỗi bước quay về; giao diện không gợi ý cách đăng nhập khác ngoài VNeID (docs/07 C-05). */
export function classifyCallbackError(error: unknown): CallbackFailure {
  if (error instanceof ApiError && error.code === "AUTH_IDENTITY_LEVEL_INSUFFICIENT") return "level_insufficient";
  return "idp_unavailable";
}

const FAILURE_TEXT: Record<CallbackFailure, { title: string; text: string }> = {
  cancelled: {
    title: "Bạn chưa hoàn tất đăng nhập trên VNeID",
    text: "Lượt đăng nhập đã bị huỷ hoặc hết hạn trên ứng dụng VNeID. Bấm đăng nhập lại để bắt đầu lượt mới.",
  },
  state_mismatch: {
    title: "Lượt đăng nhập không còn hợp lệ",
    text: "Trang quay về không khớp với lượt đăng nhập bạn đã bắt đầu, có thể do mở ở thẻ trình duyệt khác hoặc đã quá lâu. Vì an toàn, hãy đăng nhập lại.",
  },
  level_insufficient: {
    title: "Cần tài khoản định danh điện tử VNeID mức 2",
    text: "Tài khoản VNeID của bạn chưa ở mức 2. Nâng mức định danh trên ứng dụng VNeID hoặc tại Công an phường, xã nơi cư trú, rồi đăng nhập lại.",
  },
  idp_unavailable: {
    title: "Hệ thống định danh VNeID chưa phản hồi",
    text: "Đây là lỗi của hệ thống định danh, không phải của tài khoản bạn. Vui lòng thử lại sau ít phút.",
  },
};

/** Bước quay về từ realm công dân (docs/04 mục 2.1): đổi code lấy token, lưu phiên, chuyển trang. */
export function LoginCallback() {
  const params = useSearchParams();
  const router = useRouter();
  const client = useQueryClient();
  const [failure, setFailure] = useState<CallbackFailure | null>(null);
  const started = useRef(false);

  useEffect(() => {
    if (started.current) return;
    started.current = true;
    const code = params.get("code");
    const state = params.get("state");
    const attempt = readLoginAttempt();
    if (params.get("error") || !code) {
      clearLoginAttempt();
      setFailure("cancelled");
      return;
    }
    if (!state || !attempt || attempt.state !== state) {
      clearLoginAttempt();
      setFailure("state_mismatch");
      return;
    }
    // Kiểm lần hai lúc dùng (QT-VR4): sessionStorage sửa được từ trình duyệt.
    const returnTo = safeReturnPath(attempt.returnTo, window.location.origin);
    void (async () => {
      try {
        const body = await unwrap(
          api.identity.POST("/auth/vneid/callback", {
            // Không gửi code_verifier: identity-service giữ verifier theo state (hợp đồng T2.C2).
            body: { code, state },
          }),
        );
        // Đích quay lại dùng một lần (QT-VR3): xoá ngay sau khi callback trả kết quả.
        clearLoginAttempt();
        const pair = body.data;
        if (!pair) throw new ApiError(502, "Thiếu token");
        await storeSession(pair.access_token, pair.refresh_token);
        await client.invalidateQueries({ queryKey: SESSION_QUERY_KEY });
        const target = pair.requires_onboarding
          ? `/hoan-thien-ho-so?quay_lai=${encodeURIComponent(returnTo)}`
          : returnTo;
        router.replace(target);
      } catch (err) {
        clearLoginAttempt();
        setFailure(classifyCallbackError(err));
      }
    })();
  }, [params, router, client]);

  if (!failure) {
    return (
      <div className="l-methods" role="status" aria-live="polite">
        <p className="l-lead">Đang hoàn tất đăng nhập bằng VNeID…</p>
      </div>
    );
  }
  const view = FAILURE_TEXT[failure];
  return (
    <div className="l-methods">
      <div className="l-error" role="alert">
        <strong>{view.title}.</strong> {view.text}
      </div>
      <ButtonLink href="/dang-nhap">Đăng nhập lại bằng VNeID</ButtonLink>
    </div>
  );
}
