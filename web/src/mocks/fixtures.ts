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

// Tám đầu nối theo docs/04 mục 3.14 và Integrations.dc.html. Độ trễ, thời điểm là số giả lập; hai đầu nối chưa
// kết nối có độ trễ null (giao diện hiện dấu gạch, không 0 ms). Số lỗi chờ khớp MOCK_SYNC_ERRORS.
export const MOCK_INTEGRATIONS: readonly IntegrationEndpoint[] = [
  {
    // Số liệu 24 giờ giả lập (QT-IL8, T3.C1).
    is_active: true, version: 3, calls_24h: 6_120, p95_latency_ms_24h: 540, rejected_24h: 2,
    code: "ilis", name: "VNPT iLIS", owner_agency: "Văn phòng Đăng ký đất đai", purpose: "Hệ thống đăng ký đất đai",
    status: "healthy", sync_mode: "scheduled", sync_schedule_cron: "0 2 * * *", avg_latency_ms: 280, latency_warning_ms: 1000,
    last_sync_at: "2026-12-08T14:00:00+07:00", pending_error_count: 4, circuit_state: "closed",
  },
  {
    // Số liệu 24 giờ giả lập (QT-IL8, T3.C1).
    is_active: true, version: 1, calls_24h: 7_248, p95_latency_ms_24h: 320, rejected_24h: 0,
    code: "vneid", name: "VNeID / CSDL dân cư", owner_agency: "Bộ Công an", purpose: "Định danh công dân",
    status: "healthy", sync_mode: "realtime", avg_latency_ms: 190, latency_warning_ms: 1000, last_sync_at: null, pending_error_count: 0, circuit_state: "closed",
  },
  {
    // Số liệu 24 giờ giả lập (QT-IL8, T3.C1).
    is_active: true, version: 1, calls_24h: 2_891, p95_latency_ms_24h: 760, rejected_24h: 0,
    code: "payment_gateway", name: "Cổng thanh toán DVC quốc gia", owner_agency: "Văn phòng Chính phủ", purpose: "Thu phí, lệ phí",
    status: "healthy", sync_mode: "realtime", avg_latency_ms: 410, latency_warning_ms: 1000, last_sync_at: null, pending_error_count: 0, circuit_state: "closed",
  },
  {
    // Số liệu 24 giờ giả lập (QT-IL8, T3.C1).
    is_active: true, version: 2, calls_24h: 274, p95_latency_ms_24h: 1_240, rejected_24h: 0,
    code: "treasury", name: "Kho bạc Nhà nước", owner_agency: "Kho bạc Nhà nước", purpose: "Đối soát thu ngân sách",
    status: "degraded", sync_mode: "scheduled", sync_schedule_cron: "0 6,18 * * *", avg_latency_ms: 1840, latency_warning_ms: 1000,
    last_sync_at: "2026-12-08T06:00:00+07:00", pending_error_count: 1, circuit_state: "half_open",
  },
  {
    // Số liệu 24 giờ giả lập (QT-IL8, T3.C1).
    is_active: true, version: 1, calls_24h: 1_264, p95_latency_ms_24h: 4_180, rejected_24h: 9,
    code: "tax", name: "Chi cục Thuế", owner_agency: "Cơ quan thuế", purpose: "Xác định nghĩa vụ tài chính",
    status: "healthy", sync_mode: "realtime", avg_latency_ms: 620, latency_warning_ms: 1000, last_sync_at: "2026-12-08T13:45:00+07:00", pending_error_count: 0, circuit_state: "closed",
  },
  {
    // Số liệu 24 giờ giả lập (QT-IL8, T3.C1).
    is_active: true, version: 1, calls_24h: 610, p95_latency_ms_24h: 690, rejected_24h: 0,
    code: "notary", name: "Tổ chức công chứng", owner_agency: "Sở Tư pháp", purpose: "Liên thông hợp đồng công chứng",
    status: "healthy", sync_mode: "realtime", avg_latency_ms: 350, latency_warning_ms: 1000, last_sync_at: "2026-12-08T13:20:00+07:00", pending_error_count: 0, circuit_state: "closed",
  },
  {
    // Số liệu 24 giờ giả lập (QT-IL8, T3.C1).
    is_active: true, version: 1, calls_24h: 68, p95_latency_ms_24h: null, rejected_24h: 68,
    code: "court", name: "Toà án nhân dân", owner_agency: "Toà án nhân dân", purpose: "Văn bản ngăn chặn, bản án",
    status: "not_connected", sync_mode: "manual_entry", avg_latency_ms: null, last_sync_at: null, pending_error_count: 0,
    risk_note: "Văn bản ngăn chặn và bản án đang phải nhập tay. Rủi ro: quyết định áp dụng biện pháp khẩn cấp có thể đến sau khi hồ sơ đã sang bước công chứng.",
  },
  {
    // Số liệu 24 giờ giả lập (QT-IL8, T3.C1).
    is_active: true, version: 1, calls_24h: 44, p95_latency_ms_24h: null, rejected_24h: 44,
    code: "business_registry", name: "CSDL quốc gia về doanh nghiệp", owner_agency: "Bộ Tài chính", purpose: "Xác thực tổ chức",
    status: "not_connected", sync_mode: "manual_entry", avg_latency_ms: null, last_sync_at: null, pending_error_count: 0,
    risk_note: "Chưa xác thực được tổ chức mua bán đất. Hiện phải kiểm tra thủ công giấy đăng ký kinh doanh.",
  },
];
