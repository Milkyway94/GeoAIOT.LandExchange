"use client";

import "maplibre-gl/dist/maplibre-gl.css";
import "./map-gis.css";
import { useEffect, useRef } from "react";
import type { Map as MlMap, MapMouseEvent, StyleSpecification } from "maplibre-gl";
import {
  COTO_BOUNDS,
  COTO_INITIAL_CENTER,
  COTO_INITIAL_ZOOM,
  PARCEL_COLORS,
  geometryBounds,
  toCollection,
  type CotoParcel,
} from "./cotoParcels";

export interface CotoMapFocus {
  id: number;
  seq: number;
}

export interface CotoMapProps {
  parcels: readonly CotoParcel[];
  selectedId: number | null;
  onSelect: (id: number | null) => void;
  focus?: CotoMapFocus | null;
  onStatus?: (status: "loading" | "ready" | "failed") => void;
  ariaLabel: string;
  className?: string;
  /** Nút toàn cảnh Cô Tô ở góc bản đồ. */
  showHome?: boolean;
  /** Nút toàn màn hình. */
  showFullscreen?: boolean;
}

function fillColorExpression(): unknown[] {
  const expr: unknown[] = ["match", ["get", "code"]];
  for (const [code, color] of Object.entries(PARCEL_COLORS)) expr.push(code, color);
  expr.push("#e7ddc9");
  return expr;
}

/** Bản đồ thửa đất Cô Tô dùng chung: vẽ GeoJSON 7.967 thửa, chọn thửa, tô sáng, phóng tới thửa. */
export function CotoMap({
  parcels,
  selectedId,
  onSelect,
  focus,
  onStatus,
  ariaLabel,
  className,
  showHome = true,
  showFullscreen = false,
}: CotoMapProps) {
  const wrapRef = useRef<HTMLDivElement>(null);
  const boxRef = useRef<HTMLDivElement>(null);
  const mapRef = useRef<MlMap | null>(null);
  const selectRef = useRef(onSelect);
  const statusRef = useRef(onStatus);
  selectRef.current = onSelect;
  statusRef.current = onStatus;
  const parcelsRef = useRef(parcels);
  parcelsRef.current = parcels;

  useEffect(() => {
    let cancelled = false;
    let map: MlMap | null = null;
    let observer: ResizeObserver | null = null;
    statusRef.current?.("loading");
    (async () => {
      try {
        const ml = await import("maplibre-gl");
        if (cancelled || !boxRef.current) return;
        const collection = toCollection(parcelsRef.current);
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
          center: COTO_INITIAL_CENTER,
          zoom: COTO_INITIAL_ZOOM,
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
          if (!cancelled) statusRef.current?.("ready");
        });
        map.on("error", () => undefined);
        map.on("mouseenter", "coto-parcels-fill", () => {
          map?.getCanvas().style.setProperty("cursor", "pointer");
        });
        map.on("mouseleave", "coto-parcels-fill", () => {
          map?.getCanvas().style.setProperty("cursor", "crosshair");
        });
        map.on("click", (e: MapMouseEvent) => {
          if (!map) return;
          const features = map.queryRenderedFeatures(e.point, { layers: ["coto-parcels-fill"] });
          const feature = features[0];
          const id = feature && typeof feature.id === "number" ? feature.id : null;
          selectRef.current(id);
        });
        mapRef.current = map;
        observer = new ResizeObserver(() => map?.resize());
        observer.observe(boxRef.current);
      } catch {
        if (!cancelled) statusRef.current?.("failed");
      }
    })();
    return () => {
      cancelled = true;
      observer?.disconnect();
      mapRef.current = null;
      map?.remove();
    };
  }, []);

  // Đồng bộ tô sáng thửa đang chọn.
  useEffect(() => {
    const map = mapRef.current;
    if (!map) return;
    const source = map.getSource("coto-selected") as { setData?: (data: unknown) => void } | undefined;
    const parcel = selectedId === null ? null : parcelsRef.current.find((p) => p.id === selectedId);
    source?.setData?.(
      parcel
        ? { type: "FeatureCollection", features: [{ type: "Feature", geometry: parcel.geometry, properties: {} }] }
        : { type: "FeatureCollection", features: [] },
    );
  }, [selectedId, parcels]);

  // Phóng tới thửa khi danh sách yêu cầu.
  useEffect(() => {
    const map = mapRef.current;
    if (!map || !focus) return;
    const parcel = parcelsRef.current.find((p) => p.id === focus.id);
    const bounds = parcel ? geometryBounds(parcel.geometry) : null;
    if (bounds) map.fitBounds(bounds, { padding: 60, maxZoom: 17, duration: 500 });
  }, [focus, parcels]);

  function resetView(): void {
    mapRef.current?.fitBounds(COTO_BOUNDS, { padding: 16, duration: 500 });
  }

  function toggleFullscreen(): void {
    const el = wrapRef.current;
    if (!el) return;
    if (document.fullscreenElement) void document.exitFullscreen();
    else void el.requestFullscreen?.();
  }

  return (
    <div ref={wrapRef} className={`coto-map${className ? ` ${className}` : ""}`} role="region" aria-label={ariaLabel}>
      <div ref={boxRef} className="coto-map__canvas" />
      {showHome ? (
        <button type="button" className="coto-map__home" onClick={resetView} aria-label="Về toàn cảnh Cô Tô" title="Toàn cảnh">
          ⌂
        </button>
      ) : null}
      {showFullscreen ? (
        <button
          type="button"
          className="coto-map__full"
          onClick={toggleFullscreen}
          aria-label="Bật/tắt toàn màn hình bản đồ"
          title="Toàn màn hình"
        >
          ⛶
        </button>
      ) : null}
    </div>
  );
}
