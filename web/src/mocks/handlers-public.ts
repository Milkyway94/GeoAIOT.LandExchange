// Handler MSW cho tám màn công khai (T1.10) và các khối nối lại ở T1.5. Dựng theo contracts/openapi.
import { http, HttpResponse } from "msw";
import type { components as Transaction } from "@/api/generated/transaction-service";
import {
  MOCK_CASES,
  MOCK_CLUSTERS,
  MOCK_COVERAGE,
  MOCK_LAND_PRICE,
  MOCK_LISTINGS,
  MOCK_MARKET,
  MOCK_NEWS,
  mockListingDetail,
} from "./fixtures-public";
import { BASE, envelope, isEmpty, json, pageMeta, reportMeta, scenarioResponse } from "./respond";

type ListingSummary = Transaction["schemas"]["ListingSummary"];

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
    const detail = mockListingDetail(String(params.id));
    return detail ? json({ data: detail }) : envelope(404, "NOT_FOUND", "Không tìm thấy tin rao bán.");
  }),

  http.get(`${BASE}/listings/:id/similar`, async ({ params, request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const rows = isEmpty() ? [] : MOCK_LISTINGS.filter((l) => l.id !== params.id && l.status === "published");
    return json(paged(rows, new URL(request.url).searchParams, 3));
  }),

  http.post(`${BASE}/listings/:id/views`, () => json({ data: {} })),

  http.put(`${BASE}/me/saved-listings/:listingId`, () =>
    envelope(401, "AUTH_REQUIRED", "Cần đăng nhập bằng VNeID để lưu tin."),
  ),

  http.get(`${BASE}/news`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const cats = list(params, "category");
    // Bản nháp và tin đã thu hồi không xuất hiện trong danh sách (docs/07 C-22).
    const rows = isEmpty()
      ? []
      : MOCK_NEWS.filter((n) => n.status === "published" && (cats.length === 0 || cats.includes(n.category ?? "")));
    return json(paged(rows, params));
  }),

  http.get(`${BASE}/news/:slug`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const item = MOCK_NEWS.find((n) => n.slug === params.slug && n.status !== "draft");
    return item ? json({ data: item }) : envelope(404, "NOT_FOUND", "Không tìm thấy tin.");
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

  http.get(`${BASE}/land-prices`, async () => {
    const r = await scenarioResponse(false);
    if (r) return r;
    return json({ data: isEmpty() ? { ...MOCK_LAND_PRICE, positions: [] } : MOCK_LAND_PRICE });
  }),

  http.get(`${BASE}/map/clusters`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const [w, so, e, n] = (params.get("bbox") ?? "").split(",").map(Number);
    const inside = (c: (typeof MOCK_CLUSTERS)[number]): boolean =>
      [w, so, e, n].some((x) => x === undefined || !Number.isFinite(x)) ||
      (c.lon !== undefined && c.lat !== undefined && c.lon >= (w as number) && c.lon <= (e as number) && c.lat >= (so as number) && c.lat <= (n as number));
    const data = isEmpty() ? [] : MOCK_CLUSTERS.filter(inside);
    return json({ data, meta: { zoom: num(params.get("zoom")) ?? 0, bbox: params.get("bbox") ?? "", total_in_viewport: data.length } });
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
];
