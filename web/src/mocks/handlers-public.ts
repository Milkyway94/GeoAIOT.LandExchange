// Handler MSW cho tám màn công khai (T1.10) và các khối nối lại ở T1.5. Dựng theo contracts/openapi.
import { http, HttpResponse } from "msw";
import type { components as Transaction } from "@/api/generated/transaction-service";
import {
  MOCK_CASES,
  MOCK_CLUSTERS,
  MOCK_COVERAGE,
  MOCK_LISTINGS,
  MOCK_MARKET,
  MOCK_NEWS,
  mockListingDetail,
  clusterMatchesLandType,
  mockNewsVersion,
} from "./fixtures-public";
import { BASE, envelope, isEmpty, json, pageMeta, reportMeta, scenarioResponse } from "./respond";
import { isMockLandTypeCodeOnly } from "./scenario";

type ListingSummary = Transaction["schemas"]["ListingSummary"];

const VIEW_SOURCES: readonly string[] = ["search", "map", "direct", "saved"];

/** Lô Besu đã xác nhận giả lập: đúng bảy trường công khai của C-23, không có trường nội bộ hay PII. */
const MOCK_LEDGER_ANCHORS = [
  {
    network: "besu",
    block_number: 42,
    tx_hash: `0x${"ab".repeat(32)}`,
    merkle_root: `0x${"cd".repeat(32)}`,
    event_count: 3,
    chain_id: "92612",
    confirmed_at: "2026-12-18T08:00:00+07:00",
  },
  {
    network: "besu",
    block_number: 41,
    tx_hash: `0x${"ef".repeat(32)}`,
    merkle_root: `0x${"12".repeat(32)}`,
    event_count: 1,
    chain_id: "92612",
    confirmed_at: "2026-12-18T07:55:00+07:00",
  },
] as const;

function num(v: string | null): number | null {
  if (v === null || v === "") return null;
  const n = Number(v);
  return Number.isFinite(n) ? n : null;
}

/** Tham số mảng: openapi-fetch gửi dạng lặp khoá (status=a&status=b); vẫn nhận dạng phẩy. */
function list(params: URLSearchParams, key: string): string[] {
  return params.getAll(key).flatMap((v) => v.split(",")).filter(Boolean);
}

/** Lọc tin giả lập theo đúng tham số của GET /listings (docs/04 mục 3.3). */
export function filterListings(all: readonly ListingSummary[], params: URLSearchParams): ListingSummary[] {
  const q = (params.get("q") ?? "").trim().toLowerCase();
  const priceMin = num(params.get("price_min"));
  const priceMax = num(params.get("price_max"));
  const areaMin = num(params.get("area_min"));
  const areaMax = num(params.get("area_max"));
  const status = list(params, "status");
  const landType = list(params, "land_type_code");
  const units = list(params, "admin_unit_code");
  const bbox = (params.get("bbox") ?? "").split(",").map(Number);
  const inBbox = (l: ListingSummary): boolean => {
    if (bbox.length !== 4 || bbox.some((n) => !Number.isFinite(n))) return true;
    const [w, s, e, n] = bbox as [number, number, number, number];
    const c = l.centroid;
    return c?.lon !== undefined && c.lat !== undefined && c.lon >= w && c.lon <= e && c.lat >= s && c.lat <= n;
  };
  const rows = all.filter(
    (l) =>
      (!q || `${l.title} ${l.address_display ?? ""} ${l.case_code}`.toLowerCase().includes(q)) &&
      (priceMin === null || l.price_vnd >= priceMin) &&
      (priceMax === null || l.price_vnd <= priceMax) &&
      (areaMin === null || l.area_m2 >= areaMin) &&
      (areaMax === null || l.area_m2 <= areaMax) &&
      (status.length === 0 || status.includes(l.status)) &&
      (landType.length === 0 || landType.includes(l.land_type?.code ?? "")) &&
      (units.length === 0 || units.includes(l.admin_unit?.code ?? "")) &&
      inBbox(l),
  );
  const sort = params.get("sort") ?? "-published_at";
  const key = sort.replace(/^-/, "");
  const dir = sort.startsWith("-") ? -1 : 1;
  const value = (l: ListingSummary): number =>
    key === "price_vnd" ? l.price_vnd : key === "area_m2" ? l.area_m2 : Date.parse(l.published_at ?? "1970-01-01");
  return [...rows].sort((a, b) => (value(a) - value(b)) * dir);
}

function paged<T>(rows: readonly T[], params: URLSearchParams, defaultSize = 20) {
  const pageSize = num(params.get("page_size")) ?? defaultSize;
  const page = num(params.get("page")) ?? 1;
  const start = (page - 1) * pageSize;
  return {
    data: rows.slice(start, start + pageSize),
    meta: { ...pageMeta(rows.length, pageSize), page, total_pages: Math.ceil(rows.length / pageSize) },
  };
}

export const publicHandlers = [
  http.get(`${BASE}/listings`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const rows = isEmpty() ? [] : filterListings(MOCK_LISTINGS, params);
    return json(paged(rows, params));
  }),

  http.get(`${BASE}/listings/:id`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const found = mockListingDetail(String(params.id));
    // G14: transaction-service thật trả land_type chỉ có code; client tra tên từ GET /land-types.
    const detail = found && isMockLandTypeCodeOnly() && found.land_type ? { ...found, land_type: { code: found.land_type.code } } : found;
    return detail ? json({ data: detail }) : envelope(404, "NOT_FOUND", "Không tìm thấy tin rao bán.");
  }),

  http.get(`${BASE}/listings/:id/similar`, async ({ params, request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const rows = isEmpty() ? [] : MOCK_LISTINGS.filter((l) => l.id !== params.id && l.status === "published");
    return json(paged(rows, new URL(request.url).searchParams, 3));
  }),

  // Thân yêu cầu không bắt buộc, chỉ nhận `source` theo chk_view_source; trả 204 (task T1.C6).
  http.post(`${BASE}/listings/:id/views`, async ({ request }) => {
    const text = await request.text();
    if (text.trim() !== "") {
      let body: unknown;
      try {
        body = JSON.parse(text);
      } catch {
        return envelope(400, "VALIDATION_FAILED", "Thân yêu cầu không đúng định dạng.");
      }
      const keys = typeof body === "object" && body !== null ? Object.keys(body) : ["?"];
      const source = (body as { source?: unknown } | null)?.source;
      if (keys.some((k) => k !== "source") || (source !== undefined && !VIEW_SOURCES.includes(source as string))) {
        return envelope(400, "VALIDATION_FAILED", "Nguồn lượt xem không hợp lệ.");
      }
    }
    return new HttpResponse(null, { status: 204 });
  }),

  // PUT không nhận If-Match (docs/04 mục 1.8, task T1.C6). Giả lập chưa có phiên công dân nên trả 401.
  http.put(`${BASE}/me/saved-listings/:listingId`, ({ request }) =>
    request.headers.has("If-Match")
      ? envelope(400, "VALIDATION_FAILED", "Thao tác lưu tin không nhận If-Match.")
      : envelope(401, "AUTH_REQUIRED", "Cần đăng nhập bằng VNeID để lưu tin."),
  ),

  http.get(`${BASE}/news`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const cats = list(params, "category");
    const q = (params.get("q") ?? "").trim().toLowerCase();
    const asc = params.get("sort") === "published_at";
    // Bản nháp và tin đã thu hồi không xuất hiện trong danh sách (docs/07 C-22).
    const matching = isEmpty()
      ? []
      : MOCK_NEWS.filter((n) => n.status === "published" && (!q || `${n.title} ${n.summary ?? ""}`.toLowerCase().includes(q)));
    // category_counts tính theo q, bỏ qua category (NewsListMeta, task T1.C6).
    const counts = matching.reduce<Record<string, number>>(
      (acc, n) => (n.category ? { ...acc, [n.category]: (acc[n.category] ?? 0) + 1 } : acc),
      {},
    );
    const rows = matching
      .filter((n) => cats.length === 0 || cats.includes(n.category ?? ""))
      .sort((a, b) => (Date.parse(a.published_at ?? "") - Date.parse(b.published_at ?? "")) * (asc ? 1 : -1));
    const page = paged(rows, params);
    return json({ data: page.data.map((n) => ({ ...n, version_history: null })), meta: { ...page.meta, category_counts: counts } });
  }),

  http.get(`${BASE}/news/:slug`, async ({ params, request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const item = MOCK_NEWS.find((n) => n.slug === params.slug && n.status !== "draft");
    if (!item) return envelope(404, "NOT_FOUND", "Không tìm thấy tin.");
    const wanted = num(new URL(request.url).searchParams.get("version_no"));
    if (wanted === null) return json({ data: item });
    const old = mockNewsVersion(item, wanted);
    return old ? json({ data: old }) : envelope(404, "NOT_FOUND", "Không có phiên bản đã phát hành này.");
  }),

  http.get(`${BASE}/parcels/:code`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const parcel = MOCK_LISTINGS.map((l) => mockListingDetail(l.id)?.parcel).find((p) => p?.parcel_code === params.code);
    return parcel ? json({ data: parcel }) : envelope(404, "NOT_FOUND", "Không tìm thấy thửa đất.");
  }),

  http.get(`${BASE}/digitization-coverage`, async () => {
    const r = await scenarioResponse(false);
    if (r) return r;
    return json({ data: MOCK_COVERAGE, meta: reportMeta() });
  }),

  http.get(`${BASE}/market-prices`, async () => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const data = isEmpty()
      ? { ...MOCK_MARKET, transaction_count: 0, min_price_per_m2_vnd: null, median_price_per_m2_vnd: null, max_price_per_m2_vnd: null, monthly_medians: [], recent_transactions: [] }
      : MOCK_MARKET;
    return json({ data, meta: reportMeta() });
  }),

  http.get(`${BASE}/map/clusters`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const [w, so, e, n] = (params.get("bbox") ?? "").split(",").map(Number);
    const inside = (c: (typeof MOCK_CLUSTERS)[number]): boolean =>
      [w, so, e, n].some((x) => x === undefined || !Number.isFinite(x)) ||
      (c.lon !== undefined && c.lat !== undefined && c.lon >= (w as number) && c.lon <= (e as number) && c.lat >= (so as number) && c.lat <= (n as number));
    const types = list(params, "land_type_code");
    const data = isEmpty() ? [] : MOCK_CLUSTERS.filter((c) => inside(c) && clusterMatchesLandType(c, types));
    const total = data.reduce((n, c) => n + (c.parcel_count ?? 0), 0);
    return json({ data, meta: { zoom: num(params.get("zoom")) ?? 0, bbox: params.get("bbox") ?? "", total_in_viewport: total } });
  }),

  http.get(`${BASE}/cases`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const states = list(params, "state");
    const rows = isEmpty() ? [] : MOCK_CASES.filter((c) => states.length === 0 || states.includes(c.state ?? ""));
    return json(paged(rows, params));
  }),

  // Tile vector khi chưa có pg_tileserv (T1.9): trả tile rỗng, không vẽ gì.
  http.get(`${BASE}/tiles/*`, () => new HttpResponse(new ArrayBuffer(0), { headers: { "Content-Type": "application/vnd.mapbox-vector-tile" } })),

  // blockchain-service: API công khai sổ cái Besu (C-23, docs/04 mục 3.13b).
  // Chỉ trả lô đã xác nhận, đúng bảy trường công khai; không có id, mã hồ sơ hay PII.
  http.get(`${BASE}/ledger/anchors`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const blockRaw = params.get("block_number");
    const txHash = params.get("tx_hash");
    const matching = isEmpty()
      ? []
      : MOCK_LEDGER_ANCHORS.filter(
          (a) =>
            (blockRaw === null || String(a.block_number) === blockRaw) &&
            (txHash === null || a.tx_hash.toLowerCase() === txHash.toLowerCase()),
        );
    return json(paged(matching, params));
  }),

  http.get(`${BASE}/ledger/anchors/:tx_hash`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const hash = String(params.tx_hash).toLowerCase();
    if (!/^0x[0-9a-f]{64}$/.test(hash)) return envelope(400, "VALIDATION_FAILED", "Mã giao dịch sai định dạng.");
    const found = isEmpty() ? undefined : MOCK_LEDGER_ANCHORS.find((a) => a.tx_hash === hash);
    return found ? json({ data: found }) : envelope(404, "NOT_FOUND", "Không tìm thấy lô đã xác nhận.");
  }),
];
