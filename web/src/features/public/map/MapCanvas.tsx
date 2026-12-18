"use client";

import type { Map as MlMap, Marker, StyleSpecification } from "maplibre-gl";
import { useEffect, useRef, useState } from "react";
import { formatPriceShort } from "@/lib/format";
import { withLocality } from "@/lib/locality";
import { getRuntimeConfig } from "@/lib/runtimeConfig";
import { initialView, MAP_LAYERS, type Bounds, type LayerKey, type PinTone, type TileConfig } from "./mapConfig";

export interface PricePin {
  lon: number;
  lat: number;
  count: number;
  priceMin: number | null;
  /** Sắc thái chú giải theo trạng thái tin (MapCluster.status, status_counts). */
  tone: PinTone;
  /** Mô tả trạng thái cho trình đọc màn hình. */
  statusText: string;
}

/** Điểm cần bay tới sau khi tìm địa chỉ (GET /map/geocode). `seq` đổi mỗi lần tìm để bay lại cùng điểm. */
export interface MapFocus {
  lon: number;
  lat: number;
  zoom: number;
  seq: number;
}

interface Props {
  tiles: TileConfig;
  layers: ReadonlySet<LayerKey>;
  pins: readonly PricePin[];
  focus: MapFocus | null;
  onBoundsChange: (b: Bounds, zoom: number) => void;
  onPinSelect: (pin: PricePin) => void;
}

type Status = "loading" | "ready" | "failed";

// Lớp nền: MAP_STYLE_URL (đọc lúc chạy, src/lib/runtimeConfig.ts) nếu có; chưa có thì nền xám trơn, không gọi dịch vụ bản đồ bên ngoài.
// CẦN CHỐT: BASEMAP — nguồn bản đồ nền (tự host hay dịch vụ của Sở).
const BASE_STYLE: StyleSpecification = {
  version: 8,
  sources: {},
  layers: [{ id: "background", type: "background", paint: { "background-color": "#e9ecef" } }],
};

const LAYER_PAINT: Readonly<Record<string, { type: "line" | "fill" | "circle"; paint: Record<string, unknown> }>> = {
  "admin-units": { type: "line", paint: { "line-color": "#1f4e79", "line-width": 1.2, "line-dasharray": [3, 2] } },
  listings: { type: "circle", paint: { "circle-color": "#1f4e79", "circle-radius": 5, "circle-stroke-color": "#ffffff", "circle-stroke-width": 1.5 } },
  parcels: {
    type: "fill",
    paint: {
      "fill-color": [
        "match",
        ["get", "land_type_code"],
        "ODT", "#d97706",
        "ONT", "#f59e0b",
        "TMD", "#dc2626",
        "SKC", "#b45309",
        "LUA", "#eab308",
        "CLN", "#16a34a",
        "NNP", "#65a30d",
        "#64748b",
      ],
      "fill-opacity": 0.35,
      "fill-outline-color": "#164e63",
    },
  },
  planning: { type: "fill", paint: { "fill-color": "#b54708", "fill-opacity": 0.15 } },
  "price-zones": { type: "fill", paint: { "fill-color": "#0f766e", "fill-opacity": 0.12 } },
};

const COTO_WMS_TILES = "/geoserver/coto/wms?service=WMS&version=1.1.1&request=GetMap&layers=coto:CoTo1&styles=&format=image/png&transparent=true&srs=EPSG:3857&width=256&height=256&bbox={bbox-epsg-3857}";
const COTO_WMS_BOUNDS: [number, number, number, number] = [107.706, 20.943, 108.025, 21.251];

function addTileLayers(map: MlMap, tiles: TileConfig): void {
  // Lớp raster WMS Cô Tô: URL tuyệt đối cùng nguồn (nginx proxy /geoserver/), CSP img-src/connect-src 'self' cho phép.
  // Không dùng new URL() vì nó mã hoá {bbox-epsg-3857} thành %7B…%7D làm MapLibre không thay mẫu được.
  const origin = typeof window !== "undefined" ? window.location.origin : "";
  map.addSource("src-htsdd", {
    type: "raster",
    tiles: [`${origin}${COTO_WMS_TILES}`],
    tileSize: 256,
    bounds: COTO_WMS_BOUNDS,
    minzoom: 10,
    maxzoom: 19,
  });
  map.addLayer({
    id: "ly-htsdd",
    type: "raster",
    source: "src-htsdd",
    paint: { "raster-opacity": 0.75 },
    layout: { visibility: "visible" },
  });
  for (const def of MAP_LAYERS) {
    if (def.raster) continue;
    const paint = LAYER_PAINT[def.key];
    if (!def.sourceLayer || !paint) continue;
    map.addSource(`src-${def.key}`, {
      type: "vector",
      tiles: [tiles.urlFor(def.key)],
      minzoom: def.minzoom ?? 8,
      maxzoom: 18,
    });
    map.addLayer({
      id: `ly-${def.key}`,
      type: paint.type,
      source: `src-${def.key}`,
      "source-layer": def.sourceLayer,
      paint: paint.paint,
      layout: { visibility: def.defaultOn ? "visible" : "none" },
    } as Parameters<MlMap["addLayer"]>[0]);
  }
}

function emitBounds(map: MlMap, cb: Props["onBoundsChange"]): void {
  const b = map.getBounds();
  cb({ west: b.getWest(), south: b.getSouth(), east: b.getEast(), north: b.getNorth() }, map.getZoom());
}

/**
 * Khung bản đồ MapLibre GL (8.5 UI-06). Nạp động để không vào gói trang khác; không có WebGL
 * thì hiện khung xám kèm lời nhắn, danh sách thay thế bên dưới vẫn dùng được (docs/07 C-03).
 */
export function MapCanvas({ tiles, layers, pins, focus, onBoundsChange, onPinSelect }: Props) {
  const box = useRef<HTMLDivElement>(null);
  const mapRef = useRef<MlMap | null>(null);
  const markers = useRef<Marker[]>([]);
  const boundsCb = useRef(onBoundsChange);
  const pinCb = useRef(onPinSelect);
  const [status, setStatus] = useState<Status>("loading");
  boundsCb.current = onBoundsChange;
  pinCb.current = onPinSelect;

  useEffect(() => {
    let cancelled = false;
    let map: MlMap | null = null;
    (async () => {
      try {
        const ml = await import("maplibre-gl");
        if (cancelled || !box.current) return;
        const styleUrl = getRuntimeConfig().mapStyleUrl;
        map = new ml.Map({
          container: box.current,
          style: styleUrl || BASE_STYLE,
          center: initialView().center,
          zoom: initialView().zoom,
          attributionControl: false,
        });
        map.addControl(new ml.NavigationControl({ showCompass: false }), "top-right");
        map.on("load", () => {
          if (!map) return;
          addTileLayers(map, tiles);
          mapRef.current = map;
          setStatus("ready");
          emitBounds(map, boundsCb.current);
        });
        map.on("moveend", () => map && emitBounds(map, boundsCb.current));
        map.on("error", () => undefined); // tile lỗi không làm hỏng trang
      } catch {
        if (!cancelled) setStatus("failed");
      }
    })();
    return () => {
      cancelled = true;
      markers.current.forEach((m) => m.remove());
      markers.current = [];
      map?.remove();
      mapRef.current = null;
    };
  }, [tiles]);

  useEffect(() => {
    const map = mapRef.current;
    if (!map || status !== "ready") return;
    for (const def of MAP_LAYERS) {
      if (map.getLayer(`ly-${def.key}`)) map.setLayoutProperty(`ly-${def.key}`, "visibility", layers.has(def.key) ? "visible" : "none");
    }
  }, [layers, status]);

  useEffect(() => {
    const map = mapRef.current;
    if (!map || status !== "ready") return;
    let cancelled = false;
    (async () => {
      const ml = await import("maplibre-gl");
      if (cancelled) return;
      markers.current.forEach((m) => m.remove());
      markers.current = pins.map((pin) => {
        const el = document.createElement("button");
        el.type = "button";
        el.className = `${pin.count > 1 ? "mp-pin mp-pin--cluster" : "mp-pin"} mp-pin--${pin.tone}`;
        el.textContent = pin.count > 1 ? String(pin.count) : formatPriceShort(pin.priceMin);
        el.setAttribute(
          "aria-label",
          pin.count > 1 ? `${pin.count} thửa đất: ${pin.statusText}` : `Thửa đất giá ${formatPriceShort(pin.priceMin)}, ${pin.statusText}`,
        );
        el.addEventListener("click", () => pinCb.current(pin));
        return new ml.Marker({ element: el }).setLngLat([pin.lon, pin.lat]).addTo(map);
      });
    })();
    return () => {
      cancelled = true;
    };
  }, [pins, status]);

  useEffect(() => {
    const map = mapRef.current;
    if (!map || status !== "ready" || !focus) return;
    map.flyTo({ center: [focus.lon, focus.lat], zoom: focus.zoom });
  }, [focus, status]);

  return (
    <div className="mp-canvas">
      <div ref={box} className="mp-canvas__map" aria-label={withLocality("Bản đồ đất đai")} role="region" />
      {status === "loading" ? <div className="mp-canvas__msg">Đang tải bản đồ…</div> : null}
      {status === "failed" ? (
        <div className="mp-canvas__msg" role="status">
          Trình duyệt không hiển thị được bản đồ. Dùng danh sách thửa đất bên dưới để tra cứu.
        </div>
      ) : null}
    </div>
  );
}
