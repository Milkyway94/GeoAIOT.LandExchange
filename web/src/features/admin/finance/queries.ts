"use client";

// Lời gọi transaction-service cho A-07 qua client sinh từ contracts/openapi/transaction-service.openapi.yaml.
// Service chưa hiện thực (docs/13 bảng G-NOT-YET, T3.2): chạy với MSW dựng đúng hợp đồng.
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { MISMATCH_STATUSES, type EscrowStatus, type ResolveAction } from "./financeView";

/** status khai style form, explode false: a,b thay vì lặp tham số. */
const FORM_NO_EXPLODE = { array: { style: "form", explode: false } } as const;

export const ESCROW_PAGE_SIZE = 20;
export const RECON_PAGE_SIZE = 20;

export function useEscrowList(statuses: readonly EscrowStatus[], page: number) {
  return useQuery({
    queryKey: ["admin", "escrow", statuses, page],
    queryFn: () =>
      unwrap(
        api.transaction.GET("/admin/escrow", {
          params: { query: { ...(statuses.length ? { status: [...statuses] } : {}), page, page_size: ESCROW_PAGE_SIZE } },
          querySerializer: FORM_NO_EXPLODE,
        }),
      ),
    placeholderData: keepPreviousData,
  });
}

/** Số liệu tổng hợp: meta của trang cỡ 1 (EscrowListMeta), không dựa vào /admin/escrow/summary chưa có lược đồ. */
export function useEscrowMeta() {
  return useQuery({
    queryKey: ["admin", "escrow", "meta"],
    queryFn: async () => (await unwrap(api.transaction.GET("/admin/escrow", { params: { query: { page: 1, page_size: 1 } } }))).meta ?? null,
  });
}

export function useMismatches() {
  return useQuery({
    queryKey: ["admin", "reconciliations", "mismatch"],
    queryFn: () =>
      unwrap(
        api.transaction.GET("/admin/reconciliations", {
          params: { query: { status: [...MISMATCH_STATUSES], page: 1, page_size: RECON_PAGE_SIZE } },
          querySerializer: FORM_NO_EXPLODE,
        }),
      ),
  });
}

export function useReconciliations(page: number) {
  return useQuery({
    queryKey: ["admin", "reconciliations", "list", page],
    queryFn: () => unwrap(api.transaction.GET("/admin/reconciliations", { params: { query: { page, page_size: RECON_PAGE_SIZE } } })),
    placeholderData: keepPreviousData,
  });
}

/** Trạng thái đầu nối Kho bạc từ GET /admin/integrations; không đọc được thì không chặn nút (backend vẫn kiểm). */
export function useTreasuryConnector() {
  return useQuery({
    queryKey: ["admin", "integrations"],
    queryFn: () => unwrap(api.integration.GET("/admin/integrations")),
    retry: false,
  });
}

export function useRunReconciliation() {
  const qc = useQueryClient();
  return useMutation({
    // CẦN CHỐT: T3.3-RECON-RUN-BODY — lược đồ thân POST /admin/reconciliations/run chưa chốt; gửi thân rỗng.
    mutationFn: () => unwrap(api.transaction.POST("/admin/reconciliations/run", { body: {} })),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "reconciliations"] });
      void qc.invalidateQueries({ queryKey: ["admin", "escrow"] });
    },
  });
}

/** Tra id hồ sơ theo mã (GET /admin/cases?case_code=, trong phạm vi cán bộ) để gán thủ công. */
export async function findCaseIdByCode(code: string): Promise<string> {
  const body = await unwrap(api.transaction.GET("/admin/cases", { params: { query: { case_code: code.trim(), page_size: 1 } } }));
  const hit = (body.data ?? []).find((c) => c.case_code === code.trim());
  if (!hit?.id) throw new ApiError(404, "Không tìm thấy hồ sơ có mã này trong phạm vi của bạn.", "NOT_FOUND");
  return hit.id;
}

export interface ResolveInput {
  id: string;
  action: ResolveAction;
  note: string;
  caseCode?: string;
}

export function useResolveReconciliation() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: async (i: ResolveInput) => {
      const caseId = i.action === "manual_assign" && i.caseCode ? await findCaseIdByCode(i.caseCode) : undefined;
      return unwrap(
        api.transaction.POST("/admin/reconciliations/{id}/resolve", {
          params: { path: { id: i.id } },
          body: { resolution_action: i.action, resolution_note: i.note.trim(), ...(caseId ? { case_id: caseId } : {}) },
        }),
      );
    },
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "reconciliations"] });
      void qc.invalidateQueries({ queryKey: ["admin", "escrow", "meta"] });
    },
  });
}
