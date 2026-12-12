"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, ButtonLink, EmptyState } from "@/design";
import { formatDate, formatDateTime } from "@/lib/format";
import { Article } from "./Article";
import { categoryView, isWithdrawn, parseArticle, type NewsItem } from "./newsView";

function Body({ item }: { item: NewsItem }) {
  const cat = categoryView(item.category);
  // Người quyết định thu hồi (AC-007): họ tên và đơn vị, không hiển thị mã cán bộ.
  const withdrawnBy = [item.withdrawn_by?.full_name, item.withdrawn_by?.unit_name].filter(Boolean).join(", ");
  return (
    <article className="cd nw-article">
      {isWithdrawn(item) ? (
        <div className="cd--alert-warn nw-withdrawn" role="status">
          <strong>Tin đã thu hồi</strong> lúc {formatDateTime(item.withdrawn_at)}.
          {item.withdraw_reason ? ` Lý do: ${item.withdraw_reason}` : ""}
          {withdrawnBy ? ` Người quyết định: ${withdrawnBy}.` : ""} Nội dung dưới đây giữ lại để tra cứu, không còn hiệu lực.
        </div>
      ) : null}
      <div className="nw-featured__meta">
        <Badge tone={cat.tone}>{cat.label}</Badge>
        <span className="tn">{formatDate(item.published_at)}</span>
        {(item.issuing_unit_name ?? item.published_by?.unit_name) ? (
          <span className="nw-row__by">{item.issuing_unit_name ?? item.published_by?.unit_name}</span>
        ) : null}
        <MockNote />
      </div>
      <h1 className="nw-article__title">{item.title}</h1>
      {item.summary ? <p className="nw-article__lead">{item.summary}</p> : null}
      <Article sections={parseArticle(item.body)} />
    </article>
  );
}

/** Chi tiết tin (C-22) — GET /news/{slug}. */
export function NewsDetailPage({ slug }: { slug: string }) {
  const query = useQuery({
    queryKey: ["news", "slug", slug],
    queryFn: () => unwrap(api.notification.GET("/news/{slug}", { params: { path: { slug } } })),
    retry: (count, err) => !(err instanceof ApiError && err.kind === "not_found") && count < 1,
  });
  const notFound = query.error instanceof ApiError && query.error.kind === "not_found";
  return (
    <div className="p-narrow">
      <nav className="crumbs" aria-label="Đường dẫn phân cấp">
        <Link href="/">Trang chủ</Link>
        <span aria-hidden="true">›</span>
        <Link href="/tin-tuc">Tin tức</Link>
      </nav>
      {notFound ? (
        <div className="cd">
          <EmptyState
            title="Không tìm thấy tin"
            reason="Đường dẫn không đúng hoặc tin chưa được công bố."
            action={
              <ButtonLink href="/tin-tuc" variant="secondary" size="sm">
                Về trang tin tức
              </ButtonLink>
            }
          />
        </div>
      ) : (
        <QueryBlock query={query} blockName="Nội dung tin">
          {(d) => (d.data ? <Body item={d.data} /> : null)}
        </QueryBlock>
      )}
    </div>
  );
}
