"use client";

import { Info } from "lucide-react";
import { ApiError, errorMessage, isPriceReferenceUnavailable } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { EmptyState, ErrorState, ForbiddenState, LoadingState } from "@/design";
import { formatPricePerM2, formatVnd } from "@/lib/format";
import { landTypeName, useLandTypes } from "../catalog/catalogs";
import { ALL_ZONES, barPercent, formatK, periodLabel, positionLabel, zoneName } from "./landPriceView";
import type { LandPriceLookup } from "./useLandPriceLookup";

const DEFAULT_NOTICE = "Giá bảng là căn cứ tính thuế, lệ phí và tiền sử dụng đất, không phải giá thị trường.";

function NoReference({ error }: { error: unknown }) {
  return (
    <EmptyState
      title={errorMessage(error)}
      reason="Chưa có hệ số K, vùng giá hoặc vị trí hiệu lực tại ngày tra, nên trang không hiển thị con số thay thế. Thử tra theo thửa đất hoặc xem trên bản đồ."
    />
  );
}

/** Bảng giá theo vị trí (UI-14 phần giá bảng). Không rõ kỳ bảng giá thì không hiển thị số (docs/07 C-12). */
export function PriceTable({ lookup }: { lookup: LandPriceLookup }) {
  const { price, effective } = lookup;
  const landTypes = useLandTypes();
  if (effective === null) {
    const failed = [lookup.units, lookup.landTypes, lookup.zones].find((q) => q.isError);
    if (failed) {
      const forbidden = failed.error instanceof ApiError && failed.error.kind === "forbidden";
      return (
        <section id="gia-khu-vuc" className="cd lp-block">
          {forbidden ? (
            <ForbiddenState what="xem bảng giá đất" />
          ) : (
            <ErrorState blockName="Bảng giá đất" message={errorMessage(failed.error)} onRetry={() => void failed.refetch()} />
          )}
        </section>
      );
    }
    const loading = lookup.units.isPending || lookup.landTypes.isPending || lookup.zones.isFetching;
    return (
      <section id="gia-khu-vuc" className="cd lp-block">
        {loading ? (
          <LoadingState label="Đang tải danh mục tra giá đất" />
        ) : (
          <EmptyState
            title="Tuyến đường chưa có trong bảng giá"
            reason="Phường, xã đã chọn chưa có đường nào trong bảng giá đang áp dụng. Thử tra theo thửa đất, hoặc xem trên bản đồ đất đai."
          />
        )}
      </section>
    );
  }
  if (effective.zone === ALL_ZONES) return null;
  if (isPriceReferenceUnavailable(price.error)) {
    return (
      <section id="gia-khu-vuc" className="cd lp-block" aria-label="Bảng giá đất">
        <NoReference error={price.error} />
      </section>
    );
  }
  return (
    <section id="gia-khu-vuc" className="cd lp-block" aria-labelledby="lp-table-title">
      <QueryBlock
        query={price}
        blockName="Bảng giá đất"
        isEmpty={(d) => (d.data?.positions ?? []).length === 0}
        empty={{
          title: "Tuyến đường chưa có trong bảng giá",
          reason: "Thử tra theo thửa đất ở ô phía trên, hoặc xem trên bản đồ đất đai.",
        }}
      >
        {(d) => {
          const data = d.data;
          const period = periodLabel(d.meta?.period ?? data?.period);
          const k = formatK(data?.k_coefficient);
          const typeName = landTypeName(landTypes.data?.data, data?.land_type?.code, data?.land_type?.name);
          return (
            <>
              <div className="lp-block__head">
                <div>
                  <h2 id="lp-table-title" className="lp-block__title">
                    {zoneName(data?.zone) ?? "Bảng giá đất"}
                  </h2>
                  <p className="lp-block__sub">{typeName} · Giá theo vị trí tính từ mặt tiền đường</p>
                </div>
                <MockNote />
              </div>
              {period ? (
                <div className="table-wrap">
                  <table className="table lp-table">
                    <caption className="sr-only">Giá bảng theo vị trí, đơn vị đồng trên mét vuông</caption>
                    <thead>
                      <tr>
                        <th scope="col">Vị trí</th>
                        <th scope="col">Mô tả</th>
                        <th scope="col" className="num">
                          Giá bảng (đ/m²)
                        </th>
                        <th scope="col" className="num">
                          Sau hệ số K {k}
                        </th>
                      </tr>
                    </thead>
                    <tbody>
                      {(data?.positions ?? []).map((p) => (
                        <tr key={p.position_code ?? p.position_desc} className="tr">
                          <td>
                            <span className="lp-pos">{positionLabel(p.position_code)}</span>
                          </td>
                          <td>{p.position_desc ?? "—"}</td>
                          <td className="num">{formatVnd(p.price_per_m2)}</td>
                          <td className="num lp-table__k">{formatVnd(p.price_after_k_per_m2)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              ) : (
                <EmptyState
                  title="Chưa xác định được kỳ bảng giá đang áp dụng"
                  reason="Một con số giá không rõ kỳ áp dụng là thông tin sai, nên trang không hiển thị số. Vui lòng thử lại sau."
                />
              )}
              <p className="lp-note">
                <Info size={15} aria-hidden="true" />
                <span>
                  {data?.notice ?? DEFAULT_NOTICE} Hệ số điều chỉnh K do UBND thành phố ban hành hằng năm
                  {data?.k_coefficient !== undefined ? `, hiện là ${k} với ${typeName.toLowerCase()}` : ""}.
                </span>
              </p>
            </>
          );
        }}
      </QueryBlock>
    </section>
  );
}

/** "So sánh các đường trong khu vực": GET /land-prices/compare, giá bảng vị trí 1, xếp giảm dần. */
export function CompareBlock({ lookup }: { lookup: LandPriceLookup }) {
  const { compare, effective } = lookup;
  if (effective === null) return null;
  if (isPriceReferenceUnavailable(compare.error)) {
    return (
      <section className="cd lp-block" aria-label="So sánh các đường trong khu vực">
        <NoReference error={compare.error} />
      </section>
    );
  }
  return (
    <section className="cd lp-block" aria-labelledby="lp-compare-title">
      <div className="lp-block__head">
        <h2 id="lp-compare-title" className="sec">
          So sánh các đường trong khu vực
        </h2>
        <MockNote />
      </div>
      <QueryBlock
        query={compare}
        blockName="So sánh các đường"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{ title: "Khu vực chưa có đường nào trong bảng giá", reason: "Thử chọn loại đất khác hoặc tra theo thửa đất." }}
      >
        {(d) => {
          const rows = d.data ?? [];
          const period = periodLabel(d.meta?.period);
          if (!period) {
            return (
              <EmptyState
                title="Chưa xác định được kỳ bảng giá đang áp dụng"
                reason="Một con số giá không rõ kỳ áp dụng là thông tin sai, nên trang không hiển thị số."
              />
            );
          }
          const max = Math.max(...rows.map((r) => r.price_per_m2 ?? 0));
          return (
            <ul className="lp-compare" aria-label={`Giá bảng ${positionLabel(d.meta?.position_code ?? "position_1").toLowerCase()}`}>
              {rows.map((r) => {
                const current = r.zone?.zone_code === effective.zone;
                return (
                  <li key={r.zone?.zone_code} className={current ? "lp-compare__row on" : "lp-compare__row"}>
                    <div className="lp-compare__head">
                      <span className="lp-compare__name">
                        {r.zone?.name ?? "—"}
                        {current ? <span className="lp-compare__cur"> — đang xem</span> : null}
                      </span>
                      <span className="tn lp-compare__val">{formatPricePerM2(r.price_per_m2)}</span>
                    </div>
                    <div className="lp-compare__track" aria-hidden="true">
                      <i style={{ width: `${barPercent(r.price_per_m2 ?? 0, max)}%` }} />
                    </div>
                  </li>
                );
              })}
            </ul>
          );
        }}
      </QueryBlock>
    </section>
  );
}
