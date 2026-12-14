// Logic thuần panel "Thửa đất khác của bạn" ở C-17 (TransactionTypeSelect.dc.html): hiện mã hồ sơ, không bao giờ hiện UUID
// (V3 G-10). land-parcel-service hiện ghi UUID hồ sơ vào trade_status_reason và không điền open_case; web tra mã hồ sơ từ
// danh sách hồ sơ của chính công dân (GET /cases), không tra được thì bỏ UUID khỏi câu.
import type { components as LandParcel } from "@/api/generated/land-parcel-service";
import type { components as Transaction } from "@/api/generated/transaction-service";

type MyParcel = LandParcel["schemas"]["MyParcel"];
type CaseSummary = Transaction["schemas"]["CitizenCaseSummary"];
type CaseState = Transaction["schemas"]["CaseState"];

const UUID_RE = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i;
const UUID_RE_ALL = new RegExp(UUID_RE.source, "gi");
/** "Mã hồ sơ: <uuid>." cùng dấu cách đứng trước. */
const CASE_ID_PHRASE_RE = new RegExp(`\\s*Mã hồ sơ:\\s*${UUID_RE.source}\\.?`, "gi");
const CLOSED: readonly CaseState[] = ["completed", "rejected", "returned", "cancelled"];

export interface OtherParcelNote {
  /** Hồ sơ đang mở trên thửa (tra được mã). */
  openCase: { caseCode: string; caseType?: CaseSummary["case_type"]; stepLabel?: string } | null;
  /** Lý do trạng thái giao dịch đã bỏ UUID; null khi không có hoặc đã thay bằng openCase. */
  reason: string | null;
}

/** Bỏ mọi UUID (và cụm "Mã hồ sơ: <uuid>.") khỏi câu lý do. Câu chỉ còn khoảng trắng thì trả null. */
export function stripUuids(text: string | null | undefined): string | null {
  if (!text) return null;
  const out = text.replace(CASE_ID_PHRASE_RE, "").replace(UUID_RE_ALL, "").replace(/\s{2,}/g, " ").trim();
  return out === "" ? null : out;
}

function fromSummary(c: CaseSummary): OtherParcelNote["openCase"] {
  return c.case_code ? { caseCode: c.case_code, caseType: c.case_type, stepLabel: c.step_label } : null;
}

export function otherParcelNote(p: MyParcel, myCases: readonly CaseSummary[]): OtherParcelNote {
  const reason = stripUuids(p.trade_status_reason);
  if (p.open_case?.case_code) {
    const s = myCases.find((c) => c.case_code === p.open_case?.case_code);
    return { openCase: { caseCode: p.open_case.case_code, caseType: s?.case_type, stepLabel: s?.step_label }, reason: null };
  }
  const id = p.trade_status_reason?.match(UUID_RE)?.[0]?.toLowerCase();
  const byId = id ? myCases.find((c) => c.id?.toLowerCase() === id) : undefined;
  const byParcel = myCases.find((c) => c.parcel_code === p.parcel_code && c.state !== undefined && !CLOSED.includes(c.state) && c.state !== "draft");
  const hit = byId ?? (id ? byParcel : undefined);
  const openCase = hit ? fromSummary(hit) : null;
  return { openCase, reason: openCase ? null : reason };
}
