// DỮ LIỆU GIẢ LẬP cho MSW — không phải số liệu thật của TP Cần Thơ (CLAUDE.md, design/README.md).
// Kiểu lấy từ client sinh từ contracts/openapi để fixture không lệch hợp đồng.
import type { components as Identity } from "@/api/generated/identity-service";
import type { components as Integration } from "@/api/generated/integration-gateway";
import type { components as Notification } from "@/api/generated/notification-service";
import type { components as Transaction } from "@/api/generated/transaction-service";
import type { MockOfficerRole } from "./scenario";

type ListingSummary = Transaction["schemas"]["ListingSummary"];
type NewsItem = Notification["schemas"]["NewsItem"];
type OfficerSelf = Identity["schemas"]["OfficerSelf"];
type IntegrationEndpoint = Integration["schemas"]["IntegrationEndpoint"];

export const MOCK_LISTINGS: readonly ListingSummary[] = [
  {
    id: "0b6f4c1e-0000-4000-8000-000000000001",
    case_code: "CT-HP-GL-0001",
    title: "Đất ở, KDC Hưng Phú, phường Hưng Phú",
    admin_unit: { code: "GL-HP", name: "Phường Hưng Phú", level: "ward" },
    area_m2: 120,
    price_vnd: 2_800_000_000,
    status: "published",
    article55_passed_count: 4,
    published_at: "2026-12-05T08:00:00+07:00",
  },
  {
    id: "0b6f4c1e-0000-4000-8000-000000000002",
    case_code: "CT-NA-GL-0002",
    title: "Đất nông nghiệp, xã Nhơn Ái",
    admin_unit: { code: "GL-NA", name: "Xã Nhơn Ái", level: "commune" },
    area_m2: 500,
    price_vnd: 1_200_000_000,
    status: "published",
    article55_passed_count: 4,
    published_at: "2026-12-03T08:00:00+07:00",
  },
  {
    id: "0b6f4c1e-0000-4000-8000-000000000003",
    case_code: "CT-NK-GL-0003",
    title: "Đất thương mại, mặt tiền đường 30/4, phường Ninh Kiều",
    admin_unit: { code: "GL-NK", name: "Phường Ninh Kiều", level: "ward" },
    area_m2: 200,
    price_vnd: 8_500_000_000,
    status: "pending_verification",
    article55_passed_count: 3,
    published_at: null,
  },
];

export const MOCK_NEWS: readonly NewsItem[] = [
  {
    id: "1c7a5d2f-0000-4000-8000-000000000001",
    slug: "gia-lap-trien-khai-san",
    title: "Triển khai Sàn giao dịch đất đai điện tử theo Luật Đất đai 2024",
    summary: "Tin giả lập dùng cho khung giao diện.",
    category: "announcement",
    status: "published",
    published_at: "2026-12-01T08:00:00+07:00",
  },
  {
    id: "1c7a5d2f-0000-4000-8000-000000000002",
    slug: "gia-lap-huong-dan-vneid",
    title: "Hướng dẫn đăng nhập bằng tài khoản định danh điện tử VNeID",
    summary: "Tin giả lập dùng cho khung giao diện.",
    category: "guide",
    status: "published",
    published_at: "2026-11-25T08:00:00+07:00",
  },
];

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
    permissions: [],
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
