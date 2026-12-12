"use client";

import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import type { components as Tx } from "@/api/generated/transaction-service";

export type OfficerCaseSummary = Tx["schemas"]["OfficerCaseSummary"];
export type OfficerCaseDetail = Tx["schemas"]["OfficerCaseDetail"];

/**
 * Route dùng mã hồ sơ đọc được (/admin/ho-so/:case_code, docs/07 mục 6.1) nhưng GET /admin/cases/{id}
 * nhận uuid. Tra uuid qua GET /admin/cases?q=<mã> và chỉ nhận dòng khớp đúng mã.
 * CẦN CHỐT: T2.9-CASE-BY-CODE — hợp đồng nên cho tra chi tiết theo case_code để bỏ bước này.
 */
export async function resolveCaseId(caseCode: string): Promise<string> {
  const res = await unwrap(api.transaction.GET("/admin/cases", { params: { query: { q: caseCode, page_size: 5 } } }));
  const hit = (res.data ?? []).find((c) => c.case_code === caseCode);
  if (!hit?.id) throw new ApiError(404, "Không tìm thấy hồ sơ trong phạm vi dữ liệu của bạn.", "NOT_FOUND");
  return hit.id;
}

export function useCaseDetail(caseCode: string) {
  return useQuery({
    queryKey: ["admin", "case", caseCode],
    queryFn: async (): Promise<OfficerCaseDetail> => {
      const id = await resolveCaseId(caseCode);
      const res = await unwrap(api.transaction.GET("/admin/cases/{id}", { params: { path: { id } } }));
      if (!res.data) throw new ApiError(404, "Không tìm thấy hồ sơ trong phạm vi dữ liệu của bạn.", "NOT_FOUND");
      return res.data;
    },
    enabled: caseCode !== "",
  });
}

export function useVerification(caseId: string | undefined) {
  return useQuery({
    queryKey: ["admin", "case", "verification", caseId],
    queryFn: async () => {
      const res = await unwrap(api.transaction.GET("/admin/cases/{id}/verification", { params: { path: { id: caseId as string } } }));
      if (!res.data) throw new ApiError(404, "Không có bảng kiểm Điều 55 cho hồ sơ này.", "NOT_FOUND");
      return res.data;
    },
    enabled: Boolean(caseId),
  });
}

const SLA_PAUSED: readonly string[] = ["awaiting_supplement", "suspended"];

/** Nhãn thời hạn ở cột SLA (TransactionCases.dc.html). */
export function slaLabel(c: Pick<OfficerCaseSummary, "sla_breached" | "sla_breach_days" | "current_step_due_at" | "state">, now: Date): { text: string; tone: "e" | "w" | "ok" | "m" } {
  if (c.state && SLA_PAUSED.includes(c.state)) return { text: "Đã dừng đếm", tone: "m" };
  if (c.sla_breached) return { text: c.sla_breach_days ? `Quá ${c.sla_breach_days} ngày` : "Quá hạn", tone: "e" };
  if (!c.current_step_due_at) return { text: "—", tone: "m" };
  const days = Math.ceil((new Date(c.current_step_due_at).getTime() - now.getTime()) / 86_400_000);
  if (days <= 1) return { text: "Còn 1 ngày", tone: "w" };
  return { text: `Còn ${days} ngày`, tone: "ok" };
}
