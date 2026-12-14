// Phiên công dân trên ứng dụng: chỉ giữ trong bộ nhớ (token và thông tin hiển thị đã che), không ghi xuống thiết bị.
// Đóng ứng dụng là hết phiên; số định danh không lưu trên máy (luật riêng của bản di động, docs/07 mục 6.2 ý 5).
import { useQueryClient } from "@tanstack/react-query";
import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from "react";
import { setAccessToken } from "@/api/auth";
import { api } from "@/api/client";
import type { components } from "@/api/generated/identity-service";
import { loginWithVneid } from "./vneid";

type Citizen = components["schemas"]["Citizen"];

interface SessionValue {
  signedIn: boolean;
  citizen: Citizen | null;
  /** Công dân chưa khai báo lần đầu (C-06): thao tác nghiệp vụ bị chặn, phải hoàn tất trên cổng web. */
  requiresOnboarding: boolean;
  login: () => Promise<void>;
  logout: () => Promise<void>;
}

const SessionContext = createContext<SessionValue | null>(null);

export function SessionProvider({ children }: { children: ReactNode }) {
  const qc = useQueryClient();
  const [citizen, setCitizen] = useState<Citizen | null>(null);
  const [signedIn, setSignedIn] = useState(false);
  const [requiresOnboarding, setRequiresOnboarding] = useState(false);

  const login = useCallback(async () => {
    const pair = await loginWithVneid();
    setAccessToken(pair.access_token);
    setCitizen(pair.citizen ?? null);
    setRequiresOnboarding(Boolean(pair.requires_onboarding));
    setSignedIn(true);
  }, []);

  const logout = useCallback(async () => {
    try {
      await api.identity.POST("/auth/logout", {});
    } finally {
      setAccessToken(null);
      setCitizen(null);
      setSignedIn(false);
      setRequiresOnboarding(false);
      qc.clear();
    }
  }, [qc]);

  const value = useMemo(() => ({ signedIn, citizen, requiresOnboarding, login, logout }), [signedIn, citizen, requiresOnboarding, login, logout]);
  return <SessionContext.Provider value={value}>{children}</SessionContext.Provider>;
}

export function useSession(): SessionValue {
  const v = useContext(SessionContext);
  if (!v) throw new Error("useSession cần SessionProvider");
  return v;
}
