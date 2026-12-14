"use client";

// Danh mục phường, xã của cổng quản trị: GET /admin/admin-units (land-parcel-service, cụm quản trị, cần token cán bộ).
// Không gọi GET /admin-units công khai qua gateway quản trị (V2 lần 5, G-ADMIN-UNITS: đường công khai không thuộc cụm
// /admin/** nên gateway quản trị trả 404). Chỉ cấp phường, xã: không có cấp huyện.
import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/land-parcel-service";
import type { AdminUnit } from "@/features/public/catalog/catalogs";

/** Cỡ trang tối đa của tham số PageSize (common.yaml). Danh mục có 103 đơn vị nên cần hai trang. */
const PAGE_SIZE = 100;
/** Chặn vòng lặp khi máy chủ trả total_pages sai. */
const MAX_PAGES = 10;
const CATALOG_STALE_MS = 60 * 60 * 1000;

type AdminUnitAdmin = components["schemas"]["AdminUnitAdmin"];

/** AdminUnitAdmin (task T3.C0) sang dạng AdminUnitRef mà các bộ lọc dùng chung với vùng công khai. */
export function toAdminUnit(u: AdminUnitAdmin): AdminUnit {
  return { code: u.code, name: u.name, level: u.level, legacy_province_code: u.legacy_province_code ?? null, legacy_province_name: null };
}

async function fetchAllUnits(): Promise<{ data: AdminUnit[] }> {
  const out: AdminUnit[] = [];
  for (let page = 1; page <= MAX_PAGES; page += 1) {
    const body = await unwrap(api.landParcel.GET("/admin/admin-units", { params: { query: { page, page_size: PAGE_SIZE } } }));
    for (const u of body.data ?? []) {
      if (u.status === "active" && u.level !== "city") out.push(toAdminUnit(u));
    }
    const totalPages = body.meta?.total_pages ?? 1;
    if (page >= totalPages) break;
  }
  return { data: out };
}

/** Cùng dạng dữ liệu với useAdminUnits của vùng công khai ({ data: AdminUnit[] }) để các bộ lọc dùng lại được. */
export function useOfficerAdminUnits() {
  return useQuery({ queryKey: ["admin", "catalog", "admin-units"], queryFn: fetchAllUnits, staleTime: CATALOG_STALE_MS });
}

type UnitRef = { code?: string | null; name?: string | null } | null | undefined;

/**
 * Tên phường, xã: ưu tiên `name` trong bản ghi; thiếu thì tra danh mục quản trị theo mã; vẫn thiếu thì hiện mã,
 * không tự suy tên.
 */
export function unitLabel(ref: UnitRef, units: readonly AdminUnit[] | undefined): string {
  if (ref?.name) return ref.name;
  const code = ref?.code;
  if (!code) return "—";
  return units?.find((u) => u.code === code)?.name || code;
}

export function useUnitLabel(): (ref: UnitRef) => string {
  const q = useOfficerAdminUnits();
  const units = q.data?.data;
  return (ref) => unitLabel(ref, units);
}
