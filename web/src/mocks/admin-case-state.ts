// Trạng thái thay đổi được của hồ sơ giả lập phía cổng quản trị (task T2.13e): tiếp nhận (POST receive) và kết luận
// thủ công từng khoản Điều 55 (PATCH verification/{condition_code}) phải thấy được khi tải lại hồ sơ, như máy chủ thật.
// Dữ liệu chỉ sống trong bộ nhớ của trang (hoặc tiến trình kiểm thử) và xoá bằng resetMockAdminState.
import type { components as Tx } from "@/api/generated/transaction-service";
import { MOCK_ADMIN_CASES, mockVerification } from "./fixtures-admin";

type OfficerCaseSummary = Tx["schemas"]["OfficerCaseSummary"];
type VerificationCheck = Tx["schemas"]["VerificationCheck"];
type VerificationDetail = Tx["schemas"]["VerificationDetail"];
type ConditionCode = Tx["schemas"]["VerificationConditionCode"];

const caseOverrides = new Map<string, Partial<OfficerCaseSummary>>();
const conclusions = new Map<string, ReadonlyMap<ConditionCode, VerificationCheck>>();

/** Kết quả lần đầu của POST receive theo Idempotency-Key (docs/04 mục 1.6, QT-RC1). */
export interface MockReplay {
  /** Khoá phân biệt "cùng thân": hồ sơ, If-Match và thân yêu cầu. */
  fingerprint: string;
  data: unknown;
}
const receiveReplays = new Map<string, MockReplay>();

export function resetMockAdminState(): void {
  caseOverrides.clear();
  conclusions.clear();
  receiveReplays.clear();
}

export function getMockReceiveReplay(key: string): MockReplay | undefined {
  return receiveReplays.get(key);
}

export function saveMockReceiveReplay(key: string, replay: MockReplay): void {
  receiveReplays.set(key, replay);
}

/** Hồ sơ giả lập kèm thay đổi đã ghi (trạng thái, version); không có thì undefined. */
export function currentMockCase(caseId: string | readonly string[] | undefined): OfficerCaseSummary | undefined {
  const base = MOCK_ADMIN_CASES.find((c) => c.id === caseId);
  if (!base) return undefined;
  return { ...base, ...(caseOverrides.get(base.id ?? "") ?? {}) };
}

export function updateMockCase(caseId: string, patch: Partial<OfficerCaseSummary>): OfficerCaseSummary | undefined {
  const cur = currentMockCase(caseId);
  if (!cur) return undefined;
  caseOverrides.set(caseId, { ...(caseOverrides.get(caseId) ?? {}), ...patch });
  return currentMockCase(caseId);
}

/** Ghi kết luận chính thức của một khoản (bản mới thay bản cũ, BR-015), trả dòng đã ghi. */
export function concludeMockCondition(caseId: string, check: VerificationCheck): VerificationCheck {
  const code = check.condition_code;
  if (!code) return check;
  const prev = conclusions.get(caseId);
  const next = new Map(prev ?? []);
  next.set(code, check);
  conclusions.set(caseId, next);
  return check;
}

/** Bảng kiểm Điều 55 của hồ sơ giả lập, áp các kết luận đã ghi; passed_count tính lại trên 4 (QT-V55-1). */
export function currentMockVerification(caseId: string): VerificationDetail {
  const base = mockVerification(caseId);
  const done = conclusions.get(caseId);
  if (!done) return base;
  const conditions = (base.conditions ?? []).map((c) => (c.condition_code && done.get(c.condition_code)) || c);
  return { ...base, conditions, passed_count: conditions.filter((c) => c.result === "pass").length };
}
