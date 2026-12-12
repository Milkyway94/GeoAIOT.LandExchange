"use client";

import { useMutation } from "@tanstack/react-query";
import { ChevronRight, Fingerprint } from "lucide-react";
import { useSearchParams } from "next/navigation";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { rememberLoginAttempt } from "@/features/citizen/session/loginAttempt";
import { safeReturnPath } from "@/features/citizen/session/session";

export { safeReturnPath };

/**
 * Đường đăng nhập duy nhất của công dân (CLAUDE.md ràng buộc 4, D-08): lấy địa chỉ uỷ quyền
 * từ GET /auth/vneid/authorize-url rồi chuyển sang realm công dân của Keycloak → VNeID.
 */
export function VneidLoginButton() {
  const search = useSearchParams();
  const returnTo = safeReturnPath(search.get("quay_lai"));

  const login = useMutation({
    mutationFn: async () => {
      const redirect = new URL("/dang-nhap/xu-ly", window.location.origin);
      redirect.searchParams.set("quay_lai", returnTo);
      const body = await unwrap(
        api.identity.GET("/auth/vneid/authorize-url", { params: { query: { redirect_uri: redirect.toString() } } }),
      );
      const url = body.data?.authorize_url;
      if (!url) throw new Error("Thiếu địa chỉ uỷ quyền");
      // Giữ state để đối chiếu ở bước quay về (chống giả mạo yêu cầu), cùng đường quay lại.
      rememberLoginAttempt({ state: body.data?.state ?? "", returnTo });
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
