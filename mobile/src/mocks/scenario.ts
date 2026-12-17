// Kịch bản giả lập để xem đủ năm trạng thái của mỗi màn khi chạy với MSW.
// Chọn bằng tham số URL ?msw=<kịch bản>, ví dụ /admin?msw=forbidden.
export type MockScenario = "normal" | "loading" | "empty" | "error" | "forbidden" | "unauthorized";

export type MockOfficerRole = "receiving_officer" | "verification_officer" | "unit_leader" | "system_admin";

const SCENARIOS: readonly MockScenario[] = ["normal", "loading", "empty", "error", "forbidden", "unauthorized"];
const ROLES: readonly MockOfficerRole[] = [
  "receiving_officer",
  "verification_officer",
  "unit_leader",
  "system_admin",
];

/**
 * Kết cục của yêu cầu ký từ xa khi MSW đóng vai nhà cung cấp ký số (?msw_sign=, task T2.13d):
 * signed (mặc định), pending (không bao giờ xác nhận), declined, provider_rejected, expired,
 * not_registered (422 SIGNER_CERTIFICATE_NOT_REGISTERED), unavailable (502), invalid (thao tác trả 403
 * AUTH_SIGNATURE_INVALID dù đã ký), signer_mismatch (thao tác trả 403 AUTH_SIGNATURE_INVALID với details[].issue
 * signer_mismatch, docs/04 QT-SIG6, task T2.13e), signer_unverifiable (yêu cầu ký kết thúc rejected với status_reason
 * signer_identity_unverifiable như document-service sau T2.C13 khi chứng thư công dân không mang số định danh, QT-SR6,
 * QT-SR10; task T2.13h), provider_mismatch (yêu cầu ký kết thúc rejected/provider_mismatch: chữ ký không khớp mã băm
 * hoặc chứng thư thuộc người khác).
 */
export type MockSigningOutcome =
  | "signed"
  | "pending"
  | "declined"
  | "provider_rejected"
  | "expired"
  | "not_registered"
  | "unavailable"
  | "invalid"
  | "signer_mismatch"
  | "signer_unverifiable"
  | "provider_mismatch";
const SIGNING_OUTCOMES: readonly MockSigningOutcome[] = [
  "signed",
  "pending",
  "declined",
  "provider_rejected",
  "expired",
  "not_registered",
  "unavailable",
  "invalid",
  "signer_mismatch",
  "signer_unverifiable",
  "provider_mismatch",
];

let scenario: MockScenario = "normal";
let signingOutcome: MockSigningOutcome = "signed";
/** ?msw_land_type=code_only: LandTypeRef chỉ có code như transaction-service thật trả (G14, CC-136). */
let landTypeCodeOnly = false;
/**
 * ?msw_reject=inactive: POST /admin/cases/{id}/reject trả 422 CASE_REJECT_REASON_REQUIRED issue inactive, như khi mẫu lý
 * do vừa bị ngừng dùng sau lúc hộp thoại tải danh mục (QT-AC10a, task T2.13e).
 */
let rejectReasonInactive = false;

export function isMockRejectReasonInactive(): boolean {
  return rejectReasonInactive;
}

/** ?msw_receive=stale: POST /admin/cases/{id}/receive trả 409 CONFLICT_STALE_VERSION (hồ sơ vừa đổi ở nơi khác). */
let receiveStale = false;

export function isMockReceiveStale(): boolean {
  return receiveStale;
}

/** ?msw_fees=notice: GET /cases/{id}/fees có thông báo nghĩa vụ tài chính của cơ quan thuế (C-11 nộp được, T3.3). */
let feesNotice = false;
/** ?msw_gateway=down: POST /payment-orders/{id}/transactions trả 502 (Cổng thanh toán lỗi, docs/07 C-11). */
let gatewayDown = false;
/** ?msw_treasury=down: đầu nối Kho bạc lỗi, A-07 vô hiệu hoá nút chạy đối soát (docs/07 A-07). */
let treasuryDown = false;
/** ?msw_export=approval: POST /admin/integrations/api-calls/export trả 422 EXPORT_APPROVAL_REQUIRED (QT-IL7, T3.3b). */
let exportApproval = false;

export function isMockExportApproval(): boolean {
  return exportApproval;
}

export function isMockFeesNotice(): boolean {
  return feesNotice;
}

export function isMockGatewayDown(): boolean {
  return gatewayDown;
}

export function isMockTreasuryDown(): boolean {
  return treasuryDown;
}

export function isMockLandTypeCodeOnly(): boolean {
  return landTypeCodeOnly;
}

export function getMockSigningOutcome(): MockSigningOutcome {
  return signingOutcome;
}

export function setMockSigningOutcome(o: MockSigningOutcome): void {
  signingOutcome = o;
}
let officerRole: MockOfficerRole = "unit_leader";

export function getMockScenario(): MockScenario {
  return scenario;
}

export function getMockOfficerRole(): MockOfficerRole {
  return officerRole;
}

/** Đặt kịch bản từ chuỗi truy vấn; giá trị lạ thì giữ "normal". */
export function setMockScenarioFromSearch(search: string): void {
  const params = new URLSearchParams(search);
  const s = params.get("msw");
  scenario = SCENARIOS.find((x) => x === s) ?? "normal";
  const r = params.get("msw_role");
  officerRole = ROLES.find((x) => x === r) ?? "unit_leader";
  const sg = params.get("msw_sign");
  signingOutcome = SIGNING_OUTCOMES.find((x) => x === sg) ?? "signed";
  landTypeCodeOnly = params.get("msw_land_type") === "code_only";
  rejectReasonInactive = params.get("msw_reject") === "inactive";
  receiveStale = params.get("msw_receive") === "stale";
  feesNotice = params.get("msw_fees") === "notice";
  gatewayDown = params.get("msw_gateway") === "down";
  treasuryDown = params.get("msw_treasury") === "down";
  exportApproval = params.get("msw_export") === "approval";
}

export function resetMockScenario(): void {
  scenario = "normal";
  officerRole = "unit_leader";
  signingOutcome = "signed";
  landTypeCodeOnly = false;
  rejectReasonInactive = false;
  receiveStale = false;
  feesNotice = false;
  gatewayDown = false;
  treasuryDown = false;
  exportApproval = false;
}
