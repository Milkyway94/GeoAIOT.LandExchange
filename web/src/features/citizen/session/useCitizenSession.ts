"use client";

import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useCallback } from "react";
import { setAccessToken } from "@/api/auth";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/identity-service";

export type Citizen = components["schemas"]["Citizen"];

export const SESSION_ENDPOINT = "/dang-nhap/phien";
export const SESSION_QUERY_KEY = ["citizen-session"] as const;
export const ME_QUERY_KEY = ["me"] as const;

export interface CitizenSession {
  expiresAt: string;
}

/** Đọc phiên từ cookie httpOnly qua route cùng nguồn; null là chưa đăng nhập (không phải lỗi). */
async function fetchSession(): Promise<CitizenSession | null> {
  const res = await fetch(SESSION_ENDPOINT, { credentials: "same-origin", cache: "no-store" });
  if (res.status === 401) {
    setAccessToken(null);
    return null;
  }
  if (!res.ok) throw new Error("Không đọc được phiên đăng nhập.");
  const body = (await res.json()) as { data?: { access_token?: string; expires_at?: string } };
  const token = body.data?.access_token ?? null;
  setAccessToken(token);
  return token ? { expiresAt: body.data?.expires_at ?? "" } : null;
}

export function useCitizenSession() {
  return useQuery({ queryKey: SESSION_QUERY_KEY, queryFn: fetchSession, staleTime: 60_000, retry: false });
}

/** GET /me — chỉ gọi khi đã có phiên. Trường định danh chỉ đọc, lấy từ VNeID. */
export function useMe(enabled = true) {
  return useQuery({
    queryKey: ME_QUERY_KEY,
    queryFn: () => unwrap(api.identity.GET("/me")),
    enabled,
  });
}

/** Lưu token vừa nhận từ POST /auth/vneid/callback vào cookie httpOnly. */
export async function storeSession(accessToken: string, refreshToken: string): Promise<void> {
  const res = await fetch(SESSION_ENDPOINT, {
    method: "POST",
    credentials: "same-origin",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ access_token: accessToken, refresh_token: refreshToken }),
  });
  if (!res.ok) throw new Error("Không lưu được phiên đăng nhập.");
  setAccessToken(accessToken);
}

/** Đăng xuất: thu hồi phiên ở sàn và Keycloak (POST /auth/logout), rồi xoá cookie. */
export function useLogout() {
  const client = useQueryClient();
  return useCallback(async () => {
    try {
      await api.identity.POST("/auth/logout", { body: {} });
    } finally {
      await fetch(SESSION_ENDPOINT, { method: "DELETE", credentials: "same-origin" });
      setAccessToken(null);
      client.clear();
      window.location.assign("/");
    }
  }, [client]);
}

/** Hai chữ cái đầu của hai từ đầu như artboard: "Nguyễn Văn A" → "NV". */
export function initials(fullName: string | null | undefined): string {
  const words = (fullName ?? "").trim().split(/\s+/).filter(Boolean);
  if (words.length === 0) return "?";
  return words
    .slice(0, 2)
    .map((w) => w[0] ?? "")
    .join("")
    .toUpperCase();
}
