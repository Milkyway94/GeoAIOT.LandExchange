// Danh sách người nhận thừa kế của C-19. Hàm thuần, có kiểm thử đơn vị. Phần nhận giữ bằng số nguyên
// (1/10.000 % hoặc 0,01 m²) để tổng đúng tuyệt đối 100%.
import type { components } from "@/api/generated/transaction-service";
import {
  AREA_DECIMALS,
  NATIONAL_ID_PATTERN,
  PCT_DECIMALS,
  formatScaled,
  fromApiNumber,
  isCreatorRow,
  parseScaled,
  partiesOf,
  shareTotal,
  toApiNumber,
  type ShareMode,
  type ShareTotal,
} from "./typeView";

type CaseParty = components["schemas"]["CaseParty"];
type PartyInput = NonNullable<components["schemas"]["CasePatchRequest"]["parties"]>[number];

export interface HeirRow {
  key: string;
  /** Số định danh đầy đủ vừa nhập; rỗng với dòng đọc từ máy chủ chưa nhập lại. */
  nationalId: string;
  /** Số đã che do máy chủ trả (dòng đã lưu). */
  masked: string | null;
  fullName: string | null;
  relation: string;
  share: string;
}

export function decimalsOf(mode: ShareMode): number {
  return mode === "percentage" ? PCT_DECIMALS : AREA_DECIMALS;
}

function shareText(units: number | null, mode: ShareMode): string {
  return units === null ? "" : formatScaled(units, decimalsOf(mode), 0).replace(/\./g, "");
}

function partyShareUnits(p: CaseParty, mode: ShareMode): number | null {
  return mode === "percentage" ? fromApiNumber(p.share_pct, PCT_DECIMALS) : fromApiNumber(p.share_area_m2, AREA_DECIMALS);
}

/** Dòng của người khai (không sửa được qua PATCH: dòng người lập hồ sơ được giữ nguyên, docs/04 QT-C9a). */
export function creatorHeir(parties: readonly CaseParty[] | undefined, meMasked: string | null | undefined): CaseParty | null {
  return partiesOf(parties, "heir").find((p) => isCreatorRow(p, meMasked)) ?? null;
}

export function creatorShareUnits(creator: CaseParty | null, mode: ShareMode): number {
  return creator ? (partyShareUnits(creator, mode) ?? 0) : 0;
}

/** Dòng người nhận đã lưu (trừ người khai) thành dòng sửa được. */
export function heirRowsFromParties(parties: readonly CaseParty[] | undefined, meMasked: string | null | undefined, mode: ShareMode): HeirRow[] {
  return partiesOf(parties, "heir")
    .filter((p) => !isCreatorRow(p, meMasked))
    .map((p, i) => ({
      key: p.id ?? `saved-${i}`,
      nationalId: "",
      masked: p.national_id_masked ?? null,
      fullName: p.full_name ?? null,
      relation: p.relation_to_subject ?? "",
      share: shareText(partyShareUnits(p, mode), mode),
    }));
}

export function rowShareUnits(row: HeirRow, mode: ShareMode): number | null {
  return parseScaled(row.share, decimalsOf(mode));
}

/** Tổng gồm phần của người khai và các dòng đang sửa; dòng nhập sai dạng tính là 0 (đã báo lỗi tại dòng). */
export function heirTotal(rows: readonly HeirRow[], creatorUnits: number, hasCreator: boolean, mode: ShareMode, parcelAreaUnits: number): ShareTotal {
  const shares = rows.map((r) => rowShareUnits(r, mode) ?? 0);
  return shareTotal(mode, hasCreator ? [creatorUnits, ...shares] : shares, parcelAreaUnits);
}

export interface HeirValidation {
  rowErrors: Record<string, { nationalId?: string; share?: string }>;
  parties: PartyInput[] | null;
}

/**
 * Kiểm từng dòng và dựng các bên gửi trong PATCH (vai heir). PATCH thay mọi bên trừ người lập hồ sơ, nên mọi dòng phải có
 * số định danh đầy đủ; dòng đã lưu chỉ còn số đã che thì phải nhập lại (CẦN CHỐT: T3.5-PARTY-KEEP).
 */
export function validateHeirs(rows: readonly HeirRow[], mode: ShareMode): HeirValidation {
  const rowErrors: HeirValidation["rowErrors"] = {};
  const parties: PartyInput[] = [];
  const seen = new Set<string>();
  for (const r of rows) {
    const err: { nationalId?: string; share?: string } = {};
    if (!NATIONAL_ID_PATTERN.test(r.nationalId)) {
      err.nationalId = r.masked
        ? "Nhập lại số định danh đầy đủ: hệ thống chỉ trả số đã che, cần nhập lại khi lưu thay đổi danh sách."
        : "Số định danh cá nhân gồm 12 chữ số.";
    } else if (seen.has(r.nationalId)) {
      err.nationalId = "Người nhận này đã có trong danh sách.";
    }
    seen.add(r.nationalId);
    const units = rowShareUnits(r, mode);
    if (units === null || units <= 0) {
      err.share = mode === "percentage" ? "Nhập phần trăm lớn hơn 0, tối đa bốn chữ số thập phân." : "Nhập diện tích lớn hơn 0, tối đa hai chữ số thập phân.";
    }
    if (err.nationalId || err.share) {
      rowErrors[r.key] = err;
      continue;
    }
    const value = toApiNumber(units ?? 0, decimalsOf(mode));
    parties.push({
      role: "heir",
      party_kind: "citizen",
      national_id: r.nationalId,
      relation_to_subject: r.relation.trim() || null,
      ...(mode === "percentage" ? { share_pct: value } : { share_area_m2: value }),
    });
  }
  return { rowErrors, parties: Object.keys(rowErrors).length === 0 ? parties : null };
}
