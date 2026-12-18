/**
 * Dữ liệu thửa đất Cô Tô dùng chung cho bản đồ trang chủ và trang Bản đồ đất đai (/ban-do).
 * Nguồn: /data/coto-parcels.json — 7.967 thửa sinh từ docs/geo_coto/CoTo_BanDo_data.js (hình học,
 * tờ, thửa, mã loại đất gốc, diện tích, mã thửa, TT đăng ký) cập nhật thuộc tính pháp lý mới nhất
 * từ docs/geo_coto/tổng hợp dữ liệu đã đẩy lên TTC.xlsx (Data_TongHop): 3.461 thửa khớp tờ–thửa
 * dùng mã loại đất chính, diện tích pháp lý và địa chỉ đầy đủ; 4.506 thửa còn lại giữ dữ liệu bản đồ.
 */
export const COTO_PARCELS_URL = "/data/coto-parcels.json";

export const COTO_BOUNDS: [[number, number], [number, number]] = [
  [107.706, 20.943],
  [108.025, 21.251],
];

export const COTO_INITIAL_CENTER: [number, number] = [107.776, 20.991];
export const COTO_INITIAL_ZOOM = 13;

/** Bảng màu lớp đất theo trang GIS Cô Tô (CoTo-GIS.html) — mã chính trước dấu '+'. */
export const PARCEL_COLORS: Readonly<Record<string, string>> = {
  ODT: "#f69f91",
  ONT: "#ffd398",
  DGT: "#fffefa",
  LUC: "#d6e991",
  LUK: "#b5db86",
  BHK: "#bde4a4",
  CLN: "#80c49b",
  RSX: "#5fa87c",
  RPH: "#459c77",
  DTL: "#93d3eb",
  SON: "#7ec3e1",
  COC: "#ffe699",
  BCS: "#ebdfca",
};

export type CompactParcelMeta = [
  sheet: string | number,
  no: string | number,
  rawType: string | null,
  area: number | null,
  mapNo: string | null,
  ttdk: string | number | null,
  address: string | null,
];
export type CompactParcel = [CompactParcelMeta, number[][][][][]];

export interface CotoParcel {
  id: number;
  sheet: string;
  no: string;
  parcelCode: string;
  code: string;
  rawType: string;
  area: number | null;
  mapNo: string;
  ttdk: string;
  address: string;
  geometry: { type: "MultiPolygon"; coordinates: number[][][][][] };
}

export interface CotoGeoFeature {
  type: "Feature";
  id: number;
  properties: {
    idx: number;
    sheet: string;
    no: string;
    code: string;
    rawType: string;
    area: number | null;
    mapNo: string;
    ttdk: string;
    address: string;
  };
  geometry: { type: "MultiPolygon"; coordinates: number[][][][][] };
}

export interface CotoFeatureCollection {
  type: "FeatureCollection";
  features: CotoGeoFeature[];
}

export function text(v: unknown): string {
  if (v === null || v === undefined) return "";
  return String(v).trim();
}

export function num(v: unknown): number | null {
  if (v === null || v === undefined || v === "") return null;
  const n = Number(v);
  return Number.isFinite(n) ? n : null;
}

export function colorOf(rawType: string): string {
  const code = rawType.replace(/\s+/g, "").split("+")[0] ?? "";
  return PARCEL_COLORS[code] ?? "#e7ddc9";
}

/** Bỏ dấu tiếng Việt và chữ hoa để tìm kiếm gần đúng. */
export function fold(input: string): string {
  return input
    .normalize("NFD")
    .replace(/[\u0300-\u036f]/g, "")
    .replace(/đ/g, "d")
    .replace(/Đ/g, "D")
    .toLowerCase();
}

export function toParcels(rows: CompactParcel[]): CotoParcel[] {
  return rows.map(([meta, coordinates], id) => {
    const [sheet, no, rawType, area, mapNo, ttdk, address] = meta;
    const type = text(rawType) || "—";
    const sheetText = text(sheet);
    const noText = text(no);
    return {
      id,
      sheet: sheetText,
      no: noText,
      parcelCode: `CT-${sheetText.replace(/\s+/g, "-")}-${noText.replace(/\s+/g, "-")}`,
      code: type.replace(/\s+/g, "").split("+")[0] ?? "",
      rawType: type,
      area: num(area),
      mapNo: text(mapNo),
      ttdk: text(ttdk),
      address: text(address),
      geometry: { type: "MultiPolygon", coordinates },
    };
  });
}

export function toCollection(parcels: readonly CotoParcel[]): CotoFeatureCollection {
  return {
    type: "FeatureCollection",
    features: parcels.map((p) => ({
      type: "Feature",
      id: p.id,
      properties: {
        idx: p.id,
        sheet: p.sheet,
        no: p.no,
        code: p.code,
        rawType: p.rawType,
        area: p.area,
        mapNo: p.mapNo,
        ttdk: p.ttdk,
        address: p.address,
      },
      geometry: p.geometry,
    })),
  };
}

export function geometryBounds(geometry: unknown): [[number, number], [number, number]] | null {
  let west = Infinity;
  let south = Infinity;
  let east = -Infinity;
  let north = -Infinity;
  const visit = (value: unknown): void => {
    if (!Array.isArray(value)) return;
    if (value.length >= 2 && typeof value[0] === "number" && typeof value[1] === "number") {
      west = Math.min(west, value[0]);
      east = Math.max(east, value[0]);
      south = Math.min(south, value[1]);
      north = Math.max(north, value[1]);
      return;
    }
    for (const item of value) visit(item);
  };
  if (geometry && typeof geometry === "object" && "coordinates" in geometry) {
    visit((geometry as { coordinates: unknown }).coordinates);
  }
  if (!Number.isFinite(west) || !Number.isFinite(south) || !Number.isFinite(east) || !Number.isFinite(north)) {
    return null;
  }
  return [
    [west, south],
    [east, north],
  ];
}

let cached: Promise<CotoParcel[]> | null = null;

/** Nạp và giải nén danh sách thửa; giữ một Promise dùng chung cho cả phiên trang. */
export function loadCotoParcels(): Promise<CotoParcel[]> {
  if (!cached) {
    cached = fetch(COTO_PARCELS_URL)
      .then((res) => {
        if (!res.ok) throw new Error(String(res.status));
        return res.json() as Promise<CompactParcel[]>;
      })
      .then(toParcels)
      .catch((err: unknown) => {
        cached = null;
        throw err;
      });
  }
  return cached;
}

export interface ParcelFilters {
  q: string;
  sheet: string;
  type: string;
  size: "" | "duoi-100" | "100-500" | "tren-500";
  sort: "" | "area-asc" | "area-desc";
}

export const NO_PARCEL_FILTERS: ParcelFilters = { q: "", sheet: "", type: "", size: "", sort: "" };

/** Lọc danh sách thửa theo ô tìm kiếm, tờ bản đồ, mã loại đất chính và khoảng diện tích. */
export function filterParcels(parcels: readonly CotoParcel[], f: ParcelFilters): CotoParcel[] {
  const needle = fold(f.q.trim());
  const out = parcels.filter((p) => {
    if (f.sheet && p.sheet !== f.sheet) return false;
    if (f.type && p.code !== f.type) return false;
    if (f.size === "duoi-100" && !(p.area !== null && p.area < 100)) return false;
    if (f.size === "100-500" && !(p.area !== null && p.area >= 100 && p.area <= 500)) return false;
    if (f.size === "tren-500" && !(p.area !== null && p.area > 500)) return false;
    if (!needle) return true;
    const haystack = fold(
      [
        p.sheet,
        p.no,
        p.sheet + "/" + p.no,
        p.sheet + "-" + p.no,
        p.parcelCode,
        p.parcelCode.replace(/-/g, " "),
        p.mapNo,
        p.address,
        p.rawType,
      ].join(" "),
    );
    return haystack.includes(needle);
  });
  if (f.sort === "area-asc") out.sort((a, b) => (a.area ?? 0) - (b.area ?? 0));
  if (f.sort === "area-desc") out.sort((a, b) => (b.area ?? 0) - (a.area ?? 0));
  return out;
}

/** Các tờ bản đồ và mã loại đất chính có trong dữ liệu (để dựng bộ lọc). */
export function parcelFacets(parcels: readonly CotoParcel[]): { sheets: string[]; types: string[] } {
  const sheets = [...new Set(parcels.map((p) => p.sheet))].sort((a, b) => Number(a) - Number(b) || a.localeCompare(b));
  const types = [...new Set(parcels.map((p) => p.code))].filter(Boolean).sort();
  return { sheets, types };
}
