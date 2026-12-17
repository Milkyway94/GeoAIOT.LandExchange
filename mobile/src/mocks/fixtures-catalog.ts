// DỮ LIỆU GIẢ LẬP cho danh mục công khai, giá đất, geocode và quy hoạch (task T1.10b, hợp đồng T1.C6).
// Không phải số liệu thật của TP Cần Thơ: mã đơn vị, mã vùng giá, giá bảng, hệ số K đều là giả lập (tiền tố GL-).
// Tên và mã loại đất lấy theo dữ liệu nạp sẵn của bảng land_type (db/land_parcel/migrations/V001__init.sql).
import type { components as LandParcel } from "@/api/generated/land-parcel-service";
import type { components as Pricing } from "@/api/generated/pricing-service";
import { HUNG_PHU, NHON_AI, NINH_KIEU, TAN_AN, VI_THANH } from "./fixtures-public";

type AdminUnit = LandParcel["schemas"]["AdminUnitRef"];
type LandTypePublic = LandParcel["schemas"]["LandTypePublic"];
type GeocodeResult = LandParcel["schemas"]["GeocodeResult"];
type ParcelPlanning = LandParcel["schemas"]["ParcelPlanning"];
type LandPriceZone = Pricing["schemas"]["LandPriceZone"];
type LandPricePeriod = Pricing["schemas"]["LandPricePeriod"];
type ParcelLandPrice = Pricing["schemas"]["ParcelLandPrice"];
type Position = Pricing["schemas"]["LandPricePosition"];

const SOC_TRANG: AdminUnit = { code: "GL-ST", name: "Phường Sóc Trăng", level: "ward", legacy_province_code: "GL-ST" };

/** Bảy phường, xã giả lập thuộc ba địa bàn trước sắp xếp; không có cấp huyện. */
export const MOCK_ADMIN_UNITS: readonly AdminUnit[] = [TAN_AN, NINH_KIEU, HUNG_PHU, NHON_AI, SOC_TRANG, VI_THANH];

export const MOCK_LAND_TYPES: readonly LandTypePublic[] = [
  { code: "ODT", name: "Đất ở tại đô thị", group_code: "residential", is_tradable: true },
  { code: "ONT", name: "Đất ở tại nông thôn", group_code: "residential", is_tradable: true },
  { code: "TMD", name: "Đất thương mại, dịch vụ", group_code: "commercial", is_tradable: true },
  { code: "SKC", name: "Đất sản xuất, kinh doanh", group_code: "production", is_tradable: true },
  { code: "CLN", name: "Đất trồng cây lâu năm", group_code: "agricultural", is_tradable: true },
  { code: "LUA", name: "Đất trồng lúa", group_code: "agricultural", is_tradable: true },
  { code: "NNP", name: "Đất nông nghiệp khác", group_code: "agricultural", is_tradable: true },
];

export const MOCK_PERIOD: LandPricePeriod = {
  period_id: "5d1e2f3a-0000-4000-8000-000000000001",
  period_name: "Bảng giá đất giả lập áp dụng từ 01/01/2026",
  valid_from: "2026-01-01",
  valid_to: null,
  legal_basis: "Căn cứ giả lập",
};

/** Ngày tra cố định để ảnh chụp ổn định giữa các lần chạy. */
export const MOCK_EFFECTIVE_ON = "2026-12-10";

export const MOCK_ZONES: readonly LandPriceZone[] = [
  { zone_code: "GL-TA-01", name: "Đường giả lập số 1", admin_unit: TAN_AN, street_name: "Đường giả lập số 1", segment_desc: "Toàn tuyến (giả lập)" },
  { zone_code: "GL-TA-02", name: "Đường giả lập số 2", admin_unit: TAN_AN, street_name: "Đường giả lập số 2", segment_desc: null },
  { zone_code: "GL-TA-03", name: "Đường giả lập số 3", admin_unit: TAN_AN, street_name: "Đường giả lập số 3", segment_desc: null },
  { zone_code: "GL-NK-01", name: "Đường giả lập số 4", admin_unit: NINH_KIEU, street_name: "Đường giả lập số 4", segment_desc: null },
  // Vùng chưa có hệ số K hiệu lực: GET /land-prices trả 422 PRICE_REFERENCE_UNAVAILABLE.
  { zone_code: "GL-NK-02", name: "Đường giả lập số 5 (chưa có hệ số K)", admin_unit: NINH_KIEU, street_name: "Đường giả lập số 5", segment_desc: null },
];

export const ZONE_WITHOUT_K = "GL-NK-02";

/** Giá bảng vị trí 1 theo vùng, đồng/m² (giả lập). Vị trí 2..4 tính theo tỉ lệ cố định để dữ liệu nhất quán. */
const POSITION_1_PRICE: Readonly<Record<string, number>> = {
  "GL-TA-01": 8_400_000,
  "GL-TA-02": 12_600_000,
  "GL-TA-03": 6_300_000,
  "GL-NK-01": 18_200_000,
  "GL-NK-02": 15_000_000,
};

const POSITIONS: readonly { code: Position; desc: string; ratio: number }[] = [
  { code: "position_1", desc: "Mặt tiền đường", ratio: 1 },
  { code: "position_2", desc: "Hẻm rộng từ 5 m", ratio: 0.6 },
  { code: "position_3", desc: "Hẻm rộng 3 m đến dưới 5 m", ratio: 0.4 },
  { code: "position_4", desc: "Hẻm rộng dưới 3 m", ratio: 0.3 },
];

export const MOCK_K = 1.15;

/** Hệ số loại đất so với đất ở đô thị trong dữ liệu giả lập. */
const LAND_TYPE_RATIO: Readonly<Record<string, number>> = { ODT: 1, ONT: 0.5, TMD: 0.8, SKC: 0.6, CLN: 0.1, LUA: 0.08, NNP: 0.08 };

export function mockPrice(zoneCode: string, landType: string, position: Position): number | null {
  const base = POSITION_1_PRICE[zoneCode];
  const lt = LAND_TYPE_RATIO[landType];
  const pos = POSITIONS.find((p) => p.code === position);
  if (base === undefined || lt === undefined || !pos) return null;
  return Math.round(base * lt * pos.ratio);
}

export function mockPositions(zoneCode: string, landType: string) {
  return POSITIONS.flatMap((p) => {
    const price = mockPrice(zoneCode, landType, p.code);
    return price === null
      ? []
      : [{ position_code: p.code, position_desc: p.desc, price_per_m2: price, price_after_k_per_m2: Math.round(price * MOCK_K) }];
  });
}

/** Giá tham chiếu một thửa: thửa 148 có vùng và vị trí; thửa 312 thiếu vùng giá (CC-104) nên trả 422. */
export const PARCEL_WITHOUT_ZONE = "312-GL-2026";

export function mockParcelPrice(parcelCode: string): ParcelLandPrice | null {
  if (parcelCode !== "148-GL-2026") return null;
  const zone = MOCK_ZONES[0] as LandPriceZone;
  const price = mockPrice(zone.zone_code, "ODT", "position_1") ?? 0;
  const afterK = Math.round(price * MOCK_K);
  const area = 120;
  return {
    parcel_code: parcelCode,
    admin_unit: TAN_AN,
    land_type: { code: "ODT" },
    area_m2: area,
    zone,
    position_code: "position_1",
    price_per_m2: price,
    k_coefficient: MOCK_K,
    price_after_k_per_m2: afterK,
    total_vnd: afterK * area,
    period: MOCK_PERIOD,
  };
}

export const MOCK_GEOCODE: readonly GeocodeResult[] = [
  { kind: "admin_unit", label: "Phường Tân An", admin_unit: TAN_AN, parcel_code: null, point: { lon: 105.765, lat: 10.04 }, zoom: 14, bbox: "105.74,10.02,105.79,10.06" },
  { kind: "admin_unit", label: "Phường Ninh Kiều", admin_unit: NINH_KIEU, parcel_code: null, point: { lon: 105.78, lat: 10.03 }, zoom: 14, bbox: "105.76,10.01,105.80,10.05" },
  { kind: "parcel", label: "Thửa 148-GL-2026 (giả lập)", admin_unit: HUNG_PHU, parcel_code: "148-GL-2026", point: { lon: 105.776, lat: 10.012 }, zoom: 17, bbox: null },
];

export function mockPlanning(parcelCode: string): ParcelPlanning | null {
  if (parcelCode === "148-GL-2026") {
    return { parcel_code: parcelCode, planning_status: "Phù hợp quy hoạch sử dụng đất (giả lập)", planning_affected_area_m2: 0, is_affected: false };
  }
  if (parcelCode === "067-GL-2026") {
    return { parcel_code: parcelCode, planning_status: "Một phần thuộc hành lang giao thông (giả lập)", planning_affected_area_m2: 24.5, is_affected: true };
  }
  // Thửa giả lập khác (mã dạng 225-GL-2026): chưa có dữ liệu quy hoạch từ VNPT iLIS.
  if (parcelCode === PARCEL_WITHOUT_ZONE || /^\d{3}-GL-2026$/.test(parcelCode)) {
    return { parcel_code: parcelCode, planning_status: null, planning_affected_area_m2: null, is_affected: null };
  }
  return null;
}
