// Handler MSW dựng theo contracts/openapi (đường dẫn, dạng phản hồi, ErrorEnvelope).
import { HttpResponse, http } from "msw";
import { MOCK_INTEGRATIONS, mockOfficer } from "./fixtures";
import { MOCK_BY_LEGACY, MOCK_BY_UNIT, MOCK_DASHBOARD } from "./fixtures-public";
import { accessReviewHandlers } from "./handlers-access-review";
import { adminHandlers } from "./handlers-admin";
import { integrationHandlers, pendingSyncErrorCount } from "./handlers-integrations";
import { catalogHandlers } from "./handlers-catalog";
import { citizenHandlers } from "./handlers-citizen";
import { submitTypeHandlers } from "./handlers-submit-types";
import { paymentHandlers } from "./handlers-payment";
import { financeHandlers } from "./handlers-finance";
import { apiCallHandlers } from "./handlers-api-calls";
import { exportHandlers } from "./handlers-exports";
import { publicHandlers } from "./handlers-public";
import { signingHandlers } from "./handlers-signing";
import { templateHandlers } from "./handlers-templates";
import { t47ConfigHandlers } from "./handlers-t47-config";
import { t47ContentHandlers } from "./handlers-t47-content";
import { BASE, envelope, isEmpty, json, pageMeta, reportMeta, scenarioResponse } from "./respond";
import { getMockOfficerRole, getMockScenario, isMockTreasuryDown } from "./scenario";

const MOCK_AUDIT = [
  {
    id: "4a1d8e5c-0000-4000-8000-000000000001",
    occurred_at: "2026-12-08T12:48:00+07:00",
    category: "case_decision",
    action_code: "case.approve",
    action_label: "Duyệt hồ sơ",
    actor_kind: "officer",
    actor_label: "Cán bộ giả lập",
    target_label: "GL-HS-0001",
    result: "success",
    is_sensitive: false,
  },
  {
    id: "4a1d8e5c-0000-4000-8000-000000000002",
    occurred_at: "2026-12-08T12:15:00+07:00",
    category: "data_edit",
    action_code: "case.create",
    action_label: "Tạo hồ sơ giao dịch",
    actor_kind: "citizen",
    actor_label: "Công dân giả lập",
    target_label: "GL-HS-0002",
    result: "success",
    is_sensitive: false,
  },
] as const;

/** Phiên của cán bộ giả lập (GET /admin/me/sessions). Dữ liệu giả lập; IP đã che, không có token. */
const MOCK_OFFICER_OWN_SESSIONS = [
  {
    sid: "gia-lap-sid-hien-tai",
    is_current: true,
    device_label: "Trình duyệt máy trạm (giả lập)",
    client_ip_masked: "10.80.12.•••",
    second_factor_method: "totp",
    started_at: "2026-12-08T07:45:00+07:00",
    last_seen_at: "2026-12-08T12:58:00+07:00",
    expires_at: "2026-12-08T15:45:00+07:00",
    needs_review: false,
  },
] as const;

/** Giá trị `redirect_uri` duy nhất của cổng web công dân (docs/04 QT-VR1): `<origin>/dang-nhap/xu-ly`. */
export function isAllowedCitizenRedirect(value: string): boolean {
  let url: URL;
  try {
    url = new URL(value);
  } catch {
    return false;
  }
  return value === `${url.origin}/dang-nhap/xu-ly`;
}

export const handlers = [
  // Màn quản trị còn lại và C-14 (T4.7): đứng đầu để thay handler cũ của /admin/retention-policies và /complaints.
  ...t47ConfigHandlers,
  ...t47ContentHandlers,
  // Đặt trước: handler cổng quản trị T2.9 thay handler /admin/audit-logs cũ bên dưới.
  ...adminHandlers,
  // Ký từ xa và gắn chứng thư cán bộ (T2.13d): MSW đóng vai document-service và nhà cung cấp ký số.
  ...signingHandlers,
  // A-08 đợt rà soát quyền: mở, đánh dấu tài khoản, đóng đợt (T2.C5).
  ...accessReviewHandlers,
  // Xem thử bản nháp mẫu thông báo (A-15, T2.C5).
  ...templateHandlers,
  // POST /admin/exports cho A-07, A-14 (T3.3b).
  ...exportHandlers,
  // A-14 nhật ký gọi kết nối (T3.3).
  ...apiCallHandlers,
  // A-11 hàng đợi lỗi đồng bộ và phiên đồng bộ (T2.11).
  ...integrationHandlers,
  // C-11 nộp nghĩa vụ tài chính và đặt cọc (T3.3), đứng trước handler /cases/:id/fees của T2.8.
  ...paymentHandlers,
  // A-07 tài chính và đặt cọc (T3.3).
  ...financeHandlers,
  // C-17..C-20 nộp hồ sơ theo hình thức (T3.5), đứng trước handler công dân T2.8 (trả undefined để đi tiếp).
  ...submitTypeHandlers,
  // Cổng công dân (T2.8) đứng trước để GET /cases trả đủ hồ sơ của màn công dân.
  ...citizenHandlers,
  ...publicHandlers,
  ...catalogHandlers,

  // identity-service: GET /auth/vneid/authorize-url — trỏ về realm công dân của Keycloak giả lập.
  http.get(`${BASE}/auth/vneid/authorize-url`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const redirect = new URL(request.url).searchParams.get("redirect_uri") ?? "";
    // QT-VR1, QT-VR2: khớp tuyệt đối với `<origin>/dang-nhap/xu-ly`, không chuỗi truy vấn, không phân đoạn `#`.
    if (!isAllowedCitizenRedirect(redirect)) {
      return envelope(400, "VALIDATION_FAILED", "Dữ liệu gửi lên không hợp lệ.", [{ field: "redirect_uri", issue: "not_allowed" }]);
    }
    // CẦN CHỐT: T2.1 — địa chỉ realm công dân Keycloak trên máy phát triển (infra/keycloak).
    const authorize = new URL("http://localhost:8180/realms/citizen/protocol/openid-connect/auth");
    authorize.searchParams.set("kc_idp_hint", "vneid");
    authorize.searchParams.set("redirect_uri", redirect);
    authorize.searchParams.set("state", "gia-lap-state");
    return json({
      data: {
        authorize_url: authorize.toString(),
        state: "gia-lap-state",
        code_challenge: "gia-lap-code-challenge",
        code_challenge_method: "S256",
      },
    });
  }),

  // identity-service: GET /admin/me — khung cổng quản trị chỉ chịu kịch bản "unauthorized",
  // để các kịch bản còn lại thể hiện trạng thái ở cấp khối trong trang.
  http.get(`${BASE}/admin/me`, async () => {
    if (getMockScenario() === "unauthorized") return (await scenarioResponse(true)) ?? undefined;
    return json({ data: mockOfficer(getMockOfficerRole()) });
  }),

  // identity-service: cán bộ đăng xuất phiên hiện tại (QT-SS10, T3.9): thân rỗng hoặc { refresh_token }, trả 204; không
  // mang token cán bộ thì 401.
  http.post(`${BASE}/admin/auth/logout`, async ({ request }) => {
    if (!request.headers.get("Authorization")) return envelope(401, "AUTH_REQUIRED", "Phiên đăng nhập đã hết.");
    const text = await request.text();
    const body = text ? (JSON.parse(text) as Record<string, unknown>) : {};
    if (Object.keys(body).some((k) => k !== "refresh_token")) return envelope(400, "VALIDATION_FAILED", "Thân yêu cầu có trường không được phép.");
    return new HttpResponse(null, { status: 204 });
  }),
  // identity-service: phiên của chính mình (màn phiên và thiết bị).
  http.get(`${BASE}/admin/me/sessions`, async () => {
    const r = await scenarioResponse(true);
    if (r) return r;
    return json({ data: isEmpty() ? [] : MOCK_OFFICER_OWN_SESSIONS, meta: pageMeta(MOCK_OFFICER_OWN_SESSIONS.length, 20) });
  }),
  http.post(`${BASE}/admin/me/sessions/:sid/revoke`, ({ params }) =>
    json({ data: { sid: String(params.sid), revoked_at: new Date().toISOString() } }),
  ),

  // reporting-service: GET /admin/dashboard
  http.get(`${BASE}/admin/dashboard`, async () => {
    const r = await scenarioResponse(true);
    if (r) return r;
    return json({ data: MOCK_DASHBOARD, meta: { ...reportMeta(), period_from: "2026-12-01", period_to: "2026-12-08" } });
  }),

  // reporting-service: GET /admin/reports/by-admin-unit — group_by legacy_province hoặc admin_unit
  http.get(`${BASE}/admin/reports/by-admin-unit`, async ({ request }) => {
    const r = await scenarioResponse(true);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const groupBy = params.get("group_by") ?? "admin_unit";
    const pageSize = Number(params.get("page_size") ?? "20");
    const rows = isEmpty() ? [] : (groupBy === "legacy_province" ? MOCK_BY_LEGACY : MOCK_BY_UNIT).slice(0, pageSize);
    return json({
      data: rows,
      meta: { ...reportMeta(), page: 1, page_size: pageSize, total_items: rows.length, total_pages: 1, group_by: groupBy },
    });
  }),

  // blockchain-service: GET /admin/audit-logs — phân trang theo con trỏ
  http.get(`${BASE}/admin/audit-logs`, async () => {
    const r = await scenarioResponse(true);
    if (r) return r;
    return json({ data: isEmpty() ? [] : MOCK_AUDIT, meta: { limit: 5, next_cursor: null } });
  }),

  // integration-gateway: GET /admin/integrations
  http.get(`${BASE}/admin/integrations`, async () => {
    const r = await scenarioResponse(true);
    if (r) return r;
    const base = isEmpty() ? [] : MOCK_INTEGRATIONS;
    // ?msw_treasury=down: đầu nối Kho bạc lỗi (A-07 vô hiệu hoá nút chạy đối soát, T3.3).
    const data = isMockTreasuryDown() ? base.map((d) => (d.code === "treasury" ? { ...d, status: "down" as const } : d)) : base;
    return json({
      data,
      // calls_24h, success_rate_24h, avg_latency_ms bỏ trống: không bịa số liệu vận hành (giao diện hiện dấu gạch).
      meta: {
        total_connectors: data.length,
        active_connectors: data.filter((d) => d.status !== "not_connected").length,
        pending_errors: pendingSyncErrorCount(),
      },
    });
  }),
];
