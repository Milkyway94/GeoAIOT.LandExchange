"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { MockNote } from "@/components/MockNote";
import { Badge, listingStatusView } from "@/design";
import { formatArea, formatDate, formatInt, formatPriceShort, unitName } from "@/lib/format";

const PAGE_SIZE = 6;

/** Khối "Thông tin giao dịch công khai" — GET /listings?sort=-published_at&page_size=6 (docs/07 C-01). */
export function HomeListings() {
  const query = useQuery({
    queryKey: ["listings", "home"],
    queryFn: () =>
      unwrap(
        api.transaction.GET("/listings", {
          params: { query: { sort: "-published_at", page_size: PAGE_SIZE } },
        }),
      ),
  });

  return (
    <section className="cd h-listings" aria-labelledby="h-listings-title">
      <div className="h-block-head">
        <h2 id="h-listings-title" className="h-block-title">
          Thông tin giao dịch công khai
        </h2>
        <div className="h-block-head__aside">
          <MockNote />
          <Link href="/tra-cuu" className="h-more">
            Xem tất cả →
          </Link>
        </div>
      </div>
      <QueryBlock
        query={query}
        blockName="Thông tin giao dịch công khai"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{
          title: "Chưa có tin rao bán nào được công bố",
          reason: "Tin chỉ xuất hiện sau khi thửa đất đạt đủ bốn điều kiện tại Điều 55 Luật Kinh doanh bất động sản 2023.",
        }}
      >
        {(d) => (
          <>
            <ul className="h-list">
              {(d.data ?? []).map((l) => {
                const st = listingStatusView(l.status);
                return (
                  <li key={l.id} className="tr h-list__row">
                    <div className="h-list__main">
                      <Link href={`/tin/${l.id}`} className="h-list__title">
                        {l.title}
                      </Link>
                      <div className="h-list__meta">
                        <span className="tn">{formatArea(l.area_m2)}</span>
                        {l.admin_unit ? ` · ${unitName(l.admin_unit)}` : ""} · <span className="mono">{l.case_code}</span>
                      </div>
                    </div>
                    <div className="h-list__side">
                      <div className="tn h-list__price">{formatPriceShort(l.price_vnd)}</div>
                      <Badge tone={st.tone}>{st.label}</Badge>
                      <div className="tn h-list__date">{formatDate(l.published_at)}</div>
                    </div>
                  </li>
                );
              })}
            </ul>
            <div className="table__foot tn">
              Hiển thị {formatInt((d.data ?? []).length)} / {formatInt(d.meta?.total_items)} tin rao bán
            </div>
          </>
        )}
      </QueryBlock>
    </section>
  );
}
