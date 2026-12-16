"use client";

import { useQuery } from "@tanstack/react-query";
import { FileText, MapPin } from "lucide-react";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { EmptyState, Tabs } from "@/design";
import { formatDate } from "@/lib/format";
import { localityText } from "@/lib/locality";

type GuideTab = "thu-tuc" | "huong-dan" | "hoi-dap" | "diem-tiep-nhan";

const TABS: readonly { key: GuideTab; label: string }[] = [
  { key: "thu-tuc", label: "Thủ tục hành chính" },
  { key: "huong-dan", label: "Hướng dẫn sử dụng sàn" },
  { key: "hoi-dap", label: "Câu hỏi thường gặp" },
  { key: "diem-tiep-nhan", label: "Điểm tiếp nhận hồ sơ" },
];

// CẦN CHỐT: docs/07 mục 2 bảng endpoint còn thiếu, mục 6 — thủ tục, câu hỏi thường gặp và điểm tiếp nhận
// chưa có endpoint. Không viết cứng nội dung (câu trả lời có số liệu chưa chốt, ví dụ D-07).
/** Trạng thái rỗng của các thẻ chưa có nguồn; tên Văn phòng Đăng ký đất đai đọc lúc chạy (task T4.27). */
function noSource(registryOffice: string): Readonly<Record<Exclude<GuideTab, "huong-dan">, { title: string; reason: string }>> {
  return {
  "thu-tuc": {
    title: "Danh mục thủ tục hành chính chưa được công bố trên sàn",
    reason: "Thủ tục đất đai tra cứu tại Cổng Dịch vụ công quốc gia. Danh mục trên sàn sẽ hiển thị khi Sở công bố.",
  },
  "hoi-dap": {
    title: "Chưa có câu hỏi thường gặp",
    reason: "Bộ câu hỏi và trả lời do Sở biên soạn sẽ hiển thị tại đây sau khi được duyệt.",
  },
  "diem-tiep-nhan": {
    title: "Danh sách điểm tiếp nhận chưa có nguồn dữ liệu",
    reason: `Hồ sơ nộp trực tiếp tại ${registryOffice} hoặc chi nhánh Văn phòng Đăng ký đất đai nơi có đất.`,
  },
  };
}

const LEGAL_BASES: readonly { title: string; note: string }[] = [
  { title: "Luật Đất đai 2024", note: "Luật số 31/2024/QH15" },
  { title: "Luật Kinh doanh bất động sản 2023", note: "Điều 55 — điều kiện đưa bất động sản vào kinh doanh" },
  { title: "Nghị định 151/2025/NĐ-CP", note: "Phân định thẩm quyền khi tổ chức chính quyền địa phương hai cấp" },
  { title: "Nghị định 13/2023/NĐ-CP", note: "Bảo vệ dữ liệu cá nhân" },
];

function readTab(v: string | null): GuideTab {
  return TABS.find((t) => t.key === v)?.key ?? "thu-tuc";
}

/** Hướng dẫn sử dụng sàn: tin chuyên mục "guide" (GET /news?category=guide). */
function PlatformGuides() {
  const query = useQuery({
    queryKey: ["news", "guide"],
    queryFn: () => unwrap(api.notification.GET("/news", { params: { query: { category: ["guide"], page_size: 20 } } })),
  });
  return (
    <QueryBlock
      query={query}
      blockName="Hướng dẫn sử dụng sàn"
      isEmpty={(d) => (d.data ?? []).length === 0}
      empty={{ title: "Chưa có hướng dẫn nào được công bố", reason: "Hướng dẫn do Sở biên soạn sẽ hiển thị tại đây." }}
    >
      {(d) => (
        <>
          <div className="nw-bar">
            <span className="tn">{d.meta?.total_items ?? 0} hướng dẫn</span>
            <MockNote />
          </div>
          <ul className="gd-list">
            {(d.data ?? []).map((n) => (
              <li key={n.id ?? n.slug} className="cd gd-item">
                <h2 className="gd-item__title">
                  <Link href={`/tin-tuc/${encodeURIComponent(n.slug ?? "")}`}>{n.title}</Link>
                </h2>
                {n.summary ? <p className="gd-item__sum">{n.summary}</p> : null}
                <span className="tn gd-item__meta">Cập nhật {formatDate(n.published_at)}</span>
              </li>
            ))}
          </ul>
        </>
      )}
    </QueryBlock>
  );
}

/** C-13 Hướng dẫn và thủ tục — Guide.dc.html. */
export function GuidePage() {
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const tab = readTab(params.get("tab"));
  const t = localityText();
  return (
    <div className="p-narrow">
      <div className="p-head">
        <h1 className="c-page-title">Hướng dẫn và thủ tục</h1>
        <p className="p-lead">Thủ tục hành chính về đất đai, cách dùng sàn, câu hỏi thường gặp và nơi nộp hồ sơ trực tiếp.</p>
      </div>
      <Tabs
        items={TABS}
        value={tab}
        onChange={(k) => router.replace(k === "thu-tuc" ? pathname : `${pathname}?tab=${k}`, { scroll: false })}
        label="Nhóm hướng dẫn"
        idPrefix="gd"
      />
      <div className="p-grid">
        <div id="gd-panel" role="tabpanel" aria-labelledby={`gd-tab-${tab}`} className="p-col">
          {tab === "huong-dan" ? (
            <PlatformGuides />
          ) : (
            <div className="cd">
              <EmptyState title={noSource(t.registryOffice)[tab].title} reason={noSource(t.registryOffice)[tab].reason} />
            </div>
          )}
        </div>
        <aside className="p-col">
          <section className="cd p-side" aria-labelledby="gd-where-title">
            <h2 id="gd-where-title" className="sec">
              Nộp hồ sơ ở đâu
            </h2>
            <p className="p-doclist__row">
              <MapPin size={15} aria-hidden="true" /> Trực tuyến: đăng nhập bằng VNeID, vào mục Hồ sơ của tôi.
            </p>
            <p className="p-doclist__row">
              <MapPin size={15} aria-hidden="true" /> Trực tiếp: {t.registryOffice} và các chi nhánh.
            </p>
          </section>
          <section className="cd p-side" aria-labelledby="gd-legal-title">
            <h2 id="gd-legal-title" className="sec">
              Căn cứ pháp lý
            </h2>
            <ul className="p-doclist">
              {LEGAL_BASES.map((b) => (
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
          <section className="cd p-side p-side--info" aria-labelledby="gd-help-title">
            <h2 id="gd-help-title" className="sec">
              Cần hỗ trợ trực tiếp
            </h2>
            {/* Tổng đài là cấu hình lúc chạy SUPPORT_HOTLINE (task T4.27); chưa đặt thì không hiển thị. CẦN CHỐT: CC-111. */}
            {t.hotline && (
              <p>
                Tổng đài <span className="tn">{t.hotline}</span>
              </p>
            )}
            <p>Gửi câu hỏi cho cơ quan quản lý; câu trả lời gửi về mục Thông báo của tài khoản VNeID.</p>
            <Link href="/phan-anh" className="h-more">
              Gửi câu hỏi cho cơ quan →
            </Link>
          </section>
        </aside>
      </div>
    </div>
  );
}
