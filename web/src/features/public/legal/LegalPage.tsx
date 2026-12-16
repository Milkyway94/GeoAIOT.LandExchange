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
import { localityText } from "@/lib/locality";

type LegalKey = "dieu-khoan-su-dung" | "chinh-sach-bao-mat" | "xu-ly-du-lieu-ca-nhan";

/**
 * Ba văn bản trên Legal.dc.html. Nguồn: tin chuyên mục "policy" có slug cố định (docs/07 C-16).
 * Lịch sử phiên bản từ `version_history`, mở bản cũ bằng `version_no` (task T1.C6).
 * CẦN CHỐT: LEGAL-SRC — slug ba văn bản là đề xuất của T1.10.
 * CẦN CHỐT: CC-134 — effective_from và pdf_url trả null tới khi chốt: không lấy ngày phát hành thay ngày hiệu lực,
 * ẩn nút tải PDF.
 */
const DOCS: readonly { key: LegalKey; label: string }[] = [
  { key: "dieu-khoan-su-dung", label: "Điều khoản sử dụng" },
  { key: "chinh-sach-bao-mat", label: "Chính sách bảo mật" },
  { key: "xu-ly-du-lieu-ca-nhan", label: "Xử lý dữ liệu cá nhân" },
];

function readKey(v: string | null): LegalKey {
  return DOCS.find((d) => d.key === v)?.key ?? "dieu-khoan-su-dung";
}

/** Chỉ nhận http(s) hoặc đường dẫn nội bộ cho bản PDF. */
function safePdfUrl(url: string | null | undefined): string | null {
  if (!url) return null;
  if (url.startsWith("/") && !url.startsWith("//")) return url;
  try {
    const u = new URL(url);
    return u.protocol === "https:" || u.protocol === "http:" ? url : null;
  } catch {
    return null;
  }
}

/** Số phiên bản từ URL (`phien-ban`); không phải số nguyên dương thì bỏ, mở bản hiện hành. */
export function readVersion(v: string | null): number | null {
  const n = Number(v);
  return v !== null && Number.isInteger(n) && n >= 1 ? n : null;
}

interface LegalDocProps {
  slug: LegalKey;
  versionNo: number | null;
  onVersion: (v: number | null) => void;
}

function LegalDoc({ slug, versionNo, onVersion }: LegalDocProps) {
  const query = useQuery({
    queryKey: ["news", "slug", slug, versionNo],
    queryFn: () =>
      unwrap(
        api.notification.GET("/news/{slug}", {
          params: { path: { slug }, ...(versionNo !== null ? { query: { version_no: versionNo } } : {}) },
        }),
      ),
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
        const history = item.version_history ?? [];
        const current = history.find((h) => !h.withdrawn_at)?.version_no ?? item.version_no ?? null;
        const isOld = versionNo !== null && current !== null && versionNo !== current;
        const pdf = safePdfUrl(item.pdf_url);
        return (
          <div className="p-grid">
            <article className="cd p-col lg-doc">
              <div className="lg-doc__head">
                <h2 className="lg-doc__title">{item.title}</h2>
                <MockNote />
              </div>
              {isOld ? (
                <div className="cd--alert-warn lg-old" role="status">
                  Bạn đang xem phiên bản {item.version_no ?? versionNo}, không phải bản hiện hành.{" "}
                  <button type="button" className="link-btn" onClick={() => onVersion(null)}>
                    Xem bản hiện hành
                  </button>
                </div>
              ) : null}
              <p className="lg-doc__meta tn">
                Hiệu lực từ: {item.effective_from ? formatDate(item.effective_from) : "chưa công bố ngày hiệu lực"} · Phiên bản{" "}
                {item.version_no ?? "—"} công bố ngày {formatDate(item.published_at)} · Đơn vị vận hành:{" "}
                {localityText().agencyName}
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
                  Bản hiện hành: {current !== null ? `phiên bản ${current}` : "—"}
                </p>
                {history.length > 0 ? (
                  <ul className="lg-versions">
                    {history.map((h) => {
                      const on = (versionNo ?? current) === h.version_no;
                      return (
                        <li key={h.version_no}>
                          <button
                            type="button"
                            className={on ? "lg-versions__btn on" : "lg-versions__btn"}
                            aria-current={on ? "true" : undefined}
                            onClick={() => onVersion(h.version_no === current ? null : (h.version_no ?? null))}
                          >
                            Phiên bản {h.version_no} · công bố {formatDate(h.published_at)}
                            {h.withdrawn_at ? ` · thay thế ngày ${formatDate(h.withdrawn_at)}` : ""}
                          </button>
                        </li>
                      );
                    })}
                  </ul>
                ) : null}
                {pdf ? (
                  <a className="btn btn--secondary btn--sm" href={pdf} download>
                    Tải bản PDF
                  </a>
                ) : (
                  <p className="p-side__note">Bản PDF chưa được công bố.</p>
                )}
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
  const versionNo = readVersion(params.get("phien-ban"));

  function go(key: LegalKey, version: number | null): void {
    const p = new URLSearchParams();
    if (key !== "dieu-khoan-su-dung") p.set("van-ban", key);
    if (version !== null) p.set("phien-ban", String(version));
    const qs = p.toString();
    router.replace(qs ? `${pathname}?${qs}` : pathname, { scroll: false });
  }
  return (
    <div className="p-narrow">
      <div className="p-head">
        <h1 className="c-page-title">Điều khoản và chính sách</h1>
        <p className="p-lead">Điều khoản sử dụng sàn, chính sách bảo mật và việc xử lý dữ liệu cá nhân của công dân.</p>
      </div>
      <Tabs
        items={DOCS}
        value={active}
        onChange={(k) => go(k, null)}
        label="Văn bản"
        idPrefix="lg"
      />
      <div id="lg-panel" role="tabpanel" aria-labelledby={`lg-tab-${active}`} className="p-panel">
        <LegalDoc key={active} slug={active} versionNo={versionNo} onVersion={(v) => go(active, v)} />
      </div>
    </div>
  );
}
