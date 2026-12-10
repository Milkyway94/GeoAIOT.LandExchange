// Handler MSW dựng theo contracts/openapi (đường dẫn, dạng phản hồi, ErrorEnvelope).
// Chỉ vài handler mẫu đủ chạy khung; màn nào cần thêm thì bổ sung ở task của màn đó.
import { delay, http, HttpResponse, type JsonBodyType } from "msw";
import { MOCK_INTEGRATIONS, MOCK_LISTINGS, MOCK_NEWS, mockOfficer } from "./fixtures";
import { getMockOfficerRole, getMockScenario } from "./scenario";

const BASE = "*/api/v1";
const NEVER_RESOLVES_MS = 60 * 60 * 1000;

function envelope(status: number, code: string, message: string) {
  return HttpResponse.json(
    {
      error: {
        code,
        message,
        request_id: "gia-lap-msw",
        occurred_at: new Date().toISOString(),
      },
    },
    { status },
  );
}

function pageMeta(total: number, pageSize: number) {
  return { page: 1, page_size: pageSize, total_items: total, total_pages: total === 0 ? 0 : 1 };
}

/**
 * Áp kịch bản chung trước khi trả dữ liệu bình thường.
 * `officer` = true với đường dẫn /admin/** (401 dùng mã của OfficerUnauthorized).
 */
async function scenarioResponse(officer: boolean): Promise<Response | null> {
  switch (getMockScenario()) {
    case "loading":
      await delay(NEVER_RESOLVES_MS);
      return null;
    case "error":
      return envelope(503, "SERVICE_UNAVAILABLE", "Dịch vụ tạm thời không phản hồi. Vui lòng thử lại sau ít phút.");
    case "forbidden":
      return envelope(403, "FORBIDDEN", "Bạn không có quyền với tài nguyên này.");
    case "unauthorized":
      return envelope(
        401,
        "AUTH_REQUIRED",
        officer ? "Phiên đăng nhập cán bộ đã hết hạn." : "Phiên đăng nhập đã hết hạn.",
      );
    default:
      return null;
  }
}

function isEmpty(): boolean {
  return getMockScenario() === "empty";
}

function json(body: JsonBodyType) {
  return HttpResponse.json(body);
}

export const handlers = [
  // transaction-service: GET /listings
  http.get(`${BASE}/listings`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const pageSize = Number(new URL(request.url).searchParams.get("page_size") ?? "20");
    const data = isEmpty() ? [] : MOCK_LISTINGS.slice(0, pageSize);
    return json({ data, meta: pageMeta(data.length, pageSize) });
  }),

  // notification-service: GET /news
  http.get(`${BASE}/news`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const pageSize = Number(new URL(request.url).searchParams.get("page_size") ?? "20");
    const data = isEmpty() ? [] : MOCK_NEWS.slice(0, pageSize);
    return json({ data, meta: pageMeta(data.length, pageSize) });
  }),

  // reporting-service: GET /market-prices — hợp đồng chưa định nghĩa trường của data.
  http.get(`${BASE}/market-prices`, async () => {
    const r = await scenarioResponse(false);
    if (r) return r;
    return json({ data: {} });
  }),

  // identity-service: GET /auth/vneid/authorize-url — trỏ về realm công dân của Keycloak giả lập.
  http.get(`${BASE}/auth/vneid/authorize-url`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const redirect = new URL(request.url).searchParams.get("redirect_uri") ?? "";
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

  // reporting-service: GET /admin/dashboard — hợp đồng chưa định nghĩa trường của data.
  http.get(`${BASE}/admin/dashboard`, async () => {
    const r = await scenarioResponse(true);
    if (r) return r;
    return json({ data: {} });
  }),

  // integration-gateway: GET /admin/integrations
  http.get(`${BASE}/admin/integrations`, async () => {
    const r = await scenarioResponse(true);
    if (r) return r;
    const data = isEmpty() ? [] : MOCK_INTEGRATIONS;
    return json({
      data,
      meta: { total_connectors: data.length, active_connectors: data.filter((d) => d.status !== "not_connected").length },
    });
  }),
];
