"use client";

// Bộ lọc hàng đợi lỗi đồng bộ trên URL (A-11): mã lỗi, trạng thái, đầu nối, trang, bản ghi đang mở.
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { PENDING_STATUSES, SYNC_ERROR_CODES, SYNC_ERROR_STATUSES, type SyncErrorCode, type SyncErrorStatus } from "./syncErrors";

export interface SyncErrorFilters {
  code: SyncErrorCode | "";
  /** "" = chờ xử lý (open + investigating), "all" = mọi trạng thái. */
  status: SyncErrorStatus | "" | "all";
  endpoint: string;
  page: number;
  /** id bản ghi đang xem chi tiết. */
  selected: string;
}

const ENDPOINT_RE = /^[a-z0-9_]{1,40}$/;
const UUID_RE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** Đọc từ query string; giá trị lạ bị bỏ, không đẩy nguyên văn vào lời gọi API. */
export function parseSyncErrorFilters(p: URLSearchParams): SyncErrorFilters {
  const code = p.get("ma_loi") ?? "";
  const status = p.get("trang_thai") ?? "";
  const endpoint = p.get("dau_noi") ?? "";
  const selected = p.get("loi") ?? "";
  return {
    code: (SYNC_ERROR_CODES as readonly string[]).includes(code) ? (code as SyncErrorCode) : "",
    status: status === "all" || (SYNC_ERROR_STATUSES as readonly string[]).includes(status) ? (status as SyncErrorStatus | "all") : "",
    endpoint: ENDPOINT_RE.test(endpoint) ? endpoint : "",
    page: Math.max(1, Number(p.get("trang")) || 1),
    selected: UUID_RE.test(selected) ? selected : "",
  };
}

export function serializeSyncErrorFilters(f: SyncErrorFilters): string {
  const q = new URLSearchParams();
  if (f.code) q.set("ma_loi", f.code);
  if (f.status) q.set("trang_thai", f.status);
  if (f.endpoint) q.set("dau_noi", f.endpoint);
  if (f.page > 1) q.set("trang", String(f.page));
  if (f.selected) q.set("loi", f.selected);
  return q.toString();
}

/** Tham số query của GET /admin/sync-errors theo bộ lọc. */
export function syncErrorQuery(f: SyncErrorFilters, pageSize: number) {
  const status: SyncErrorStatus[] | undefined = f.status === "all" ? undefined : f.status ? [f.status] : [...PENDING_STATUSES];
  return {
    ...(f.endpoint ? { endpoint_code: f.endpoint } : {}),
    ...(f.code ? { error_code: [f.code] } : {}),
    ...(status ? { status } : {}),
    page: f.page,
    page_size: pageSize,
  };
}

export function useSyncErrorFilters() {
  const p = useSearchParams();
  const router = useRouter();
  const pathname = usePathname();
  const f = parseSyncErrorFilters(new URLSearchParams(p?.toString() ?? ""));
  const update = (patch: Partial<SyncErrorFilters>, keepPage = false) => {
    const next = { ...f, ...(keepPage ? {} : { page: 1 }), ...patch };
    const s = serializeSyncErrorFilters(next);
    router.replace(`${pathname}${s ? `?${s}` : ""}`, { scroll: false });
  };
  return { f, update };
}
