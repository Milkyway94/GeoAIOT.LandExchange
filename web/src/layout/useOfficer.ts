"use client";

import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/identity-service";

export type OfficerSelf = components["schemas"]["OfficerSelf"];

/** Cán bộ đang đăng nhập (GET /admin/me). Vai trò và phạm vi đọc từ sàn, không từ token (D-08). */
export function useOfficer() {
  return useQuery({
    queryKey: ["admin", "me"],
    queryFn: async (): Promise<OfficerSelf> => {
      const body = await unwrap(api.identity.GET("/admin/me"));
      if (!body.data) throw new Error("Phản hồi /admin/me thiếu data");
      return body.data;
    },
  });
}
