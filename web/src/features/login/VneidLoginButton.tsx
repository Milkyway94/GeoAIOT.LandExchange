"use client";

import { useMutation } from "@tanstack/react-query";
import { ChevronRight, Fingerprint } from "lucide-react";
import { useSearchParams } from "next/navigation";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { rememberLoginAttempt } from "@/features/citizen/session/loginAttempt";
import { safeReturnPath } from "@/features/citizen/session/session";

export { safeReturnPath };

/** Route xử lý quay về từ VNeID (C-05). */
export const CALLBACK_PATH = "/dang-nhap/xu-ly";

/**
 * `redirect_uri` gửi cho GET /auth/vneid/authorize-url (docs/04 QT-VR1, QT-VR2): đúng `<origin>/dang-nhap/xu-ly`,
 * không chuỗi truy vấn, không phân đoạn `#`. identity-service và Keycloak so khớp tuyệt đối với giá trị này.
 */
export function citizenRedirectUri(origin: string): string {
  return `${new URL(origin).origin}${CALLBACK_PATH}`;
}

/**
 * Đường đăng nhập duy nhất của công dân (CLAUDE.md ràng buộc 4, D-08): lấy địa chỉ uỷ quyền
 * từ GET /auth/vneid/authorize-url rồi chuyển sang realm công dân của Keycloak → VNeID.
 * Đích quay lại không đi trong `redirect_uri` mà lưu ở sessionStorage gắn với `state` (QT-VR3), dùng một lần.
 */
export function VneidLoginButton() {
  const search = useSearchParams();

  const login = useMutation({
    mutationFn: async () => {
      const origin = window.location.origin;
      // Kiểm lần một lúc lưu (QT-VR4); lần hai ở /dang-nhap/xu-ly lúc dùng.
      const returnTo = safeReturnPath(search.get("quay_lai"), origin);
      const body = await unwrap(
        api.identity.GET("/auth/vneid/authorize-url", { params: { query: { redirect_uri: citizenRedirectUri(origin) } } }),
      );
      const url = body.data?.authorize_url;
      const state = body.data?.state;
      if (!url || !state) throw new Error("Thiếu địa chỉ uỷ quyền");
      // Giữ state để đối chiếu ở bước quay về (chống giả mạo yêu cầu), cùng đích quay lại.
      rememberLoginAttempt({ state, returnTo });
      return url;
    },
    onSuccess: (url) => window.location.assign(url),
  });

  return (
    <div className="l-methods">
      <button
        type="button"
        className="l-method"
        onClick={() => login.mutate()}
        disabled={login.isPending}
        aria-describedby={login.isError ? "l-error" : undefined}
      >
        <span className="l-method__icon" aria-hidden="true">
          <Fingerprint size={22} />
        </span>
        <span className="l-method__text">
          <span className="l-method__title">Đăng nhập bằng VNeID</span>
          <span className="l-method__sub">
            {login.isPending ? "Đang chuyển sang VNeID…" : "Tài khoản định danh điện tử quốc gia"}
          </span>
        </span>
        <ChevronRight size={18} aria-hidden="true" className="l-method__chev" />
      </button>
      {login.isError ? (
        <div id="l-error" className="l-error" role="alert">
          Hệ thống định danh VNeID chưa phản hồi. Đây là lỗi của hệ thống định danh, không phải của tài khoản
          bạn. Vui lòng thử lại sau ít phút.
        </div>
      ) : null}
    </div>
  );
}
