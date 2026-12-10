"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { EmptyState, Tabs } from "@/design";
import { formatDate } from "@/lib/format";
import { Article } from "../news/Article";
import { parseArticle } from "../news/newsView";

type LegalKey = "dieu-khoan-su-dung" | "chinh-sach-bao-mat" | "xu-ly-du-lieu-ca-nhan";

/**
 * Ba văn bản trên Legal.dc.html. Nguồn: tin chuyên mục "policy" có slug cố định.
 * CẦN CHỐT: LEGAL-SRC — hợp đồng chưa có endpoint riêng cho điều khoản (ngày hiệu lực, lịch sử phiên bản,
 * bản PDF); slug ba văn bản là đề xuất của T1.10.
 */
const DOCS: readonly { key: LegalKey; label: string }[] = [
  { key: "dieu-khoan-su-dung", label: "Điều khoản sử dụng" },
  { key: "chinh-sach-bao-mat", label: "Chính sách bảo mật" },
  { key: "xu-ly-du-lieu-ca-nhan", label: "Xử lý dữ liệu cá nhân" },
];

function readKey(v: string | null): LegalKey {
  return DOCS.find((d) => d.key === v)?.key ?? "dieu-khoan-su-dung";
}

function LegalDoc({ slug }: { slug: LegalKey }) {
  const query = useQuery({
    queryKey: ["news", "slug", slug],
    queryFn: () => unwrap(api.notification.GET("/news/{slug}", { params: { path: { slug } } })),
    retry: (count, err) => !(err instanceof ApiError && err.kind === "not_found") && count < 1,
  });
  const label = DOCS.find((d) => d.key === slug)?.label ?? "";
  if (query.error instanceof ApiError && query.error.kind === "not_found") {
    return (
      <div className="cd">
        <EmptyState title={`${label} chưa được công bố`} reason="Văn bản sẽ hiển thị tại đây sau khi cơ quan chủ quản ký ban hành." />
      </div>
    );
  }
  return (
    <QueryBlock query={query} blockName={label}>
      {(d) => {
        const item = d.data;
        if (!item) return null;
        const sections = parseArticle(item.body);
        return (
          <div className="p-grid">
            <article className="cd p-col lg-doc">
              <div className="lg-doc__head">
                <h2 className="lg-doc__title">{item.title}</h2>
                <MockNote />
              </div>
              <p className="lg-doc__meta tn">
                Công bố ngày {formatDate(item.published_at)} · Đơn vị vận hành: Sở Nông nghiệp và Môi trường TP. Cần Thơ
              </p>
              {item.summary ? <p className="nw-article__lead">{item.summary}</p> : null}
              <Article sections={sections} headingLevel={3} />
            </article>
            <aside className="p-col">
              <nav className="cd p-side" aria-labelledby="lg-toc-title">
                <h2 id="lg-toc-title" className="sec">
                  Mục lục
                </h2>
                <ol className="lg-toc">
                  {sections
                    .filter((s) => s.heading)
                    .map((s) => (
                      <li key={s.id}>
                        <a href={`#${s.id}`}>{s.heading}</a>
                      </li>
                    ))}
                </ol>
              </nav>
              <section className="cd p-side" aria-labelledby="lg-ver-title">
                <h2 id="lg-ver-title" className="sec">
                  Phiên bản
                </h2>
                <p className="tn">
                  Phiên bản {item.version ?? "—"} · công bố {formatDate(item.published_at)}
                </p>
                <p className="p-side__note">Lịch sử phiên bản và bản PDF chưa có nguồn dữ liệu.</p>
              </section>
              <section className="cd p-side" aria-labelledby="lg-contact-title">
                <h2 id="lg-contact-title" className="sec">
                  Liên hệ
                </h2>
                <p className="p-side__note">Câu hỏi về dữ liệu cá nhân: gửi phản ánh, kiến nghị qua cổng.</p>
                <Link href="/phan-anh" className="h-more">
                  Gửi phản ánh →
                </Link>
              </section>
            </aside>
          </div>
        );
      }}
    </QueryBlock>
  );
}

/** C-16 Điều khoản và chính sách — Legal.dc.html. */
export function LegalPage() {
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const active = readKey(params.get("van-ban"));
  return (
    <div className="p-narrow">
      <div className="p-head">
        <h1 className="c-page-title">Điều khoản và chính sách</h1>
        <p className="p-lead">Điều khoản sử dụng sàn, chính sách bảo mật và việc xử lý dữ liệu cá nhân của công dân.</p>
      </div>
      <Tabs
        items={DOCS}
        value={active}
        onChange={(k) => router.replace(k === "dieu-khoan-su-dung" ? pathname : `${pathname}?van-ban=${k}`, { scroll: false })}
        label="Văn bản"
        idPrefix="lg"
      />
      <div id="lg-panel" role="tabpanel" aria-labelledby={`lg-tab-${active}`} className="p-panel">
        <LegalDoc key={active} slug={active} />
      </div>
    </div>
  );
}
