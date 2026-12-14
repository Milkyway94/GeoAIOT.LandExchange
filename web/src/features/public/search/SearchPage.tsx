"use client";

import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Filter, Search as SearchIcon } from "lucide-react";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Button, Pagination, SelectField, WipBlock } from "@/design";
import { useCoverage } from "@/features/home/HomeCoverage";
import { groupAdminUnits, landTypeLabel, useAdminUnits, useLandTypes } from "../catalog/catalogs";
import { formatInt, unitName } from "@/lib/format";
import { ListingCard } from "../listing/ListingCard";
import { ListingTable } from "./ListingTable";
import {
  AREA_RANGES,
  EMPTY_FILTERS,
  PRICE_RANGES,
  SORT_OPTIONS,
  STATUS_OPTIONS,
  activeFilterLabels,
  readSearchState,
  toListingsQuery,
  writeSearchState,
  type SearchState,
} from "./searchFilters";

type View = "list" | "table";

function DigitizedCount() {
  const q = useCoverage();
  const n = q.data?.data.totals.digitized_parcel_count;
  if (n === undefined || n === null) return null;
  return <span className="tn p-head__aside">{formatInt(n)} thửa đất đã số hoá</span>;
}

interface CatalogSelectProps {
  value: string;
  onChange: (v: string) => void;
}

/**
 * Phường, xã nhóm theo địa bàn trước sắp xếp (Search.dc.html), nguồn GET /admin-units.
 * Danh mục chưa tải được thì vẫn giữ lựa chọn "Tất cả" và ghi rõ, không viết cứng danh mục.
 */
function UnitSelect({ value, onChange }: CatalogSelectProps) {
  const units = useAdminUnits();
  const coverage = useCoverage();
  const names = Object.fromEntries(
    (coverage.data?.data.by_legacy_province ?? []).flatMap((r) =>
      r.legacy_province_code && r.legacy_province_name ? [[r.legacy_province_code, `${r.legacy_province_name}`]] : [],
    ),
  );
  const groups = groupAdminUnits(units.data?.data ?? [], names);
  const total = groups.reduce((n, g) => n + g.units.length, 0);
  return (
    <div className="field">
      <label htmlFor="s-unit" className="field__label">
        Phường, xã
      </label>
      <select
        id="s-unit"
        className="field__control"
        value={value}
        onChange={(e) => onChange(e.target.value)}
        aria-describedby={units.isError ? "s-unit-err" : undefined}
      >
        <option value="">{total > 0 ? `Tất cả ${total} phường, xã` : "Tất cả phường, xã"}</option>
        {groups.map((g) => (
          <optgroup key={g.key} label={g.label}>
            {g.units.map((u) => (
              <option key={u.code} value={u.code}>
                {unitName(u)}
              </option>
            ))}
          </optgroup>
        ))}
      </select>
      {units.isError ? (
        <p id="s-unit-err" className="field__hint">
          Không tải được danh mục phường, xã. Nhập tên phường, xã vào ô tra cứu phía trên.
        </p>
      ) : null}
    </div>
  );
}

/** Loại đất, nguồn GET /land-types. */
function LandTypeSelect({ value, onChange }: CatalogSelectProps) {
  const types = useLandTypes();
  return (
    <SelectField
      id="s-land-type"
      label="Loại đất"
      value={value}
      onChange={(e) => onChange(e.target.value)}
      hint={types.isError ? "Không tải được danh mục loại đất." : undefined}
      options={[{ value: "", label: "Tất cả loại đất" }, ...(types.data?.data ?? []).map((t) => ({ value: t.code, label: landTypeLabel(t) }))]}
    />
  );
}

/** C-02 Tra cứu tin rao bán — Search.dc.html. Bộ lọc giữ trong URL; lỗi không đặt lại bộ lọc (docs/07). */
export function SearchPage() {
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const state = readSearchState(new URLSearchParams(params.toString()));
  const [draftQ, setDraftQ] = useState(state.q);
  const [view, setView] = useState<View>("list");

  const query = useQuery({
    queryKey: ["listings", "search", state],
    queryFn: () => unwrap(api.transaction.GET("/listings", { params: { query: toListingsQuery(state) } })),
    placeholderData: keepPreviousData,
  });

  function update(next: Partial<SearchState>): void {
    const merged = { ...state, page: 1, ...next };
    const qs = writeSearchState(merged);
    router.replace(qs ? `${pathname}?${qs}` : pathname, { scroll: false });
  }

  function handleSubmit(e: FormEvent<HTMLFormElement>): void {
    e.preventDefault();
    update({ q: draftQ.trim() });
  }

  function clearFilters(): void {
    setDraftQ("");
    update({ ...EMPTY_FILTERS, q: "" });
  }

  const unitsQ = useAdminUnits();
  const typesQ = useLandTypes();
  const applied = activeFilterLabels(state, {
    unit: (c) => unitsQ.data?.data?.find((u) => u.code === c)?.name ?? undefined,
    landType: (c) => typesQ.data?.data?.find((t) => t.code === c)?.name,
  });
  const total = query.data?.meta?.total_items;

  return (
    <div className="p-wide">
      <div className="p-head p-head--row">
        <h1 className="c-page-title">Tra cứu bất động sản</h1>
        <DigitizedCount />
      </div>

      <form className="s-search" role="search" onSubmit={handleSubmit}>
        <label htmlFor="s-q" className="sr-only">
          Từ khoá tra cứu
        </label>
        <input
          id="s-q"
          className="field__control s-search__input"
          value={draftQ}
          onChange={(e) => setDraftQ(e.target.value)}
          placeholder="Tìm theo địa chỉ, số tờ bản đồ, số thửa, mã hồ sơ..."
          autoComplete="off"
          maxLength={200}
        />
        <Button type="submit" size="lg" icon={<SearchIcon size={16} aria-hidden="true" />}>
          Tìm kiếm
        </Button>
      </form>

      <div className="s-wip">
        <WipBlock
          icon={<SearchIcon size={16} />}
          title="Gợi ý tìm kiếm bằng AI"
          description="Diễn giải câu tra cứu viết bằng lời thường ngày thành bộ lọc phường xã, loại đất, khoảng giá và khoảng diện tích."
        />
      </div>

      <div className="s-layout">
        <aside className="cd s-filters" aria-labelledby="s-filters-title">
          <div className="s-filters__head">
            <h2 id="s-filters-title" className="sec s-filters__title">
              <Filter size={15} aria-hidden="true" /> Bộ lọc
            </h2>
            <button type="button" className="link-btn" onClick={clearFilters}>
              Xoá bộ lọc
            </button>
          </div>
          <UnitSelect value={state.unit} onChange={(v) => update({ unit: v })} />
          <LandTypeSelect value={state.landType} onChange={(v) => update({ landType: v })} />
          <SelectField
            id="s-price"
            label="Khoảng giá"
            value={state.price}
            onChange={(e) => update({ price: e.target.value })}
            options={[{ value: "", label: "Tất cả mức giá" }, ...PRICE_RANGES]}
          />
          <SelectField
            id="s-area"
            label="Diện tích"
            value={state.area}
            onChange={(e) => update({ area: e.target.value })}
            options={[{ value: "", label: "Tất cả diện tích" }, ...AREA_RANGES]}
          />
          <SelectField
            id="s-status"
            label="Trạng thái"
            value={state.status}
            onChange={(e) => update({ status: e.target.value })}
            options={[{ value: "", label: "Tất cả" }, ...STATUS_OPTIONS]}
          />
        </aside>

        <section className="s-results" aria-labelledby="s-results-title">
          <div className="s-results__bar">
            <h2 id="s-results-title" className="s-results__count tn" aria-live="polite">
              {total === undefined ? "Kết quả" : `${formatInt(total)} kết quả`}
            </h2>
            <div className="seg" role="group" aria-label="Cách hiển thị">
              <button type="button" className={view === "list" ? "seg__btn on" : "seg__btn"} aria-pressed={view === "list"} onClick={() => setView("list")}>
                Danh sách
              </button>
              <button type="button" className={view === "table" ? "seg__btn on" : "seg__btn"} aria-pressed={view === "table"} onClick={() => setView("table")}>
                Bảng
              </button>
              <Link href="/ban-do" className="seg__btn">
                Bản đồ
              </Link>
            </div>
            <MockNote />
            <div className="s-results__sort">
              <label htmlFor="s-sort" className="s-results__sort-label">
                Sắp xếp:
              </label>
              <select id="s-sort" className="field__control field__control--dense" value={state.sort} onChange={(e) => update({ sort: e.target.value })}>
                {SORT_OPTIONS.map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.label}
                  </option>
                ))}
              </select>
            </div>
          </div>

          <QueryBlock
            query={query}
            blockName="Kết quả tra cứu"
            forbiddenWhat="xem kết quả tra cứu"
            isEmpty={(d) => (d.data ?? []).length === 0}
            empty={{
              title: "Không có tin rao bán nào khớp điều kiện",
              reason:
                applied.length > 0
                  ? `Đang áp: ${applied.join(", ")}. Thử nới khoảng giá, khoảng diện tích hoặc bỏ bớt điều kiện.`
                  : "Chưa có tin rao bán nào được công bố. Tin chỉ xuất hiện sau khi thửa đất đạt đủ bốn điều kiện tại Điều 55 Luật Kinh doanh bất động sản 2023.",
              action:
                applied.length > 0 ? (
                  <Button variant="secondary" size="sm" onClick={clearFilters}>
                    Xoá bộ lọc
                  </Button>
                ) : undefined,
            }}
          >
            {(d) => {
              const rows = d.data ?? [];
              const meta = d.meta;
              const from = meta ? (meta.page - 1) * meta.page_size + 1 : 1;
              return (
                <>
                  {view === "list" ? (
                    <ul className="s-list">
                      {rows.map((l) => (
                        <li key={l.id}>
                          <ListingCard listing={l} from="tra-cuu" />
                        </li>
                      ))}
                    </ul>
                  ) : (
                    <ListingTable rows={rows} />
                  )}
                  <div className="s-results__foot">
                    <span className="tn">
                      Hiển thị {formatInt(from)} — {formatInt(from + rows.length - 1)} / {formatInt(meta?.total_items)} kết quả
                    </span>
                    <Pagination page={meta?.page ?? 1} totalPages={meta?.total_pages ?? 1} onChange={(p) => update({ page: p })} label="Phân trang kết quả" />
                  </div>
                </>
              );
            }}
          </QueryBlock>
        </section>
      </div>
    </div>
  );
}
