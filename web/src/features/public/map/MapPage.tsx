"use client";

import "maplibre-gl/dist/maplibre-gl.css";
import { keepPreviousData, useQuery, useQueryClient, type UseQueryResult } from "@tanstack/react-query";
import { Bookmark, Search as SearchIcon } from "lucide-react";
import Link from "next/link";
import { useMemo, useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, ButtonLink, SelectField, listingStatusView } from "@/design";
import { getRuntimeConfig } from "@/lib/runtimeConfig";
import { formatArea, formatInt, formatPriceShort, unitName } from "@/lib/format";
import { landTypeLabel, useLandTypes } from "../catalog/catalogs";
import { useListingHeading, type ListingSummary } from "../listing/ListingCard";
import { listingHref } from "../listing/listingView";
import { MapCanvas, type MapFocus, type PricePin } from "./MapCanvas";
import {
  AREA_BANDS,
  initialBounds,
  initialView,
  MAP_LAYERS,
  PRICE_BANDS,
  boundsAround,
  pinTone,
  samePoint,
  tileConfig,
  toBboxParam,
  type Bounds,
  type LayerKey,
} from "./mapConfig";


function geocodeOnce(q: string) {
  return unwrap(api.landParcel.GET("/map/geocode", { params: { query: { q, limit: GEOCODE_LIMIT } } }));
}
const LIST_SIZE = 20;

interface Filters {
  q: string;
  landType: string;
  price: string;
  area: string;
}

const NO_FILTERS: Filters = { q: "", landType: "", price: "", area: "" };
const GEOCODE_MIN = 2;
const GEOCODE_LIMIT = 5;

const STATUS_TEXT: Readonly<Record<string, string>> = {
  published: "đã xác thực pháp lý",
  deposited: "đã đặt cọc",
  completed: "đã hoàn tất",
  pending_verification: "đang chờ xác thực",
  restricted: "bị hạn chế quyền",
  delisted: "đã gỡ tin",
  expired: "hết hạn",
};

/** Mô tả trạng thái của ghim hoặc cụm cho trình đọc màn hình, từ status hoặc status_counts. */
function statusText(status: string | null | undefined, counts: Readonly<Record<string, number>> | undefined): string {
  if (status) return STATUS_TEXT[status] ?? status;
  const parts = Object.entries(counts ?? {})
    .filter(([, n]) => n > 0)
    .map(([s, n]) => `${n} ${STATUS_TEXT[s] ?? s}`);
  return parts.length > 0 ? parts.join(", ") : "chưa rõ trạng thái";
}

function landTypeParam(code: string): { land_type_code?: string[] } {
  return code ? { land_type_code: [code] } : {};
}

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
  const listingHeading = useListingHeading();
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
        <ButtonLink href={listingHref(l.id, "ban-do")} size="sm">
          Xem chi tiết thửa đất
        </ButtonLink>
        <ButtonLink href={listingHref(l.id, "ban-do")} variant="secondary" size="sm" icon={<Bookmark size={14} aria-hidden="true" />}>
          Lưu tin
        </ButtonLink>
      </div>
    </section>
  );
}

interface GeoTarget {
  point: { lon?: number; lat?: number };
  zoom: number;
  bbox?: string | null;
}

type GeocodeQuery = UseQueryResult<Awaited<ReturnType<typeof geocodeOnce>>>;

interface GeocodeResultsProps {
  query: GeocodeQuery;
  q: string;
  onPick: (g: GeoTarget) => void;
}

/** Ứng viên địa chỉ, mã thửa trả về từ GET /map/geocode; chọn một ứng viên để bay tới. */
function GeocodeResults({ query, q, onPick }: GeocodeResultsProps) {
  if (q.length < GEOCODE_MIN) return null;
  if (query.isPending) return <p className="mp-panel__note">Đang tìm “{q}”…</p>;
  if (query.isError) return <p className="mp-panel__note" role="alert">Không tra được địa chỉ. {errorMessage(query.error)}</p>;
  const rows = query.data.data ?? [];
  if (rows.length === 0) {
    return (
      <p className="mp-panel__note" role="status">
        Không tìm thấy địa chỉ hoặc thửa đất khớp “{q}”.
      </p>
    );
  }
  return (
    <ul className="mp-geo" aria-label="Kết quả tìm địa chỉ">
      {rows.map((g) => (
        <li key={`${g.kind}-${g.label}`}>
          <button type="button" className="mp-geo__btn" onClick={() => onPick(g)}>
            {g.label}
            {g.admin_unit && g.kind !== "admin_unit" ? <span className="mp-geo__sub"> · {unitName(g.admin_unit)}</span> : null}
          </button>
        </li>
      ))}
    </ul>
  );
}

/** C-03 Bản đồ đất đai — MapSearch.dc.html. */
export function MapPage() {
  const listingHeading = useListingHeading();
  // TILE_URL đọc lúc chạy (T4.20); giữ một đối tượng cố định suốt vòng đời trang vì MapCanvas dựng lại bản đồ khi đổi.
  const [tiles] = useState(() => tileConfig(getRuntimeConfig().tileUrl));
  const [bounds, setBounds] = useState<Bounds>(initialBounds);
  const [zoom, setZoom] = useState<number>(() => initialView().zoom);
  const [draft, setDraft] = useState<Filters>(NO_FILTERS);
  const [applied, setApplied] = useState<Filters>(NO_FILTERS);
  const [layers, setLayers] = useState<ReadonlySet<LayerKey>>(() => new Set(MAP_LAYERS.filter((l) => l.defaultOn).map((l) => l.key)));
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [focus, setFocus] = useState<MapFocus | null>(null);
  const landTypes = useLandTypes();
  const bbox = toBboxParam(bounds);
  const zoomInt = Math.round(zoom);

  const clusters = useQuery({
    queryKey: ["map", "clusters", bbox, zoomInt, applied.price, applied.landType],
    queryFn: () =>
      unwrap(
        api.landParcel.GET("/map/clusters", {
          params: {
            query: { bbox, zoom: zoomInt, ...landTypeParam(applied.landType), ...range(PRICE_BANDS, applied.price, "price_min", "price_max") },
          },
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
              ...landTypeParam(applied.landType),
              ...range(PRICE_BANDS, applied.price, "price_min", "price_max"),
              ...range(AREA_BANDS, applied.area, "area_min", "area_max"),
            },
          },
        }),
      ),
    placeholderData: keepPreviousData,
  });

  // Tìm theo địa chỉ hoặc mã thửa (GET /map/geocode trả mảng ứng viên; mảng rỗng là không thấy).
  const queryClient = useQueryClient();
  const geocode = useQuery({
    queryKey: ["map", "geocode", applied.q],
    queryFn: () => geocodeOnce(applied.q),
    enabled: applied.q.length >= GEOCODE_MIN,
    retry: false,
  });

  function goTo(g: GeoTarget): void {
    const { lon, lat } = g.point;
    if (lon === undefined || lat === undefined) return;
    setFocus((f) => ({ lon, lat, zoom: g.zoom, seq: (f?.seq ?? 0) + 1 }));
    // Đặt luôn khung nhìn để danh sách thay thế theo kịp cả khi trình duyệt không vẽ được bản đồ.
    setBounds(boundsAround({ lon, lat }, g.zoom, g.bbox));
    setZoom(g.zoom);
  }

  const pins = useMemo<PricePin[]>(
    () =>
      (clusters.data?.data ?? [])
        .filter((c) => c.lon !== undefined && c.lat !== undefined)
        .map((c) => ({
          lon: c.lon as number,
          lat: c.lat as number,
          count: c.parcel_count ?? 1,
          priceMin: c.price_min_vnd ?? null,
          tone: pinTone(c.status, c.status_counts),
          statusText: statusText(c.status, c.status_counts),
        })),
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

  async function apply(e: FormEvent<HTMLFormElement>): Promise<void> {
    e.preventDefault();
    const q = draft.q.trim();
    setApplied({ ...draft, q });
    if (q.length < GEOCODE_MIN) return;
    try {
      // Cùng khoá với useQuery ở trên: một lần gọi, kết quả dùng chung cho danh sách ứng viên.
      const res = await queryClient.fetchQuery({ queryKey: ["map", "geocode", q], queryFn: () => geocodeOnce(q), retry: false });
      const first = res.data?.[0];
      if (first) goTo(first);
    } catch {
      // Lỗi tra địa chỉ hiển thị qua khối kết quả tìm; không làm hỏng bộ lọc.
    }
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
            placeholder="Tìm theo địa chỉ hoặc thửa"
            maxLength={200}
            autoComplete="off"
          />
        </div>
        <GeocodeResults query={geocode} q={applied.q} onPick={goTo} />
        <fieldset className="mp-panel__group">
          <legend className="sec">Lớp bản đồ</legend>
          {MAP_LAYERS.map((l) => (
            <label key={l.key} className="mp-check">
              <input type="checkbox" checked={layers.has(l.key)} onChange={() => toggleLayer(l.key)} disabled={l.sourceLayer === null && !l.raster} />
              <span>{l.label}</span>
              {l.unavailable ? <span className="mp-check__note">{l.unavailable}</span> : null}
            </label>
          ))}
          {tiles.isMock ? <p className="mp-panel__note">Nguồn lớp vector chưa cấu hình: đang dùng tile giả lập rỗng.</p> : null}
        </fieldset>
        <SelectField
          id="mp-type"
          label="Loại đất"
          value={draft.landType}
          onChange={(e) => setDraft({ ...draft, landType: e.target.value })}
          hint={landTypes.isError ? "Không tải được danh mục loại đất." : undefined}
          options={[{ value: "", label: "Tất cả loại đất" }, ...(landTypes.data?.data ?? []).map((t) => ({ value: t.code, label: landTypeLabel(t) }))]}
        />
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
          tiles={tiles}
          layers={layers}
          pins={pins}
          focus={focus}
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
                      <span className="mp-row__sub">{unitName(l.admin_unit)}</span>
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
