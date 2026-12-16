"use client";

import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { FileText } from "lucide-react";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Pagination, Tabs } from "@/design";
import { datePartsVn, formatDate } from "@/lib/format";
import { localityText } from "@/lib/locality";
import { NEWS_CATEGORIES, categoryView, type NewsCategory, type NewsItem } from "./newsView";

const PAGE_SIZE = 10;
type CategoryKey = NewsCategory | "all";

type SortKey = "moi-nhat" | "cu-nhat";
const SORTS: readonly { key: SortKey; label: string; sort: "-published_at" | "published_at" }[] = [
  { key: "moi-nhat", label: "Mới nhất trước", sort: "-published_at" },
  { key: "cu-nhat", label: "Cũ nhất trước", sort: "published_at" },
];

/**
 * Chip chuyên mục kèm số tin từ meta.category_counts (NewsListMeta, task T1.C6); "Tất cả" là tổng.
 * Chưa có số (đang tải, lỗi) thì chip không kèm số, không hiển thị 0.
 * CẦN CHỐT: CC-117 — chỉ bốn chuyên mục theo enum news_category.
 */
export function categoryTabs(counts: Readonly<Record<string, number>> | undefined): { key: CategoryKey; label: string; count?: number }[] {
  const total = counts ? Object.values(counts).reduce((a, b) => a + b, 0) : undefined;
  return [
    { key: "all", label: "Tất cả", ...(total !== undefined ? { count: total } : {}) },
    ...NEWS_CATEGORIES.map((c) => ({ key: c.value, label: c.label, ...(counts ? { count: counts[c.value] ?? 0 } : {}) })),
  ];
}

const LEGAL_DOCS: readonly { title: string; note: string }[] = [
  { title: "Luật Đất đai 2024", note: "Luật số 31/2024/QH15" },
  { title: "Luật Kinh doanh bất động sản 2023", note: "Luật số 29/2023/QH15" },
  { title: "Nghị định 151/2025/NĐ-CP", note: "Phân định thẩm quyền khi tổ chức chính quyền địa phương hai cấp" },
];

function readCategory(v: string | null): CategoryKey {
  return NEWS_CATEGORIES.some((c) => c.value === v) ? (v as NewsCategory) : "all";
}

function Publisher({ item }: { item: NewsItem }) {
  // Đơn vị phát hành (issuing_unit_name, null tới khi chốt CC-134), thiếu thì đơn vị của người công bố.
  // Không hiển thị người soạn (drafted_by) ở cổng công khai.
  const unit = item.issuing_unit_name ?? item.published_by?.unit_name;
  return unit ? <span className="nw-row__by">{unit}</span> : null;
}

function Featured({ item }: { item: NewsItem }) {
  const cat = categoryView(item.category);
  return (
    <article className="cd nw-featured">
      <div className="nw-featured__meta">
        <Badge tone={cat.tone}>{cat.label}</Badge>
        <span className="tn">{formatDate(item.published_at)}</span>
        <Publisher item={item} />
      </div>
      <h2 className="nw-featured__title">
        <Link href={`/tin-tuc/${encodeURIComponent(item.slug ?? "")}`}>{item.title}</Link>
      </h2>
      {item.summary ? <p className="nw-featured__sum">{item.summary}</p> : null}
    </article>
  );
}

function Row({ item }: { item: NewsItem }) {
  const cat = categoryView(item.category);
  const d = datePartsVn(item.published_at);
  return (
    <li className="nw-row">
      <div className="nw-row__date tn" aria-hidden="true">
        <span className="nw-row__day">{d?.day ?? "—"}</span>
        <span className="nw-row__my">{d?.monthYear ?? ""}</span>
      </div>
      <div className="nw-row__body">
        <div className="nw-row__meta">
          <Badge tone={cat.tone}>{cat.label}</Badge>
          <span className="sr-only">Ngày đăng {formatDate(item.published_at)}</span>
          <Publisher item={item} />
        </div>
        <h3 className="nw-row__title">
          <Link href={`/tin-tuc/${encodeURIComponent(item.slug ?? "")}`}>{item.title}</Link>
        </h3>
        {item.summary ? <p className="nw-row__sum">{item.summary}</p> : null}
      </div>
    </li>
  );
}

/** C-22 Tin tức và thông báo — News.dc.html. */
export function NewsPage() {
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const category = readCategory(params.get("chuyen-muc"));
  const pageRaw = Number(params.get("trang") ?? "1");
  const page = Number.isInteger(pageRaw) && pageRaw >= 1 ? pageRaw : 1;
  const sortKey: SortKey = params.get("sap-xep") === "cu-nhat" ? "cu-nhat" : "moi-nhat";
  const sort = SORTS.find((x) => x.key === sortKey)?.sort ?? "-published_at";

  const query = useQuery({
    queryKey: ["news", category, page, sort],
    queryFn: () =>
      unwrap(
        api.notification.GET("/news", {
          params: { query: { page, page_size: PAGE_SIZE, sort, ...(category === "all" ? {} : { category: [category] }) } },
        }),
      ),
    placeholderData: keepPreviousData,
  });

  function go(next: { category?: CategoryKey; page?: number; sort?: SortKey }): void {
    const p = new URLSearchParams();
    const c = next.category ?? category;
    const pg = next.page ?? 1;
    const so = next.sort ?? sortKey;
    if (c !== "all") p.set("chuyen-muc", c);
    if (so !== "moi-nhat") p.set("sap-xep", so);
    if (pg > 1) p.set("trang", String(pg));
    const qs = p.toString();
    router.replace(qs ? `${pathname}?${qs}` : pathname, { scroll: false });
  }

  return (
    <div className="p-narrow">
      <div className="p-head">
        <h1 className="c-page-title">Tin tức và thông báo</h1>
        <p className="p-lead">
          Thông báo của Sở Nông nghiệp và Môi trường, văn bản chính sách mới, hướng dẫn thủ tục và thông báo giá đất.
        </p>
      </div>
      <Tabs items={categoryTabs(query.data?.meta?.category_counts)} value={category} onChange={(k) => go({ category: k })} label="Chuyên mục tin" idPrefix="nw" variant="chip" />
      <div className="p-grid">
        <section id="nw-panel" role="tabpanel" aria-labelledby={`nw-tab-${category}`} className="p-col">
          <QueryBlock
            query={query}
            blockName="Tin tức"
            isEmpty={(d) => (d.data ?? []).length === 0}
            empty={{
              title: "Chưa có tin trong chuyên mục này",
              reason: "Tin mới do cán bộ của Sở công bố sẽ xuất hiện tại đây.",
            }}
          >
            {(d) => {
              const items = d.data ?? [];
              const [first, ...rest] = items;
              const showFeatured = page === 1 && sortKey === "moi-nhat" && first !== undefined;
              const list = showFeatured ? rest : items;
              return (
                <>
                  <div className="nw-bar">
                    <span className="tn">{d.meta?.total_items ?? items.length} tin</span>
                    <MockNote />
                    <label htmlFor="nw-sort" className="sr-only">
                      Sắp xếp tin
                    </label>
                    {/* CẦN CHỐT: CC-134 — sắp xếp "Theo đơn vị phát hành" chờ cột đơn vị phát hành. */}
                    <select
                      id="nw-sort"
                      className="field__control field__control--dense nw-sort"
                      value={sortKey}
                      onChange={(e) => go({ sort: e.target.value === "cu-nhat" ? "cu-nhat" : "moi-nhat" })}
                    >
                      {SORTS.map((o) => (
                        <option key={o.key} value={o.key}>
                          {o.label}
                        </option>
                      ))}
                    </select>
                  </div>
                  {showFeatured ? <Featured item={first} /> : null}
                  {list.length > 0 ? (
                    <ul className="cd nw-list">
                      {list.map((n) => (
                        <Row key={n.id ?? n.slug} item={n} />
                      ))}
                    </ul>
                  ) : null}
                  <div className="nw-foot">
                    <Pagination page={d.meta?.page ?? 1} totalPages={d.meta?.total_pages ?? 1} onChange={(p) => go({ page: p })} label="Phân trang tin tức" />
                  </div>
                </>
              );
            }}
          </QueryBlock>
        </section>
        <aside className="p-col">
          <section className="cd p-side" aria-labelledby="nw-legal-title">
            <h2 id="nw-legal-title" className="sec">
              Văn bản pháp luật liên quan
            </h2>
            <ul className="p-doclist">
              {LEGAL_DOCS.map((b) => (
                <li key={b.title}>
                  <FileText size={15} aria-hidden="true" />
                  <span>
                    <strong>{b.title}</strong>
                    <span className="p-doclist__note">{b.note}</span>
                  </span>
                </li>
              ))}
            </ul>
          </section>
          <section className="cd p-side" aria-labelledby="nw-sub-title">
            <h2 id="nw-sub-title" className="sec">
              Đăng ký nhận thông báo
            </h2>
            {/* CẦN CHỐT: docs/07 mục 2 bảng endpoint còn thiếu, mục 10 — chưa có endpoint đăng ký nhận tin. */}
            <p className="p-side__note">
              Chức năng đăng ký nhận thông báo qua thư điện tử chưa mở. Công dân đã đăng nhập bằng VNeID nhận thông báo về hồ sơ
              của mình trong mục Thông báo.
            </p>
          </section>
          <section className="cd p-side p-side--info" aria-labelledby="nw-rule-title">
            <h2 id="nw-rule-title" className="sec">
              Nguyên tắc tin trên cổng
            </h2>
            <p>Tin do cán bộ của Sở soạn và lãnh đạo duyệt trước khi công bố. Tin đã công bố không sửa nội dung; khi cần thay đổi, tin cũ được thu hồi kèm lý do và đăng tin mới.</p>
          </section>
          <section className="cd p-side" aria-labelledby="nw-contact-title">
            <h2 id="nw-contact-title" className="sec">
              Liên hệ
            </h2>
            <p className="p-side__note">{localityText().registryOffice} và các chi nhánh.</p>
            <Link href="/phan-anh" className="h-more">
              Gửi phản ánh, kiến nghị →
            </Link>
          </section>
        </aside>
      </div>
    </div>
  );
}
