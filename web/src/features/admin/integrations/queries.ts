"use client";

// Lời gọi integration-gateway cho màn A-11 qua client sinh từ contracts/openapi/integration-gateway.openapi.yaml.
import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { newIdempotencyKey } from "../common/decisions";
import { syncErrorQuery, type SyncErrorFilters } from "./filters";
import { PENDING_STATUSES, type ResolveBody, type SyncErrorCode, type SyncJobType } from "./syncErrors";

/** error_code và status khai style form, explode false: a,b thay vì lặp tham số. */
const FORM_NO_EXPLODE = { array: { style: "form", explode: false } } as const;

export const SYNC_ERROR_PAGE_SIZE = 20;
export const SYNC_JOB_PAGE_SIZE = 10;

export function useIntegrations() {
  return useQuery({ queryKey: ["admin", "integrations"], queryFn: () => unwrap(api.integration.GET("/admin/integrations")) });
}

export function useSyncErrors(f: SyncErrorFilters) {
  return useQuery({
    queryKey: ["admin", "sync-errors", "list", { code: f.code, status: f.status, endpoint: f.endpoint, page: f.page }],
    queryFn: () =>
      unwrap(
        api.integration.GET("/admin/sync-errors", {
          params: { query: syncErrorQuery(f, SYNC_ERROR_PAGE_SIZE) },
          querySerializer: FORM_NO_EXPLODE,
        }),
      ),
    placeholderData: keepPreviousData,
  });
}

/** Số bản ghi chờ xử lý theo một mã lỗi: total_items của trang cỡ 1, không cần endpoint tổng hợp riêng. */
export function useSyncErrorGroup(code: SyncErrorCode, endpoint: string) {
  return useQuery({
    queryKey: ["admin", "sync-errors", "group", code, endpoint],
    queryFn: async () => {
      const body = await unwrap(
        api.integration.GET("/admin/sync-errors", {
          params: { query: { error_code: [code], status: [...PENDING_STATUSES], page_size: 1, ...(endpoint ? { endpoint_code: endpoint } : {}) } },
          querySerializer: FORM_NO_EXPLODE,
        }),
      );
      return { total: body.meta?.total_items ?? null, sample: body.data?.[0] ?? null };
    },
  });
}

export function useSyncError(id: string) {
  return useQuery({
    queryKey: ["admin", "sync-errors", "detail", id],
    queryFn: () => unwrap(api.integration.GET("/admin/sync-errors/{id}", { params: { path: { id } } })),
    enabled: id !== "",
  });
}

export function useResolveSyncError(id: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: ResolveBody) => unwrap(api.integration.POST("/admin/sync-errors/{id}/resolve", { params: { path: { id } }, body })),
    onSuccess: (res) => {
      qc.setQueryData(["admin", "sync-errors", "detail", id], res);
      void qc.invalidateQueries({ queryKey: ["admin", "sync-errors", "list"] });
      void qc.invalidateQueries({ queryKey: ["admin", "sync-errors", "group"] });
      void qc.invalidateQueries({ queryKey: ["admin", "integrations"] });
    },
  });
}

export function useSyncJobs(page: number, enabled = true) {
  return useQuery({
    enabled,
    queryKey: ["admin", "sync-jobs", page],
    queryFn: () => unwrap(api.integration.GET("/admin/sync-jobs", { params: { query: { page, page_size: SYNC_JOB_PAGE_SIZE } } })),
    placeholderData: keepPreviousData,
  });
}

/** POST /admin/sync-jobs: Idempotency-Key bắt buộc, sinh một lần cho mỗi lần mở hộp thoại. */
export function useCreateSyncJob(idempotencyKey: string = newIdempotencyKey()) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (input: { endpoint_code: string; job_type: SyncJobType }) =>
      unwrap(
        api.integration.POST("/admin/sync-jobs", {
          params: { header: { "Idempotency-Key": idempotencyKey } },
          body: input,
        }),
      ),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "sync-jobs"] });
      void qc.invalidateQueries({ queryKey: ["admin", "integrations"] });
    },
  });
}

export const API_CALL_PAGE_SIZE = 20;

/** GET /admin/integrations/api-calls: phân trang theo con trỏ do máy chủ sinh; client không tự dựng con trỏ. */
export function useApiCalls(cursor: string | undefined) {
  return useQuery({
    queryKey: ["admin", "api-calls", cursor ?? ""],
    queryFn: () =>
      unwrap(api.integration.GET("/admin/integrations/api-calls", { params: { query: { limit: API_CALL_PAGE_SIZE, ...(cursor ? { cursor } : {}) } } })),
    placeholderData: keepPreviousData,
  });
}

export function useRetentionPolicies() {
  return useQuery({
    queryKey: ["admin", "retention-policies"],
    queryFn: () => unwrap(api.document.GET("/admin/retention-policies", { params: { query: { page: 1, page_size: 100 } } })),
    retry: false,
  });
}

export interface ApiCallExportInput {
  format: "csv" | "xlsx";
  purpose: string;
  filters: Readonly<Record<string, string>>;
}

/**
 * POST /admin/integrations/api-calls/export. CẦN CHỐT: T3.3-APICALL-EXPORT-BODY — thân khai `type: object` chưa có
 * lược đồ; gửi theo các trường của POST /admin/exports (format, purpose, filters) vì QT-IL7 bảo kết xuất đi luồng đó.
 */
export function useExportApiCalls() {
  return useMutation({
    mutationFn: (i: ApiCallExportInput) =>
      unwrap(
        api.integration.POST("/admin/integrations/api-calls/export", {
          // Lược đồ sinh ra là object không thuộc tính ({ [k]: never }); ép kiểu có chủ đích tới khi hợp đồng chốt.
          body: { format: i.format, purpose: i.purpose, filters: { ...i.filters } } as unknown as Record<string, never>,
        }),
      ),
  });
}
