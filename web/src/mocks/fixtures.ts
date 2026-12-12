// DỮ LIỆU GIẢ LẬP cho MSW — không phải số liệu thật của TP Cần Thơ (CLAUDE.md, design/README.md).
// Kiểu lấy từ client sinh từ contracts/openapi để fixture không lệch hợp đồng.
import type { components as Identity } from "@/api/generated/identity-service";
import type { components as Integration } from "@/api/generated/integration-gateway";
import { ROLE_PERMISSIONS } from "./fixtures-admin";
import type { MockOfficerRole } from "./scenario";

type OfficerSelf = Identity["schemas"]["OfficerSelf"];
type IntegrationEndpoint = Integration["schemas"]["IntegrationEndpoint"];

export { MOCK_LISTINGS, MOCK_NEWS } from "./fixtures-public";

const ROLE_UNIT: Record<MockOfficerRole, string> = {
  receiving_officer: "UBND phường Ninh Kiều",
  verification_officer: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I",
  unit_leader: "Chi nhánh Văn phòng Đăng ký đất đai khu vực I",
  system_admin: "Sở Nông nghiệp và Môi trường",
};

export function mockOfficer(role: MockOfficerRole): OfficerSelf {
  return {
    id: "2d8b6e3a-0000-4000-8000-000000000001",
    username: "canbo.gialap",
    full_name: "Cán bộ giả lập",
    unit_name: ROLE_UNIT[role],
    account_status: "active",
    roles: [role],
    permissions: [...ROLE_PERMISSIONS[role]],
    scope_kind: role === "system_admin" ? "city" : "branch",
    scope_units: [],
    allow_personal_data: role !== "system_admin",
    can_view_case_content: role !== "system_admin",
  };
}

export const MOCK_INTEGRATIONS: readonly IntegrationEndpoint[] = [
  {
    code: "ilis",
    name: "VNPT iLIS",
    status: "healthy",
    sync_mode: "realtime",
    avg_latency_ms: null,
    pending_error_count: 0,
  },
  {
    code: "vneid",
    name: "VNeID",
    status: "healthy",
    sync_mode: "realtime",
    avg_latency_ms: null,
    pending_error_count: 0,
  },
  {
    code: "treasury",
    name: "Kho bạc Nhà nước",
    status: "degraded",
    sync_mode: "scheduled",
    avg_latency_ms: null,
    pending_error_count: 0,
  },
  {
    code: "court",
    name: "Toà án nhân dân",
    status: "not_connected",
    sync_mode: "manual_entry",
    avg_latency_ms: null,
    pending_error_count: 0,
    risk_note: "Chưa kết nối; thông tin tranh chấp nhập tay.",
  },
];
