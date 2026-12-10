"use client";

import "maplibre-gl/dist/maplibre-gl.css";
import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Bookmark, Search as SearchIcon } from "lucide-react";
import Link from "next/link";
import { useMemo, useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, ButtonLink, SelectField, listingStatusView } from "@/design";
import { formatArea, formatInt, formatPriceShort } from "@/lib/format";
import { listingHeading, type ListingSummary } from "../listing/ListingCard";
import { MapCanvas, type PricePin } from "./MapCanvas";
import {
  AREA_BANDS,
  INITIAL_BOUNDS,
  INITIAL_VIEW,
  MAP_LAYERS,
  PRICE_BANDS,
  samePoint,
  tileConfig,
  toBboxParam,
  type Bounds,
  type LayerKey,
} from "./mapConfig";

const TILES = tileConfig(process.env.NEXT_PUBLIC_TILE_URL);
const LIST_SIZE = 20;

interface Filters {
  q: string;
  price: string;
  area: string;
}

const NO_FILTERS: Filters = { q: "", price: "", area: "" };

function range(bands: typeof PRICE_BANDS, value: string, minKey: string, maxKey: string): Record<string, number> {
  const b = bands.find((x) => x.value === value);
  return {
    ...(b?.min !== undefined ? { [minKey]: b.min } : {}),
    ...(b?.max !== undefined ? { [maxKey]: b.max } : {}),
  };
}

function Legend() {
  return (
    <ul className="mp-legend" aria-label="Chú giải">
      <li>
        <i className="mp-legend__dot mp-legend__dot--ok" /> Đã xác thực pháp lý
      </li>
      <li>
        <i className="mp-legend__dot mp-legend__dot--w" /> Đang chờ xác thực
      </li>
      <li>
        <i className="mp-legend__dot mp-legend__dot--e" /> Bị hạn chế quyền
      </li>
      <li>
        <i className="mp-legend__dot mp-legend__dot--plan" /> Vùng quy hoạch
      </li>
    </ul>
  );
}

function Selected({ listing: l }: { listing: ListingSummary }) {
  const st = listingStatusView(l.status);
  return (
    <section className="cd mp-selected" aria-labelledby="mp-sel-title" aria-live="polite">
      <p className="sec">Thửa đất đang chọn</p>
      <h2 id="mp-sel-title" className="mp-selected__title">
        {listingHeading(l)}
      </h2>
      <Badge tone={st.tone}>{st.label}</Badge>
      {l.address_display ? <p className="mp-selected__addr">{l.address_display}</p> : null}
      <dl className="ld-kv-rows">
        <div>
          <dt>Giá rao</dt>
          <dd className="tn">{formatPriceShort(l.price_vnd)}</dd>
        </div>
        <div>
          <dt>Diện tích</dt>
          <dd className="tn">{formatArea(l.area_m2)}</dd>
        </div>
        <div>
          <dt>Số tờ, số thửa</dt>
          <dd className="tn">
            {l.map_sheet_no ?? "—"} / {l.parcel_no ?? "—"}
          </dd>
        </div>
        <div>
          <dt>Loại đất</dt>
          <dd>{l.land_type?.name ?? "—"}</dd>
        </div>
        <div>
          <dt>Điều 55</dt>
          <dd className="tn">Đạt {l.article55_passed_count ?? 0}/4 khoản</dd>
        </div>
      </dl>
      <div className="mp-selected__actions">
        <ButtonLink href={`/tin/${l.id}`} size="sm">
          Xem chi tiết thửa đất
        </ButtonLink>
        <ButtonLink href={`/tin/${l.id}`} variant="secondary" size="sm" icon={<Bookmark size={14} aria-hidden="true" />}>
          Lưu tin
        </ButtonLink>
      </div>
    </section>
  );
}

/** C-03 Bản đồ đất đai — MapSearch.dc.html. */
export function MapPage() {
  const [bounds, setBounds] = useState<Bounds>(INITIAL_BOUNDS);
  const [zoom, setZoom] = useState<number>(INITIAL_VIEW.zoom);
  const [draft, setDraft] = useState<Filters>(NO_FILTERS);
  const [applied, setApplied] = useState<Filters>(NO_FILTERS);
  const [layers, setLayers] = useState<ReadonlySet<LayerKey>>(() => new Set(MAP_LAYERS.filter((l) => l.defaultOn).map((l) => l.key)));
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const bbox = toBboxParam(bounds);
  const zoomInt = Math.round(zoom);

  const clusters = useQuery({
    queryKey: ["map", "clusters", bbox, zoomInt, applied.price],
    queryFn: () =>
      unwrap(
        api.landParcel.GET("/map/clusters", {
          params: { query: { bbox, zoom: zoomInt, ...range(PRICE_BANDS, applied.price, "price_min", "price_max") } },
        }),
      ),
    placeholderData: keepPreviousData,
  });
  const listings = useQuery({
    queryKey: ["map", "listings", bbox, applied],
    queryFn: () =>
      unwrap(
        api.transaction.GET("/listings", {
          params: {
            query: {
              bbox,
              page_size: LIST_SIZE,
              ...(applied.q ? { q: applied.q } : {}),
              ...range(PRICE_BANDS, applied.price, "price_min", "price_max"),
              ...range(AREA_BANDS, applied.area, "area_min", "area_max"),
            },
          },
        }),
      ),
    placeholderData: keepPreviousData,
  });

  const pins = useMemo<PricePin[]>(
    () =>
      (clusters.data?.data ?? [])
        .filter((c) => c.lon !== undefined && c.lat !== undefined)
        .map((c) => ({ lon: c.lon as number, lat: c.lat as number, count: c.parcel_count ?? 1, priceMin: c.price_min_vnd ?? null })),
    [clusters.data],
  );
  const rows = listings.data?.data ?? [];
  const selected = rows.find((l) => l.id === selectedId) ?? null;

  function handlePin(pin: PricePin): void {
    const hit = rows.find((l) => samePoint(l.centroid, pin));
    if (hit) setSelectedId(hit.id);
  }

  function toggleLayer(key: LayerKey): void {
    setLayers((prev) => {
      const next = new Set(prev);
      if (next.has(key)) next.delete(key);
      else next.add(key);
      return next;
    });
  }

  function apply(e: FormEvent<HTMLFormElement>): void {
    e.preventDefault();
    setApplied({ ...draft, q: draft.q.trim() });
  }

  function reset(): void {
    setDraft(NO_FILTERS);
    setApplied(NO_FILTERS);
  }

  const inView = clusters.data?.meta?.total_in_viewport;
  return (
    <div className="mp">
      <h1 className="sr-only">Bản đồ đất đai</h1>
      <form className="cd mp-panel" onSubmit={apply} aria-label="Lớp bản đồ và bộ lọc">
        <label htmlFor="mp-q" className="sr-only">
          Tìm địa chỉ, số thửa
        </label>
        <div className="mp-panel__search">
          <SearchIcon size={15} aria-hidden="true" />
          <input
            id="mp-q"
            className="field__control"
            value={draft.q}
            onChange={(e) => setDraft({ ...draft, q: e.target.value })}
            placeholder="Tìm địa chỉ, số thửa..."
            maxLength={200}
            autoComplete="off"
          />
        </div>
        <fieldset className="mp-panel__group">
          <legend className="sec">Lớp bản đồ</legend>
          {MAP_LAYERS.map((l) => (
            <label key={l.key} className="mp-check">
              <input type="checkbox" checked={layers.has(l.key)} onChange={() => toggleLayer(l.key)} disabled={l.sourceLayer === null} />
              <span>{l.label}</span>
              {l.sourceLayer === null ? <span className="mp-check__note">chưa cấu hình nguồn lớp</span> : null}
            </label>
          ))}
          {TILES.isMock ? <p className="mp-panel__note">Nguồn lớp vector chưa cấu hình: đang dùng tile giả lập rỗng.</p> : null}
        </fieldset>
        <SelectField
          id="mp-price"
          label="Khoảng giá"
          value={draft.price}
          onChange={(e) => setDraft({ ...draft, price: e.target.value })}
          options={[{ value: "", label: "Tất cả mức giá" }, ...PRICE_BANDS]}
        />
        <SelectField
          id="mp-area"
          label="Diện tích"
          value={draft.area}
          onChange={(e) => setDraft({ ...draft, area: e.target.value })}
          options={[{ value: "", label: "Tất cả diện tích" }, ...AREA_BANDS]}
        />
        {/* CẦN CHỐT: docs/07 mục 2 bảng endpoint còn thiếu, mục 1 — danh mục loại đất công khai chưa có endpoint. */}
        <div className="mp-panel__actions">
          <Button type="submit" size="sm">
            Áp dụng bộ lọc
          </Button>
          <Button type="button" variant="secondary" size="sm" onClick={reset}>
            Đặt lại
          </Button>
        </div>
        <Legend />
      </form>

      <div className="mp-main">
        <div className="mp-main__bar">
          <span className="tn" aria-live="polite">
            {inView === undefined ? "Đang tính số thửa trong khung nhìn" : `${formatInt(inView)} thửa trong khung nhìn`}
          </span>
          <MockNote />
        </div>
        <MapCanvas
          tiles={TILES}
          layers={layers}
          pins={pins}
          onBoundsChange={(b, z) => {
            setBounds(b);
            setZoom(z);
          }}
          onPinSelect={handlePin}
        />
        <p className="mp-main__note">Bản đồ nền mang tính minh hoạ. Ranh giới thửa đất theo dữ liệu địa chính của VNPT iLIS.</p>

        <section className="mp-list" aria-labelledby="mp-list-title">
          <h2 id="mp-list-title" className="sec">
            Danh sách thửa đất trong khung nhìn
          </h2>
          <QueryBlock
            query={listings}
            blockName="Thửa đất trong khung nhìn"
            isEmpty={(d) => (d.data ?? []).length === 0}
            empty={{
              title: "Không có thửa đất nào trong khung nhìn",
              reason: "Kéo hoặc thu nhỏ bản đồ, hoặc nới bộ lọc khoảng giá và diện tích.",
            }}
          >
            {(d) => (
              <ul className="mp-list__rows">
                {(d.data ?? []).map((l) => (
                  <li key={l.id}>
                    <button
                      type="button"
                      className={l.id === selectedId ? "mp-row on" : "mp-row"}
                      aria-pressed={l.id === selectedId}
                      onClick={() => setSelectedId(l.id)}
                    >
                      <span className="mp-row__title">{listingHeading(l)}</span>
                      <span className="mp-row__sub">{l.admin_unit?.name ?? "—"}</span>
                      <span className="tn mp-row__price">{formatPriceShort(l.price_vnd)}</span>
                    </button>
                  </li>
                ))}
              </ul>
            )}
          </QueryBlock>
        </section>
      </div>

      <div className="mp-side">
        {selected ? (
          <Selected listing={selected} />
        ) : (
          <section className="cd mp-selected mp-selected--empty">
            <p className="sec">Thửa đất đang chọn</p>
            <p>Chọn một ghim giá trên bản đồ hoặc một dòng trong danh sách để xem thông tin thửa đất.</p>
            <Link href="/tra-cuu" className="h-more">
              Tra cứu theo bộ lọc →
            </Link>
          </section>
        )}
      </div>
    </div>
  );
}
