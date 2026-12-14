"use client";

import { useUnitLabel } from "./adminUnits";

/** Tên phường, xã của một AdminUnitRef ở cổng quản trị; tra danh mục GET /admin/admin-units khi bản ghi thiếu tên. */
export function UnitName({ unit }: { unit: { code?: string | null; name?: string | null } | null | undefined }) {
  const label = useUnitLabel();
  return <>{label(unit)}</>;
}
