"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { formatDate } from "@/lib/format";

const PAGE_SIZE = 3;

/** Khối "Thông báo" — GET /news?category=announcement&page_size=3 (docs/07 C-01, hợp đồng T1.C2). */
export function HomeNotices() {
  const query = useQuery({
    queryKey: ["news", "home"],
    queryFn: () => unwrap(api.notification.GET("/news", { params: { query: { category: ["announcement"], page_size: PAGE_SIZE } } })),
  });

  return (
    <section className="cd h-side-block" aria-labelledby="h-notices-title">
      <div className="h-block-head">
        <h3 id="h-notices-title" className="h-block-title h-block-title--sm">
          Thông báo
        </h3>
        <MockNote />
      </div>
      <QueryBlock
        query={query}
        blockName="Thông báo"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{ title: "Chưa có thông báo", reason: "Cơ quan chưa phát hành thông báo nào trên sàn." }}
      >
        {(d) => (
          <>
          <ul className="h-notices">
            {(d.data ?? []).map((n) => (
              <li key={n.id ?? n.slug}>
                <Link href={`/tin-tuc/${n.slug ?? ""}`} className="h-notice">
                  <span className="tn h-notice__date">{formatDate(n.published_at)}</span>
                  <span className="h-notice__title">{n.title}</span>
                </Link>
              </li>
            ))}
          </ul>
          <Link href="/tin-tuc" className="h-more">
            Xem tất cả tin tức →
          </Link>
          </>
        )}
      </QueryBlock>
    </section>
  );
}
