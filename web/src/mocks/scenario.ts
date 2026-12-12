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

let scenario: MockScenario = "normal";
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
}

export function resetMockScenario(): void {
  scenario = "normal";
  officerRole = "unit_leader";
}
