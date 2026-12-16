// Mô hình màn A-13 Bản đồ chuyển đổi địa chỉ hành chính (AddressMapping.dc.html), task T4.7.
import type { components as Lp } from "@/api/generated/land-parcel-service";
import type { BadgeTone } from "@/design";
import { legacyProvinces } from "@/lib/locality";

export type Mapping = Lp["schemas"]["AdminUnitMapping"];
export type Confidence = NonNullable<Mapping["confidence"]>;
export type MappingKind = "one_one" | "many_one" | "one_many";

export const CONFIDENCE_VIEW: Readonly<Record<Confidence, { label: string; tone: BadgeTone }>> = {
  exact: { label: "Tự động — khớp mã", tone: "ok" },
  probable: { label: "Tự động — khớp tên", tone: "i" },
  needs_officer_confirmation: { label: "Chờ cán bộ xử lý", tone: "w" },
};

export const KIND_LABEL: Readonly<Record<MappingKind, string>> = {
  one_one: "một–một",
  many_one: "nhiều–một",
  one_many: "một–nhiều",
};

/**
 * Địa bàn trước sắp xếp 01/7/2025 của bản triển khai: cấu hình lúc chạy LEGACY_PROVINCES (task T4.27, src/lib/locality.ts),
 * không viết cứng mã tỉnh. Tên hiển thị kèm "(cũ)". CẦN CHỐT: T4.7-LEGACY-PROVINCE-CODE.
 */
export function legacyProvinceOptions(): { code: string; name: string }[] {
  return legacyProvinces().map((p) => ({ code: p.code, name: `${p.name} (cũ)` }));
}

export function legacyProvinceName(code: string | null | undefined): string {
  if (!code) return "—";
  return legacyProvinceOptions().find((p) => p.code === code)?.name ?? code;
}

/**
 * Kiểu ánh xạ suy từ bảng ánh xạ: một đơn vị cũ tách vào nhiều đơn vị mới (hoặc is_ambiguous) là một–nhiều; nhiều đơn
 * vị cũ gộp vào một đơn vị mới là nhiều–một; còn lại một–một.
 */
export function mappingKind(m: Mapping, all: readonly Mapping[]): MappingKind {
  const sameOld = all.filter((x) => x.old_unit_code === m.old_unit_code).length;
  if (m.is_ambiguous || sameOld > 1) return "one_many";
  const sameNew = all.filter((x) => x.new_unit_code === m.new_unit_code).length;
  return sameNew > 1 ? "many_one" : "one_one";
}

/** Đơn vị cũ cần cán bộ quyết định theo tờ bản đồ và số thửa (một–nhiều), mỗi đơn vị cũ một dòng. */
export function oneToManyGroups(all: readonly Mapping[]): { oldCode: string; label: string; targets: Mapping[] }[] {
  const out = new Map<string, Mapping[]>();
  for (const m of all) {
    if (!m.old_unit_code) continue;
    if (mappingKind(m, all) !== "one_many") continue;
    out.set(m.old_unit_code, [...(out.get(m.old_unit_code) ?? []), m]);
  }
  return [...out.entries()].map(([oldCode, targets]) => ({
    oldCode,
    label: targets[0]?.legacy_address_text ?? oldCode,
    targets,
  }));
}
