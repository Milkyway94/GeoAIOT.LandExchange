// Danh sách người nhận thừa kế của C-19. Hàm thuần, có kiểm thử đơn vị. Phần nhận giữ bằng số nguyên
// (1/10.000 % hoặc 0,01 m²) để tổng đúng tuyệt đối 100%.
// Từ T3.C2 (QT-C2a, QT-C9f, QT-ID6b): dòng heir của người khai do hệ thống tạo khi lập hồ sơ, nhận bằng is_me; dòng đã
// lưu gửi lại bằng id (không gửi lại số định danh); chỉ dòng mới phải có số định danh đầy đủ.
// Từ T3.C3 (QT-C2a, QT-C9f): dòng heir có id chỉ gửi share_pct hoặc share_area_m2, relation_to_subject, resides_abroad
// (cùng role, party_kind bắt buộc theo lược đồ, không đổi); dòng decedent chỉ đọc, không gửi (vắng thì máy chủ giữ nguyên).
import type { components } from "@/api/generated/transaction-service";
import { keptParties, type PartyInput } from "./parties";
import {
  AREA_DECIMALS,
  NATIONAL_ID_PATTERN,
  PCT_DECIMALS,
  formatScaled,
  fromApiNumber,
  isMyRow,
  parseScaled,
  partiesOf,
  shareTotal,
  toApiNumber,
  type ShareMode,
  type ShareTotal,
} from "./typeView";

type CaseParty = components["schemas"]["CaseParty"];

export interface HeirRow {
  key: string;
  /** id dòng case_party đã lưu; null với dòng mới thêm trên màn hình. */
  id: string | null;
  /** Dòng của người khai hồ sơ (is_me): không xoá được, không đổi người. */
  isMe: boolean;
  /** Số định danh đầy đủ vừa nhập; chỉ dòng mới. */
  nationalId: string;
  /** Số đã che do máy chủ trả (dòng đã lưu). */
  masked: string | null;
  fullName: string | null;
  relation: string;
  share: string;
  /** Công dân tự khai (resides_abroad). */
  residesAbroad: boolean;
  /** Hệ thống suy từ dữ liệu dân cư (is_minor), chỉ đọc; null là chưa biết. */
  isMinor: boolean | null;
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

let rowSeq = 0;
export function newHeirRow(): HeirRow {
  rowSeq += 1;
  return { key: `new-${rowSeq}`, id: null, isMe: false, nationalId: "", masked: null, fullName: null, relation: "", share: "", residesAbroad: false, isMinor: null };
}

/** Mọi dòng heir đã lưu thành dòng sửa được; dòng của người khai lên đầu. */
export function heirRowsFromParties(parties: readonly CaseParty[] | undefined, mode: ShareMode): HeirRow[] {
  const heirs = partiesOf(parties, "heir");
  const ordered = [...heirs.filter(isMyRow), ...heirs.filter((p) => !isMyRow(p))];
  return ordered.map((p, i) => ({
    key: p.id ?? `saved-${i}`,
    id: p.id ?? null,
    isMe: isMyRow(p),
    nationalId: "",
    masked: p.national_id_masked ?? null,
    fullName: p.full_name ?? null,
    relation: p.relation_to_subject ?? "",
    share: shareText(partyShareUnits(p, mode), mode),
    residesAbroad: p.resides_abroad === true,
    isMinor: p.is_minor ?? null,
  }));
}

export function rowShareUnits(row: HeirRow, mode: ShareMode): number | null {
  return parseScaled(row.share, decimalsOf(mode));
}

/** Tổng phần nhận của mọi dòng; dòng nhập sai dạng tính là 0 (đã báo lỗi tại dòng). */
export function heirTotal(rows: readonly HeirRow[], mode: ShareMode, parcelAreaUnits: number): ShareTotal {
  return shareTotal(mode, rows.map((r) => rowShareUnits(r, mode) ?? 0), parcelAreaUnits);
}

export interface HeirValidation {
  rowErrors: Record<string, { nationalId?: string; share?: string }>;
  parties: PartyInput[] | null;
}

function rowError(r: HeirRow, mode: ShareMode, seen: ReadonlySet<string>): { nationalId?: string; share?: string } {
  const err: { nationalId?: string; share?: string } = {};
  if (r.id === null) {
    if (!NATIONAL_ID_PATTERN.test(r.nationalId)) err.nationalId = "Số định danh cá nhân gồm 12 chữ số.";
    else if (seen.has(r.nationalId)) err.nationalId = "Người nhận này đã có trong danh sách.";
  }
  const units = rowShareUnits(r, mode);
  if (units === null || units <= 0) {
    err.share = mode === "percentage" ? "Nhập phần trăm lớn hơn 0, tối đa bốn chữ số thập phân." : "Nhập diện tích lớn hơn 0, tối đa hai chữ số thập phân.";
  }
  return err;
}

/** Kiểm từng dòng và dựng các dòng vai heir của PATCH: dòng đã lưu theo id, dòng mới kèm số định danh. */
export function validateHeirs(rows: readonly HeirRow[], mode: ShareMode): HeirValidation {
  const rowErrors: HeirValidation["rowErrors"] = {};
  const parties: PartyInput[] = [];
  const seen = new Set<string>();
  for (const r of rows) {
    const err = rowError(r, mode, seen);
    if (r.id === null) seen.add(r.nationalId);
    if (err.nationalId || err.share) {
      rowErrors[r.key] = err;
      continue;
    }
    const value = toApiNumber(rowShareUnits(r, mode) ?? 0, decimalsOf(mode));
    parties.push({
      ...(r.id ? { id: r.id } : { national_id: r.nationalId }),
      role: "heir",
      party_kind: "citizen",
      relation_to_subject: r.relation.trim() || null,
      resides_abroad: r.residesAbroad,
      ...(mode === "percentage" ? { share_pct: value } : { share_area_m2: value }),
    });
  }
  return { rowErrors, parties: Object.keys(rowErrors).length === 0 ? parties : null };
}

/**
 * parties đầy đủ của PATCH hồ sơ thừa kế: giữ mọi dòng không phải heir (đồng sở hữu, uỷ quyền...) theo id, cộng các dòng
 * heir. Dòng decedent không gửi: không sửa được trường nào (QT-C2a, issue decedent_managed_by_system) và vắng thì giữ
 * nguyên (QT-C9f loại b).
 */
export function inheritanceParties(saved: readonly CaseParty[] | undefined, heirs: readonly PartyInput[]): PartyInput[] {
  return [...keptParties(saved, ["heir", "decedent"]), ...heirs];
}

export interface ReviewFlag {
  name: string;
  minor: boolean;
  abroad: boolean;
}

/** Người nhận cần cán bộ xét riêng (chưa đủ 18 tuổi, đang ở nước ngoài): không chặn gửi (QT-ID6b, docs/07 C-19). */
export function reviewFlags(rows: readonly HeirRow[]): ReviewFlag[] {
  return rows
    .map((r, i) => ({ name: r.fullName ?? `Người nhận ${i + 1}`, minor: r.isMinor === true, abroad: r.residesAbroad }))
    .filter((f) => f.minor || f.abroad);
}
