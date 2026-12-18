"use client";

import "maplibre-gl/dist/maplibre-gl.css";
import { useEffect, useRef, useState } from "react";
import { X } from "lucide-react";
import type { Map as MlMap, MapMouseEvent, StyleSpecification } from "maplibre-gl";
import { formatArea } from "@/lib/format";
import { localityText } from "@/lib/locality";

const PARCELS_URL = "/data/coto-parcels.json";
const COTO_BOUNDS: [[number, number], [number, number]] = [
  [107.706, 20.943],
  [108.025, 21.251],
];
// Khung nhìn ban đầu: khu dân cư Cô Tô (giống trang CoTo-GIS.html).
const INITIAL_CENTER: [number, number] = [107.776, 20.991];
const INITIAL_ZOOM = 13;

// Bảng màu lớp đất theo trang GIS Cô Tô (CoTo-GIS.html) — mã chính trước dấu '+'.
const PARCEL_COLORS: Readonly<Record<string, string>> = {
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

interface ParcelDetail {
  address_text?: string | null;
  land_type?: { name?: string | null };
  area_m2?: number | null;
}

interface SelectedParcel {
  sheet: string;
  no: string;
  code: string;
  rawType: string;
  area: number | null;
  mapNo: string;
  ttdk: string;
  detail: ParcelDetail | null;
}

/** Một dòng dữ liệu nén trong /data/coto-parcels.json: [[tờ, thửa, loại đất gốc, diện tích, mã thửa, TTĐK], toạ độ]. */
type CompactParcel = [
  [string | number, string | number, string | null, number | null, string | null, string | number | null],
  number[][][][][],
];

interface GeoFeature {
  type: "Feature";
  properties: unknown;
  geometry: {
    type: string;
    coordinates: unknown;
  };
}

interface GeoCollection {
  type: "FeatureCollection";
  features: GeoFeature[];
}

function text(v: unknown): string {
  if (v === null || v === undefined) return "";
  return String(v).trim();
}

function num(v: unknown): number | null {
  if (v === null || v === undefined || v === "") return null;
  const n = Number(v);
  return Number.isFinite(n) ? n : null;
}

function colorOf(rawType: string): string {
  const code = rawType.replace(/\s+/g, "").split("+")[0] ?? "";
  return PARCEL_COLORS[code] ?? "#e7ddc9";
}

function geometryBounds(geometry: unknown): [[number, number], [number, number]] | null {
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

function toCollection(rows: CompactParcel[]): GeoCollection {
  return {
    type: "FeatureCollection",
    features: rows.map(([meta, coordinates]) => {
      const [sheet, no, rawType, area, mapNo, ttdk] = meta;
      const type = text(rawType) || "—";
      return {
        type: "Feature",
        properties: {
          sheet: text(sheet),
          no: text(no),
          code: type.replace(/\s+/g, "").split("+")[0] ?? "",
          rawType: type,
          area: num(area),
          mapNo: text(mapNo),
          ttdk: text(ttdk),
        },
        geometry: { type: "MultiPolygon", coordinates },
      };
    }),
  };
}

function fillColorExpression(): unknown[] {
  const expr: unknown[] = ["match", ["get", "code"]];
  for (const [code, color] of Object.entries(PARCEL_COLORS)) expr.push(code, color);
  expr.push("#e7ddc9");
  return expr;
}

let cachedParcels: Promise<GeoCollection> | null = null;

function loadParcels(): Promise<GeoCollection> {
  if (!cachedParcels) {
    cachedParcels = fetch(PARCELS_URL)
      .then((res) => {
        if (!res.ok) throw new Error(String(res.status));
        return res.json() as Promise<CompactParcel[]>;
      })
      .then(toCollection)
      .catch((err: unknown) => {
        cachedParcels = null;
        throw err;
      });
  }
  return cachedParcels;
}

/**
 * Bản đồ tương tác thửa đất Cô Tô trên trang chủ (phong cách CoTo-GIS.html):
 * vẽ 7.967 thửa từ /data/coto-parcels.json (dữ liệu GeoJSON nén, màu theo mã loại đất gốc),
 * kéo/thu phóng; bấm vào thửa tô sáng và hiện thông tin thửa (tờ, thửa, loại đất, diện tích,
 * mã thửa, TT đăng ký), kèm gọi API công khai /api/v1/parcels/{parcel_code} để bổ sung địa chỉ,
 * loại đất theo danh mục và "Phóng tới thửa".
 */
export function HomeMap() {
  const boxRef = useRef<HTMLDivElement>(null);
  const mapRef = useRef<MlMap | null>(null);
  const reqRef = useRef(0);
  const geomRef = useRef<unknown>(null);
  const [ready, setReady] = useState(false);
  const [failed, setFailed] = useState(false);
  const [selected, setSelected] = useState<SelectedParcel | null>(null);
  const [note, setNote] = useState<string>(
    "Bấm vào một thửa trên bản đồ để xem thông tin. Kéo để di chuyển, dùng nút + / − hoặc cuộn để thu phóng.",
  );
  const t = localityText();

  useEffect(() => {
    let cancelled = false;
    let map: MlMap | null = null;
    let observer: ResizeObserver | null = null;

    (async () => {
      try {
        const [ml, collection] = await Promise.all([import("maplibre-gl"), loadParcels()]);
        if (cancelled || !boxRef.current) return;
        const style = {
          version: 8,
          sources: {
            parcels: { type: "geojson", data: collection },
            "coto-selected": { type: "geojson", data: { type: "FeatureCollection", features: [] } },
          },
          layers: [
            {
              id: "coto-parcels-fill",
              type: "fill",
              source: "parcels",
              paint: { "fill-color": fillColorExpression(), "fill-opacity": 0.96 },
            },
            {
              id: "coto-parcels-line",
              type: "line",
              source: "parcels",
              paint: {
                "line-color": "#456f7c",
                "line-width": ["interpolate", ["linear"], ["zoom"], 10, 0.15, 14, 0.55, 17, 1.2],
              },
            },
            {
              id: "coto-selected-fill",
              type: "fill",
              source: "coto-selected",
              paint: { "fill-color": "#f45213", "fill-opacity": 0.3 },
            },
            {
              id: "coto-selected-line",
              type: "line",
              source: "coto-selected",
              paint: { "line-color": "#d8440d", "line-width": 2.4 },
            },
          ],
        } as unknown as StyleSpecification;
        map = new ml.Map({
          container: boxRef.current,
          style,
          center: INITIAL_CENTER,
          zoom: INITIAL_ZOOM,
          minZoom: 10,
          maxZoom: 18,
          maxBounds: [
            [107.66, 20.9],
            [108.08, 21.3],
          ],
          attributionControl: false,
          dragRotate: false,
          pitchWithRotate: false,
          touchPitch: false,
        });
        map.touchZoomRotate.disableRotation();
        map.addControl(new ml.NavigationControl({ showCompass: false }), "top-right");
        map.on("load", () => {
          if (cancelled) return;
          setReady(true);
        });
        map.on("error", () => undefined);
        map.on("mouseenter", "coto-parcels-fill", () => {
          map?.getCanvas().style.setProperty("cursor", "pointer");
        });
        map.on("mouseleave", "coto-parcels-fill", () => {
          map?.getCanvas().style.setProperty("cursor", "crosshair");
        });
        map.on("click", (e: MapMouseEvent) => {
          const current = map;
          if (!current) return;
          const features = current.queryRenderedFeatures(e.point, { layers: ["coto-parcels-fill"] }) as unknown as GeoFeature[];
          const feature = features[0];
          if (!feature) {
            setNote("Không có thửa đất tại vị trí vừa bấm. Hãy bấm vào vùng màu của một thửa.");
            return;
          }
          const p = (feature.properties ?? {}) as Record<string, unknown>;
          const sheet = text(p.sheet);
          const no = text(p.no);
          const code = `CT-${sheet.replace(/\s+/g, "-")}-${no.replace(/\s+/g, "-")}`;
          const reqId = ++reqRef.current;
          geomRef.current = feature.geometry;
          setSelected({
            sheet,
            no,
            code,
            rawType: text(p.rawType) || "—",
            area: num(p.area),
            mapNo: text(p.mapNo),
            ttdk: text(p.ttdk),
            detail: null,
          });
          setNote("");
          const source = current.getSource("coto-selected") as { setData?: (data: unknown) => void } | undefined;
          source?.setData?.({
            type: "FeatureCollection",
            features: [{ type: "Feature", geometry: feature.geometry, properties: {} }],
          });
          // Bổ sung thông tin công khai của thửa (địa chỉ, loại đất theo danh mục).
          fetch(`/api/v1/parcels/${encodeURIComponent(code)}`)
            .then((r) => (r.ok ? r.json() : null))
            .then((body: { data?: ParcelDetail } | null) => {
              if (reqId !== reqRef.current) return;
              setSelected((prev) => (prev && prev.code === code ? { ...prev, detail: body?.data ?? null } : prev));
            })
            .catch(() => undefined);
        });
        mapRef.current = map;
        observer = new ResizeObserver(() => map?.resize());
        observer.observe(boxRef.current);
      } catch {
        if (!cancelled) setFailed(true);
      }
    })();

    return () => {
      cancelled = true;
      observer?.disconnect();
      mapRef.current = null;
      map?.remove();
    };
  }, []);

  function resetView(): void {
    mapRef.current?.fitBounds(COTO_BOUNDS, { padding: 16, duration: 500 });
  }

  function zoomToSelected(): void {
    const map = mapRef.current;
    if (!map || !selected) return;
    const bounds = geometryBounds(geomRef.current);
    if (bounds) map.fitBounds(bounds, { padding: 55, maxZoom: 17, duration: 500 });
  }

  function closeInfo(): void {
    geomRef.current = null;
    reqRef.current += 1;
    setSelected(null);
    setNote("Bấm vào một thửa trên bản đồ để xem thông tin. Kéo để di chuyển, dùng nút + / − hoặc cuộn để thu phóng.");
    const source = mapRef.current?.getSource("coto-selected") as { setData?: (data: unknown) => void } | undefined;
    source?.setData?.({ type: "FeatureCollection", features: [] });
  }

  return (
    <div className="h-home-map" role="region" aria-label={`Bản đồ thửa đất ${t.locality || "Cô Tô"}`}>
      {/* Ảnh tĩnh cùng dữ liệu hiện trong lúc tải bản đồ (hoặc khi trình duyệt không dựng được WebGL). */}
      {/* eslint-disable-next-line @next/next/no-img-element -- ảnh tĩnh nội bộ, không cần bộ tối ưu ảnh */}
      <img
        className={`h-home-map__poster${ready && !failed ? " is-hidden" : ""}`}
        src="/images/trang-chu-ban-do-co-to.png"
        alt=""
        aria-hidden="true"
      />
      <div ref={boxRef} className="h-home-map__canvas" />
      <div className="h-home-map__top">
        <span className="h-home-map__chip">
          <span className="h-home-map__dot" aria-hidden="true" />
          Bản đồ thửa đất {t.locality || "Cô Tô"}
        </span>
      </div>
      <button type="button" className="h-home-map__home" onClick={resetView} aria-label="Về toàn cảnh Cô Tô" title="Toàn cảnh">
        ⌂
      </button>
      {failed ? (
        <div className="h-home-map__fallback" role="status">
          Trình duyệt không hiển thị được bản đồ tương tác. Mở <a href="/ban-do">bản đồ đất đai</a> để xem đầy đủ.
        </div>
      ) : null}
      <div className={`h-home-map__info${selected ? " is-open" : ""}`} aria-live="polite">
        {selected ? (
          <>
            <button type="button" className="h-home-map__close" onClick={closeInfo} aria-label="Đóng thông tin thửa">
              <X size={16} aria-hidden="true" />
            </button>
            <div className="h-home-map__eyebrow">THÔNG TIN THỬA ĐẤT</div>
            <h3 className="h-home-map__title">
              Tờ {selected.sheet || "—"} · Thửa {selected.no || "—"}
            </h3>
            <div className="h-home-map__row">
              <span className="h-home-map__tag" style={{ background: colorOf(selected.rawType) }}>
                {selected.rawType}
              </span>
              <span className="h-home-map__area tn">{formatArea(selected.area ?? selected.detail?.area_m2)}</span>
            </div>
            <dl className="h-home-map__facts">
              <div>
                <dt>Mã thửa</dt>
                <dd>{selected.mapNo || "—"}</dd>
              </div>
              <div>
                <dt>TT đăng ký</dt>
                <dd>{selected.ttdk || "—"}</dd>
              </div>
              {selected.detail?.land_type?.name ? (
                <div>
                  <dt>Loại đất</dt>
                  <dd>{selected.detail.land_type.name}</dd>
                </div>
              ) : null}
              {selected.detail?.address_text ? (
                <div className="h-home-map__wide">
                  <dt>Địa chỉ</dt>
                  <dd>{selected.detail.address_text}</dd>
                </div>
              ) : null}
            </dl>
            <div className="h-home-map__actions">
              <button type="button" className="h-home-map__btn" onClick={zoomToSelected}>
                Phóng tới thửa
              </button>
              <a className="h-home-map__link" href="/ban-do">
                Mở bản đồ đất đai →
              </a>
            </div>
          </>
        ) : (
          <p className="h-home-map__note">{note}</p>
        )}
      </div>
    </div>
  );
}
