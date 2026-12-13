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
 * AUTH_SIGNATURE_INVALID dù đã ký).
 */
export type MockSigningOutcome = "signed" | "pending" | "declined" | "provider_rejected" | "expired" | "not_registered" | "unavailable" | "invalid";
const SIGNING_OUTCOMES: readonly MockSigningOutcome[] = ["signed", "pending", "declined", "provider_rejected", "expired", "not_registered", "unavailable", "invalid"];

let scenario: MockScenario = "normal";
let signingOutcome: MockSigningOutcome = "signed";
/** ?msw_land_type=code_only: LandTypeRef chỉ có code như transaction-service thật trả (G14, CC-136). */
let landTypeCodeOnly = false;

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
}

export function resetMockScenario(): void {
  scenario = "normal";
  officerRole = "unit_leader";
  signingOutcome = "signed";
  landTypeCodeOnly = false;
}
