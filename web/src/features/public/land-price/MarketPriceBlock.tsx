"use client";

import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { formatArea, formatInt, formatPricePerM2 } from "@/lib/format";
import { lastMonths } from "@/lib/period";
import { monthLabel } from "./landPriceView";

const MONTHS = 6;
const RECENT_LIMIT = 5;

/** Khối "Giá giao dịch thực tế đã công bố" (C-12) — GET /market-prices. Không có giao dịch thì nói rõ, không vẽ biểu đồ rỗng. */
export function MarketPriceBlock() {
  // Kỳ truyền tường minh vì kỳ mặc định của máy chủ còn CẦN CHỐT (docs/04 mục 1.3).
  const [period] = useState(() => lastMonths(MONTHS, new Date()));
  const query = useQuery({
    queryKey: ["market-prices", period],
    queryFn: () =>
      unwrap(
        api.reporting.GET("/market-prices", {
          params: { query: { period_from: period.from, period_to: period.to, recent_limit: RECENT_LIMIT } },
        }),
      ),
  });
  return (
    <section id="giao-dich" className="cd lp-block" aria-labelledby="lp-market-title">
      <div className="lp-block__head">
        <div>
          <h2 id="lp-market-title" className="lp-block__title">
            Giá giao dịch thực tế đã công bố
          </h2>
          <p className="lp-block__sub">Giao dịch hoàn tất qua sàn trong {MONTHS} tháng gần nhất · đơn vị đ/m²</p>
        </div>
        <MockNote />
      </div>
      <QueryBlock
        query={query}
        blockName="Giá giao dịch thực tế"
        isEmpty={(d) => d.data.transaction_count === 0}
        empty={{
          title: "Chưa có giao dịch hoàn tất trong kỳ",
          reason: "Giá giao dịch thực tế chỉ được công bố sau khi giao dịch hoàn tất qua sàn.",
        }}
      >
        {(d) => {
          const m = d.data;
          const months = m.monthly_medians;
          const peak = Math.max(1, ...months.map((x) => x.median_price_per_m2_vnd ?? 0));
          return (
            <>
              <dl className="lp-stats">
                <div>
                  <dt>Thấp nhất</dt>
                  <dd className="tn">{formatPricePerM2(m.min_price_per_m2_vnd)}</dd>
                </div>
                <div>
                  <dt>Trung vị</dt>
                  <dd className="tn lp-stats__mid">{formatPricePerM2(m.median_price_per_m2_vnd)}</dd>
                </div>
                <div>
                  <dt>Cao nhất</dt>
                  <dd className="tn">{formatPricePerM2(m.max_price_per_m2_vnd)}</dd>
                </div>
                <div>
                  <dt>Số giao dịch</dt>
                  <dd className="tn">{formatInt(m.transaction_count)}</dd>
                </div>
              </dl>
              {months.length > 0 ? (
                <figure className="lp-chart">
                  <figcaption className="sr-only">Trung vị đơn giá theo tháng</figcaption>
                  <ul className="lp-chart__bars">
                    {months.map((x) => {
                      const v = x.median_price_per_m2_vnd;
                      const label = monthLabel(x.month);
                      return (
                        <li key={x.month} className="lp-chart__col">
                          <span className="tn lp-chart__val">{v === null ? "—" : formatPricePerM2(v)}</span>
                          <span className="lp-chart__track" aria-hidden="true">
                            {v === null ? null : <i style={{ height: `${Math.round((v / peak) * 100)}%` }} />}
                          </span>
                          <span className="lp-chart__x" aria-label={`Tháng ${label.full}`}>
                            {label.short}
                          </span>
                        </li>
                      );
                    })}
                  </ul>
                </figure>
              ) : null}
              {(m.recent_transactions ?? []).length > 0 ? (
                <div className="table-wrap">
                  <table className="table">
                    <caption className="lp-caption">Giao dịch gần nhất (thời điểm ở mức tháng)</caption>
                    <thead>
                      <tr>
                        <th scope="col">Tháng</th>
                        <th scope="col">Loại đất</th>
                        <th scope="col" className="num">
                          Diện tích
                        </th>
                        <th scope="col" className="num">
                          Đơn giá
                        </th>
                      </tr>
                    </thead>
                    <tbody>
                      {(m.recent_transactions ?? []).map((t, i) => (
                        <tr key={`${t.completed_month}-${i}`} className="tr">
                          <td className="tn">{monthLabel(t.completed_month).full}</td>
                          <td>{t.land_type.name}</td>
                          <td className="num">{formatArea(t.area_m2)}</td>
                          <td className="num">{formatPricePerM2(t.price_per_m2_vnd)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              ) : null}
            </>
          );
        }}
      </QueryBlock>
    </section>
  );
}
