// Dựng mảng parties của PATCH /cases/{id} theo QT-C9f (docs/04, task T3.C2): dòng đã lưu gửi kèm id thì được giữ và chỉ
// sửa trường gửi kèm; dòng không có id là dòng mới; dòng đã lưu vắng mặt trong mảng thì bị xoá (trừ dòng người lập hồ sơ,
// dòng decedent và dòng *-detail đang trỏ tới, vắng thì 400 party_referenced). Vì vậy mọi dòng cần giữ đều gửi lại bằng id.
// Hàm thuần, có kiểm thử đơn vị.
import { ApiError, errorMessage } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";

type CaseParty = components["schemas"]["CaseParty"];
type CasePartyRole = components["schemas"]["CasePartyRole"];
export type PartyInput = NonNullable<components["schemas"]["CasePatchRequest"]["parties"]>[number];

/** Giữ nguyên một dòng đã lưu: chỉ id, vai và loại bên (không sửa trường nào). */
export function keepParty(p: CaseParty): PartyInput {
  return { id: p.id, role: p.role ?? "co_owner", party_kind: p.party_kind ?? "citizen" };
}

/** Mọi dòng đã lưu không thuộc các vai đang sửa, gửi lại bằng id để không bị xoá. */
export function keptParties(saved: readonly CaseParty[] | undefined, editedRoles: readonly CasePartyRole[]): PartyInput[] {
  return (saved ?? []).filter((p) => p.id && p.role && !editedRoles.includes(p.role)).map(keepParty);
}

export interface CounterPartyPlan {
  parties: PartyInput[];
  /** id dòng cũ phải bỏ sau khi *-detail đã trỏ sang dòng mới (đổi người: role, số định danh không đổi qua id). */
  pruneId: string | null;
}

/**
 * Bên đối ứng duy nhất của thế chấp (mortgagee) hoặc cho thuê (lessee). Sửa tại chỗ bằng id khi cùng loại bên và không đổi
 * người (tổ chức: sửa tên, mã số doanh nghiệp, người đại diện, trụ sở). Đổi người hoặc đổi loại bên: giữ dòng cũ (đang được
 * *-detail trỏ tới), thêm dòng mới, rồi bỏ dòng cũ ở lượt PATCH sau khi *-detail đã trỏ sang dòng mới.
 */
export function counterPartyPlan(
  saved: readonly CaseParty[] | undefined,
  role: CasePartyRole,
  next: PartyInput,
  existing: CaseParty | null,
  editInPlace: boolean,
): CounterPartyPlan {
  const others = keptParties(saved, [role]);
  if (existing?.id && editInPlace) {
    // Số định danh không đổi qua id (QT-C9f): không gửi kèm dòng sửa tại chỗ.
    const fields: PartyInput = { ...next, id: existing.id };
    delete fields.national_id;
    return { parties: [...others, fields], pruneId: null };
  }
  if (existing?.id) return { parties: [...others, keepParty(existing), next], pruneId: existing.id };
  return { parties: [...others, next], pruneId: null };
}

/** Dòng bên đối ứng mà *-detail phải trỏ tới sau lượt PATCH đầu: dòng của vai đó, khác dòng sắp bỏ. */
export function counterPartyId(parties: readonly CaseParty[] | undefined, role: CasePartyRole, pruneId: string | null): string {
  return (parties ?? []).find((p) => p.role === role && p.id !== pruneId)?.id ?? "";
}

/** Lượt PATCH dọn dòng cũ: giữ mọi dòng hiện có trừ dòng cần bỏ. */
export function pruneParties(parties: readonly CaseParty[] | undefined, pruneId: string): PartyInput[] {
  return (parties ?? []).filter((p) => p.id && p.role && p.id !== pruneId).map(keepParty);
}

/** 400 VALIDATION_FAILED, details[].issue = party_referenced (QT-C9f): gửi thiếu dòng phải giữ. */
export function isPartyReferenced(e: unknown): boolean {
  return e instanceof ApiError && e.details.some((d) => d.issue === "party_referenced");
}

export function savePartyErrorText(e: unknown): string {
  if (isPartyReferenced(e)) {
    return "Không bỏ được bên đang được hồ sơ tham chiếu (người khai hồ sơ, người để lại di sản, hoặc bên nhận thế chấp, bên thuê đã khai). Tải lại trang rồi lưu lại.";
  }
  return errorMessage(e);
}
