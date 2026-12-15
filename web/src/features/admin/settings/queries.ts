"use client";

import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { normalizeSettings, type SettingHistoryItem, type SystemSetting } from "./settingsModel";

export const SETTINGS_KEY = ["admin", "settings"] as const;

export function useSettings() {
  return useQuery({
    queryKey: SETTINGS_KEY,
    queryFn: async (): Promise<SystemSetting[]> => normalizeSettings((await unwrap(api.transaction.GET("/admin/settings"))).data),
  });
}

export function useSettingHistory(pageSize = 5) {
  return useQuery({
    queryKey: [...SETTINGS_KEY, "history", pageSize],
    queryFn: async () => {
      const body = await unwrap(api.transaction.GET("/admin/settings/history", { params: { query: { page: 1, page_size: pageSize } } }));
      return { items: (body.data ?? []) as SettingHistoryItem[], total: body.meta?.total_items ?? null };
    },
  });
}

/** PUT /admin/settings/{key}: If-Match = version của khoá (QT-S4). Khoá cần lãnh đạo duyệt thì chỉ ghi đề nghị. */
export function putSetting(s: SystemSetting, value: unknown, changeNote: string) {
  return unwrap(
    api.transaction.PUT("/admin/settings/{key}", {
      params: { path: { key: s.key }, header: { "If-Match": String(s.version) } },
      body: { value, change_note: changeNote.trim() },
    }),
  );
}

/** Phê duyệt hoặc từ chối đề nghị đổi cấu hình (T4.C2, vai trò unit_leader; người duyệt khác người đề nghị). */
export function decideSetting(key: string, decision: "approve" | "reject", proposalId: string, note: string) {
  const body = { proposal_id: proposalId, ...(note.trim() ? { decision_note: note.trim() } : {}) };
  return decision === "approve"
    ? unwrap(api.transaction.POST("/admin/settings/{key}/approve", { params: { path: { key } }, body }))
    : unwrap(api.transaction.POST("/admin/settings/{key}/reject", { params: { path: { key } }, body }));
}
