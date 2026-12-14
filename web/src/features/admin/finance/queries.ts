"use client";

// Lời gọi transaction-service cho A-07 qua client sinh từ contracts/openapi/transaction-service.openapi.yaml.
// Service chưa hiện thực (docs/13 bảng G-NOT-YET, T3.2): chạy với MSW dựng đúng hợp đồng.
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import {
  MISMATCH_STATUSES,
  escrowQuery,
  type EscrowDeposit,
  type EscrowFilters,
  type EscrowStatus,
  type ResolveAction,
} from "./financeView";

/** status khai style form, explode false: a,b thay vì lặp tham số. */
const FORM_NO_EXPLODE = { array: { style: "form", explode: false } } as const;

export const ESCROW_PAGE_SIZE = 20;
export const RECON_PAGE_SIZE = 20;

/** Bảng tiền cọc: lọc trạng thái, mã hồ sơ, ngày nộp cọc ở máy chủ (QT-F24). */
export function useEscrowList(filters: EscrowFilters, page: number, fixed?: readonly EscrowStatus[]) {
  const query = escrowQuery(filters, fixed);
  return useQuery({
    queryKey: ["admin", "escrow", "list", query, page],
    queryFn: () =>
      unwrap(
        api.transaction.GET("/admin/escrow", {
          params: { query: { ...query, page, page_size: ESCROW_PAGE_SIZE } },
          querySerializer: FORM_NO_EXPLODE,
        }),
      ),
    placeholderData: keepPreviousData,
  });
}

/** Số liệu tổng hợp theo kỳ thu ngân sách (GET /admin/escrow/summary, EscrowSummary; QT-F24). */
export function useEscrowSummary(period: { from: string; to: string } | null) {
  return useQuery({
    queryKey: ["admin", "escrow", "summary", period?.from ?? "", period?.to ?? ""],
    queryFn: () =>
      unwrap(api.transaction.GET("/admin/escrow/summary", { params: { query: period ? { from: period.from, to: period.to } : {} } })),
    placeholderData: keepPreviousData,
  });
}

/** Số tài khoản tạm giữ đã che: chỉ có trong meta của GET /admin/escrow (EscrowSummary không có trường này). */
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
    // QT-F20: thân là đối tượng rỗng; cửa sổ sao kê do hệ thống tính, cán bộ không chọn khoảng.
    mutationFn: async () => (await unwrap(api.transaction.POST("/admin/reconciliations/run", { body: {} }))).data ?? null,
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

function useInvalidateEscrow() {
  const qc = useQueryClient();
  return () => void qc.invalidateQueries({ queryKey: ["admin", "escrow"] });
}

/** Ghi nhận mở tranh chấp tiền cọc (QT-F16): If-Match là version khoản cọc, không ký số theo hợp đồng. */
export function useOpenDispute() {
  const invalidate = useInvalidateEscrow();
  return useMutation({
    mutationFn: (i: { deposit: EscrowDeposit; note: string }) =>
      unwrap(
        api.transaction.POST("/admin/escrow/{id}/dispute", {
          params: { path: { id: i.deposit.id ?? "" }, header: { "If-Match": String(i.deposit.version ?? "") } },
          body: { dispute_note: i.note.trim() },
        }),
      ),
    onSuccess: invalidate,
  });
}

export type DisputeCloseRequest = components["schemas"]["EscrowDisputeCloseRequest"];

/** Ghi nhận căn cứ đóng tranh chấp (QT-F17): thân đã có khối signature; Idempotency-Key một lần cho mỗi lần mở hộp thoại. */
export function useCloseDispute(idempotencyKey: string) {
  const invalidate = useInvalidateEscrow();
  return useMutation({
    mutationFn: (i: { deposit: EscrowDeposit; ifMatch: string; body: DisputeCloseRequest }) =>
      unwrap(
        api.transaction.POST("/admin/escrow/{id}/dispute/close", {
          params: { path: { id: i.deposit.id ?? "" }, header: { "If-Match": i.ifMatch, "Idempotency-Key": idempotencyKey } },
          body: i.body,
        }),
      ),
    onSuccess: invalidate,
  });
}
