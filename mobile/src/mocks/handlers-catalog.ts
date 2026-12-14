// Handler MSW cho danh mục công khai, giá đất, geocode và quy hoạch thửa (task T1.10b), dựng theo
// contracts/openapi sau task T1.C6. Dữ liệu là giả lập (fixtures-catalog.ts).
import { http } from "msw";
import type { components as Pricing } from "@/api/generated/pricing-service";
import {
  MOCK_ADMIN_UNITS,
  MOCK_EFFECTIVE_ON,
  MOCK_GEOCODE,
  MOCK_K,
  MOCK_LAND_TYPES,
  MOCK_PERIOD,
  MOCK_ZONES,
  ZONE_WITHOUT_K,
  mockParcelPrice,
  mockPlanning,
  mockPositions,
  mockPrice,
} from "./fixtures-catalog";
import { BASE, envelope, isEmpty, json, pageMeta, scenarioResponse } from "./respond";

type Position = Pricing["schemas"]["LandPricePosition"];

const PRICE_NOTICE = "Giá bảng là căn cứ tính thuế, lệ phí và tiền sử dụng đất, không phải giá thị trường.";
const NO_REFERENCE_MESSAGE = "Chưa xác định được giá tham chiếu theo bảng giá đất cho thửa đất này.";
const POSITION_CODES: readonly Position[] = ["position_1", "position_2", "position_3", "position_4"];

function priceMeta(params: URLSearchParams) {
  return { period: MOCK_PERIOD, effective_on: params.get("effective_on") ?? MOCK_EFFECTIVE_ON };
}

function landTypeRef(code: string) {
  // CC-136: pricing-service chưa có nguồn tên loại đất, hợp đồng cho phép thiếu `name`; client tra từ /land-types.
  return { code };
}

function missing(field: string) {
  return envelope(400, "VALIDATION_FAILED", `Thiếu tham số bắt buộc ${field}.`);
}

export const catalogHandlers = [
  http.get(`${BASE}/admin-units`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const level = new URL(request.url).searchParams.get("level");
    const rows = MOCK_ADMIN_UNITS.filter((u) => !level || u.level === level);
    return json({ data: rows });
  }),

  // Danh mục phường, xã của cổng quản trị (G-ADMIN-UNITS, T3.3): cụm /admin/**, phân trang PageMeta.
  http.get(`${BASE}/admin/admin-units`, async ({ request }) => {
    const r = await scenarioResponse(true);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const size = Number(params.get("page_size") ?? "20") || 20;
    const page = Number(params.get("page") ?? "1") || 1;
    // AdminUnitAdmin (T3.C0): phần chung của AdminUnitRef cộng trường phiên bản danh mục.
    const rows = MOCK_ADMIN_UNITS.slice((page - 1) * size, page * size).map((u) => ({
      code: u.code,
      name: u.name ?? u.code,
      level: u.level ?? "ward",
      legacy_province_code: u.legacy_province_code ?? null,
      status: "active",
      valid_from: "2025-07-01",
      valid_to: null,
      version: 1,
    }));
    const total = MOCK_ADMIN_UNITS.length;
    return json({ data: rows, meta: { page, page_size: size, total_items: total, total_pages: Math.ceil(total / size) } });
  }),

  http.get(`${BASE}/land-types`, async () => {
    const r = await scenarioResponse(false);
    if (r) return r;
    return json({ data: MOCK_LAND_TYPES });
  }),

  http.get(`${BASE}/land-prices/zones`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const unit = params.get("admin_unit_code");
    if (!unit) return missing("admin_unit_code");
    const rows = isEmpty() ? [] : MOCK_ZONES.filter((z) => z.admin_unit?.code === unit);
    return json({ data: rows, meta: { ...pageMeta(rows.length, rows.length || 20), ...priceMeta(params) } });
  }),

  http.get(`${BASE}/land-prices/compare`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const unit = params.get("admin_unit_code");
    const landType = params.get("land_type_code");
    if (!unit) return missing("admin_unit_code");
    if (!landType) return missing("land_type_code");
    const position = (POSITION_CODES.find((p) => p === params.get("position_code")) ?? "position_1") as Position;
    const rows = isEmpty()
      ? []
      : MOCK_ZONES.filter((z) => z.admin_unit?.code === unit)
          .flatMap((zone) => {
            const price = mockPrice(zone.zone_code, landType, position);
            if (price === null) return [];
            const k = zone.zone_code === ZONE_WITHOUT_K ? null : MOCK_K;
            return [{ zone, price_per_m2: price, price_after_k_per_m2: k === null ? null : Math.round(price * k) }];
          })
          .sort((a, b) => b.price_per_m2 - a.price_per_m2);
    return json({ data: rows, meta: { ...priceMeta(params), land_type: landTypeRef(landType), position_code: position, k_coefficient: MOCK_K } });
  }),

  http.get(`${BASE}/land-prices/parcel/:code`, async ({ params, request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const code = String(params.code);
    const data = mockParcelPrice(code);
    if (data) return json({ data, meta: priceMeta(new URL(request.url).searchParams) });
    if (mockPlanning(code)) return envelope(422, "PRICE_REFERENCE_UNAVAILABLE", NO_REFERENCE_MESSAGE);
    return envelope(404, "NOT_FOUND", "Không tìm thấy thửa đất.");
  }),

  http.get(`${BASE}/land-prices`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const zoneCode = params.get("zone_code");
    const landType = params.get("land_type_code");
    if (!zoneCode) return missing("zone_code");
    if (!landType) return missing("land_type_code");
    const zone = MOCK_ZONES.find((z) => z.zone_code === zoneCode);
    if (!zone) return envelope(404, "NOT_FOUND", "Không tìm thấy vùng giá trong kỳ bảng giá đang áp dụng.");
    if (zoneCode === ZONE_WITHOUT_K) return envelope(422, "PRICE_REFERENCE_UNAVAILABLE", NO_REFERENCE_MESSAGE);
    return json({
      data: {
        zone,
        land_type: landTypeRef(landType),
        period: MOCK_PERIOD,
        k_coefficient: MOCK_K,
        positions: isEmpty() ? [] : mockPositions(zoneCode, landType),
        notice: PRICE_NOTICE,
      },
      meta: priceMeta(params),
    });
  }),

  http.get(`${BASE}/map/geocode`, async ({ request }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const params = new URL(request.url).searchParams;
    const q = (params.get("q") ?? "").trim().toLowerCase();
    if (q.length < 2) return envelope(400, "VALIDATION_FAILED", "Từ khoá tìm cần ít nhất 2 ký tự.");
    const limit = Math.min(Math.max(Number(params.get("limit") ?? "5") || 5, 1), 10);
    const rows = MOCK_GEOCODE.filter((g) => g.label.toLowerCase().includes(q) || (g.parcel_code ?? "").toLowerCase().includes(q));
    return json({ data: rows.slice(0, limit) });
  }),

  http.get(`${BASE}/map/parcels/:code/planning`, async ({ params }) => {
    const r = await scenarioResponse(false);
    if (r) return r;
    const data = mockPlanning(String(params.code));
    return data ? json({ data }) : envelope(404, "NOT_FOUND", "Không tìm thấy thửa đất.");
  }),
];
