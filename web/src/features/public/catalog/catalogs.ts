// Danh mục công khai dùng chung cho bộ lọc của C-02, C-03, C-12 (docs/07 mục 2, task T1.C6):
// GET /admin-units (phường, xã) và GET /land-types (loại đất) của land-parcel-service. Không viết cứng danh mục.
import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/land-parcel-service";

export type AdminUnit = components["schemas"]["AdminUnitRef"];
export type LandType = components["schemas"]["LandTypePublic"];

/** Danh mục đổi rất ít; giữ trong bộ nhớ đệm phía trình duyệt một giờ. */
const CATALOG_STALE_MS = 60 * 60 * 1000;

/**
 * Chỉ dùng ở vùng công khai và cổng công dân. Cổng quản trị đi qua cụm gateway quản trị nên dùng
 * useOfficerAdminUnits (GET /admin/admin-units, đọc đủ các trang) ở features/admin/common/adminUnits.ts
 * (V2 lần 5, G-ADMIN-UNITS).
 */
export function useAdminUnits() {
  return useQuery({
    queryKey: ["catalog", "admin-units"],
    queryFn: () => unwrap(api.landParcel.GET("/admin-units")),
    staleTime: CATALOG_STALE_MS,
  });
}

export function useLandTypes() {
  return useQuery({
    queryKey: ["catalog", "land-types"],
    queryFn: () => unwrap(api.landParcel.GET("/land-types")),
    staleTime: CATALOG_STALE_MS,
  });
}

export interface AdminUnitGroup {
  key: string;
  label: string;
  units: readonly AdminUnit[];
}

/**
 * Nhóm phường, xã theo địa bàn trước sắp xếp (legacy_province_code), giữ thứ tự máy chủ trả.
 * Tên địa bàn cũ ưu tiên `legacy_province_name` của AdminUnitRef (hợp đồng T2.C1/T2.C2), sau đó
 * `legacyNames` (khối by_legacy_province của GET /digitization-coverage); thiếu cả hai thì ghi mã,
 * không tự suy tên (CẦN CHỐT: CC-99). Chỉ cấp phường, xã: không có cấp huyện.
 */
export function groupAdminUnits(units: readonly AdminUnit[], legacyNames: Readonly<Record<string, string>>): AdminUnitGroup[] {
  const keys: string[] = [];
  for (const u of units) {
    const key = u.legacy_province_code ?? "";
    if (u.level !== "city" && !keys.includes(key)) keys.push(key);
  }
  const nameOf = (key: string) => units.find((u) => (u.legacy_province_code ?? "") === key && u.legacy_province_name)?.legacy_province_name;
  return keys.map((key) => ({
    key,
    label: key ? (nameOf(key) ?? legacyNames[key] ?? `Địa bàn cũ ${key}`) : "Chưa xác định địa bàn cũ",
    units: units.filter((u) => u.level !== "city" && (u.legacy_province_code ?? "") === key),
  }));
}

/** Nhãn loại đất kiểu Search.dc.html: "Đất ở tại đô thị (ODT)". */
export function landTypeLabel(t: { code: string; name?: string }): string {
  return t.name ? `${t.name} (${t.code})` : t.code;
}

/** Tên loại đất theo mã, lấy từ GET /land-types (CC-136: pricing-service có thể thiếu `name`). */
export function landTypeName(types: readonly LandType[] | undefined, code: string | undefined, fallback?: string): string {
  if (!code) return fallback ?? "—";
  return types?.find((t) => t.code === code)?.name ?? fallback ?? code;
}
