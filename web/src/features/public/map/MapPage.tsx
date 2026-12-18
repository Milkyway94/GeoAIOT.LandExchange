"use client";

import { Bookmark, Search as SearchIcon, X } from "lucide-react";
import { useEffect, useMemo, useRef, useState } from "react";
import { formatArea, formatInt } from "@/lib/format";
import { localityText } from "@/lib/locality";
import { CotoMap, type CotoMapFocus } from "./CotoMap";
import "./map-gis.css";
import {
  NO_PARCEL_FILTERS,
  colorOf,
  filterParcels,
  loadCotoParcels,
  parcelFacets,
  type CotoParcel,
  type ParcelFilters,
} from "./cotoParcels";

const PAGE_SIZE = 4;

const SIZE_OPTIONS: readonly { value: ParcelFilters["size"]; label: string }[] = [
  { value: "", label: "Tất cả diện tích" },
  { value: "duoi-100", label: "Dưới 100 m²" },
  { value: "100-500", label: "100 – 500 m²" },
  { value: "tren-500", label: "Trên 500 m²" },
];

const SORT_OPTIONS: readonly { value: ParcelFilters["sort"]; label: string }[] = [
  { value: "", label: "Mặc định" },
  { value: "area-asc", label: "Nhỏ đến lớn" },
  { value: "area-desc", label: "Lớn đến nhỏ" },
];

interface ApiDetail {
  address_text?: string | null;
  land_type?: { name?: string | null };
  area_m2?: number | null;
}

interface SelectedInfo {
  parcel: CotoParcel;
  detail: ApiDetail | null;
  saved: boolean;
}

/** C-03 Bản đồ đất đai — phong cách trang GIS Cô Tô (CoTo-GIS.html). */
export function MapPage() {
  const t = localityText();
  const [parcels, setParcels] = useState<CotoParcel[] | null>(null);
  const [loadError, setLoadError] = useState(false);
  const [filters, setFilters] = useState<ParcelFilters>(NO_PARCEL_FILTERS);
  const [page, setPage] = useState(0);
  const [selected, setSelected] = useState<SelectedInfo | null>(null);
  const [focus, setFocus] = useState<CotoMapFocus | null>(null);
  const [mapStatus, setMapStatus] = useState<"loading" | "ready" | "failed">("loading");
  const [saved, setSaved] = useState<ReadonlySet<number>>(() => new Set());
  const [reloadKey, setReloadKey] = useState(0);
  const reqRef = useRef(0);
  const focusSeq = useRef(0);

  useEffect(() => {
    let alive = true;
    setLoadError(false);
    setParcels(null);
    loadCotoParcels()
      .then((rows) => {
        if (alive) setParcels(rows);
      })
      .catch(() => {
        if (alive) setLoadError(true);
      });
    return () => {
      alive = false;
    };
  }, [reloadKey]);

  const facets = useMemo(() => (parcels ? parcelFacets(parcels) : { sheets: [], types: [] }), [parcels]);
  const filtered = useMemo(() => (parcels ? filterParcels(parcels, filters) : []), [parcels, filters]);
  const totalPages = Math.max(1, Math.ceil(filtered.length / PAGE_SIZE));
  const safePage = Math.min(page, totalPages - 1);
  const pageItems = filtered.slice(safePage * PAGE_SIZE, safePage * PAGE_SIZE + PAGE_SIZE);

  function updateFilter(patch: Partial<ParcelFilters>): void {
    setFilters((prev) => ({ ...prev, ...patch }));
    setPage(0);
  }

  function resetFilters(): void {
    setFilters(NO_PARCEL_FILTERS);
    setPage(0);
  }

  function selectParcel(parcel: CotoParcel, zoom: boolean): void {
    const reqId = ++reqRef.current;
    setSelected({ parcel, detail: null, saved: saved.has(parcel.id) });
    if (zoom) {
      focusSeq.current += 1;
      setFocus({ id: parcel.id, seq: focusSeq.current });
    }
    fetch(`/api/v1/parcels/${encodeURIComponent(parcel.parcelCode)}`)
      .then((r) => (r.ok ? r.json() : null))
      .then((body: { data?: ApiDetail } | null) => {
        if (reqId !== reqRef.current) return;
        setSelected((prev) => (prev && prev.parcel.id === parcel.id ? { ...prev, detail: body?.data ?? null } : prev));
      })
      .catch(() => undefined);
  }

  function handleMapSelect(id: number | null): void {
    if (id === null || !parcels) {
      reqRef.current += 1;
      setSelected(null);
      return;
    }
    const parcel = parcels.find((p) => p.id === id);
    if (!parcel) return;
    const idx = filtered.findIndex((p) => p.id === id);
    if (idx >= 0) setPage(Math.floor(idx / PAGE_SIZE));
    selectParcel(parcel, false);
  }

  function closeInfo(): void {
    reqRef.current += 1;
    setSelected(null);
  }

  function toggleSaved(id: number): void {
    setSaved((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
    setSelected((prev) => (prev && prev.parcel.id === id ? { ...prev, saved: !prev.saved } : prev));
  }

  function zoomSelected(): void {
    if (!selected) return;
    focusSeq.current += 1;
    setFocus({ id: selected.parcel.id, seq: focusSeq.current });
  }

  const p = selected?.parcel ?? null;
  const detail = selected?.detail ?? null;
  const mapReadyForImage = parcels !== null && mapStatus === "ready";

  return (
    <div className="mp2">
      <div className="mp2-main">
        <aside className="mp2-aside">
          <div className="mp2-eyebrow">{t.localityUpper || "CÔ TÔ"}</div>
          <h1 className="mp2-title">Bản đồ đất đai</h1>
          <label className="mp2-search">
            <SearchIcon size={18} aria-hidden="true" />
            <span className="sr-only">Tìm thửa đất</span>
            <input
              type="search"
              value={filters.q}
              onChange={(e) => updateFilter({ q: e.target.value })}
              placeholder="Số thửa, mã thửa, tờ/thửa hoặc địa chỉ"
              autoComplete="off"
              maxLength={200}
            />
          </label>
          <div className="mp2-filters">
            <select aria-label="Tờ bản đồ" value={filters.sheet} onChange={(e) => updateFilter({ sheet: e.target.value })}>
              <option value="">Tất cả tờ</option>
              {facets.sheets.map((s) => (
                <option key={s} value={s}>
                  Tờ {s}
                </option>
              ))}
            </select>
            <select aria-label="Loại đất" value={filters.type} onChange={(e) => updateFilter({ type: e.target.value })}>
              <option value="">Loại đất</option>
              {facets.types.map((c) => (
                <option key={c} value={c}>
                  {c}
                </option>
              ))}
            </select>
            <select
              aria-label="Diện tích"
              value={filters.size}
              onChange={(e) => updateFilter({ size: e.target.value as ParcelFilters["size"] })}
            >
              {SIZE_OPTIONS.map((o) => (
                <option key={o.value} value={o.value}>
                  {o.label}
                </option>
              ))}
            </select>
          </div>
          <div className="mp2-bar">
            <b aria-live="polite">
              {formatInt(filtered.length)} {filters.q || filters.sheet || filters.type || filters.size ? "thửa khớp" : "thửa"}
            </b>
            <button type="button" className="mp2-reset" onClick={resetFilters}>
              Đặt lại
            </button>
            <select
              aria-label="Sắp xếp"
              value={filters.sort}
              onChange={(e) => updateFilter({ sort: e.target.value as ParcelFilters["sort"] })}
            >
              {SORT_OPTIONS.map((o) => (
                <option key={o.value} value={o.value}>
                  {o.label}
                </option>
              ))}
            </select>
          </div>

          {loadError ? (
            <div className="mp2-state" role="alert">
              <b>Không tải được dữ liệu thửa đất Cô Tô.</b>
              <span>Vui lòng thử lại sau.</span>
              <button type="button" className="mp2-btn" onClick={() => setReloadKey((k) => k + 1)}>
                Thử lại
              </button>
            </div>
          ) : parcels === null ? (
            <div className="mp2-state" role="status">
              Đang tải dữ liệu 7.967 thửa đất Cô Tô…
            </div>
          ) : filtered.length === 0 ? (
            <div className="mp2-state">
              <b>Không có thửa đất khớp bộ lọc.</b>
              <span>Xoá từ khoá hoặc đặt lại bộ lọc để xem tiếp.</span>
              <button type="button" className="mp2-btn" onClick={resetFilters}>
                Đặt lại bộ lọc
              </button>
            </div>
          ) : (
            <>
              <ul className="mp2-results" aria-label="Danh sách thửa đất">
                {pageItems.map((item) => (
                  <li key={item.id}>
                    <button
                      type="button"
                      className={p?.id === item.id ? "mp2-result on" : "mp2-result"}
                      aria-pressed={p?.id === item.id}
                      onClick={() => selectParcel(item, true)}
                    >
                      <span className="mp2-tag" style={{ background: colorOf(item.rawType) }}>
                        {item.rawType}
                      </span>
                      <span className="mp2-result__main">
                        <b>
                          Tờ {item.sheet} · Thửa {item.no}
                        </b>
                        <span className="tn">{formatArea(item.area)}</span>
                        {item.address ? <small>{item.address}</small> : null}
                      </span>
                      <Bookmark
                        size={18}
                        aria-hidden="true"
                        className={saved.has(item.id) ? "mp2-book is-on" : "mp2-book"}
                      />
                    </button>
                  </li>
                ))}
              </ul>
              <div className="mp2-pager">
                <button type="button" onClick={() => setPage(Math.max(0, safePage - 1))} disabled={safePage === 0} aria-label="Trang trước">
                  ‹
                </button>
                <span className="tn" aria-live="polite">
                  {safePage + 1} / {formatInt(totalPages)}
                </span>
                <button
                  type="button"
                  onClick={() => setPage(Math.min(totalPages - 1, safePage + 1))}
                  disabled={safePage >= totalPages - 1}
                  aria-label="Trang sau"
                >
                  ›
                </button>
              </div>
            </>
          )}
          <div className="mp2-legend">
            Dữ liệu địa chính Cô Tô · {parcels ? formatInt(parcels.length) : "7.967"} thửa · cập nhật thuộc tính pháp lý từ TTC
          </div>
        </aside>

        <div className="mp2-mapwrap" id="coto-map-focus-anchor">
          {/* Ảnh bản đồ tĩnh cùng dữ liệu hiện trong lúc tải hoặc khi không dựng được WebGL. */}
          {/* eslint-disable-next-line @next/next/no-img-element -- ảnh tĩnh nội bộ, không cần bộ tối ưu ảnh */}
          <img
            className={`mp2-poster${mapReadyForImage ? " is-hidden" : ""}`}
            src="/images/trang-chu-ban-do-co-to.png"
            alt=""
            aria-hidden="true"
          />
          {parcels ? (
            <CotoMap
              parcels={parcels}
              selectedId={p?.id ?? null}
              onSelect={handleMapSelect}
              focus={focus}
              onStatus={setMapStatus}
              ariaLabel="Bản đồ thửa đất Cô Tô"
              className="mp2-map"
              showHome
              showFullscreen
            />
          ) : null}
          <div className="mp2-mapchip">
            <span className="mp2-dot" aria-hidden="true" />
            Bản đồ thửa đất {t.locality || "Cô Tô"}
          </div>
          {mapStatus === "failed" ? (
            <div className="mp2-mapfallback" role="status">
              Trình duyệt không hiển thị được bản đồ tương tác; danh sách bên trái vẫn dùng được.
            </div>
          ) : null}
          {p ? (
            <section className="mp2-info" aria-label="Thông tin thửa đang chọn" aria-live="polite">
              <button type="button" className="mp2-info__close" onClick={closeInfo} aria-label="Đóng thông tin thửa">
                <X size={16} aria-hidden="true" />
              </button>
              <div className="mp2-info__eyebrow">THÔNG TIN THỬA ĐẤT</div>
              <h2 className="mp2-info__title">
                Tờ {p.sheet} · Thửa {p.no}
              </h2>
              <div className="mp2-info__row">
                <span className="mp2-tag" style={{ background: colorOf(p.rawType) }}>
                  {p.rawType}
                </span>
                <span className="tn mp2-info__area">{formatArea(p.area ?? detail?.area_m2)}</span>
              </div>
              <dl className="mp2-info__facts">
                <div>
                  <dt>Mã thửa</dt>
                  <dd>{p.mapNo || "—"}</dd>
                </div>
                <div>
                  <dt>TT đăng ký</dt>
                  <dd>{p.ttdk || "—"}</dd>
                </div>
                <div>
                  <dt>Mã thửa hồ sơ</dt>
                  <dd className="mono">{p.parcelCode}</dd>
                </div>
                {detail?.land_type?.name ? (
                  <div>
                    <dt>Loại đất theo danh mục</dt>
                    <dd>{detail.land_type.name}</dd>
                  </div>
                ) : null}
                <div className="mp2-info__wide">
                  <dt>Địa chỉ</dt>
                  <dd>{detail?.address_text || p.address || "—"}</dd>
                </div>
              </dl>
              <div className="mp2-info__actions">
                <button type="button" className="mp2-btn mp2-btn--hot" onClick={zoomSelected}>
                  Phóng tới thửa
                </button>
                <button
                  type="button"
                  className={saved.has(p.id) ? "mp2-btn mp2-btn--saved" : "mp2-btn"}
                  onClick={() => toggleSaved(p.id)}
                  aria-pressed={saved.has(p.id)}
                >
                  <Bookmark size={14} aria-hidden="true" /> {saved.has(p.id) ? "Đã lưu" : "Lưu thửa"}
                </button>
              </div>
            </section>
          ) : (
            <div className="mp2-maphelp">
              Bấm vào một thửa trên bản đồ hoặc chọn kết quả bên trái để xem thông tin. Kéo để di chuyển, cuộn hoặc nút + / − để thu phóng.
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
