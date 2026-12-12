"use client";

import { useQuery } from "@tanstack/react-query";
import { LineChart, MapPin, Plus, Search, ShieldCheck } from "lucide-react";
import Link from "next/link";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { ButtonLink, CaseStateBadge, ErrorState, LoadingState, WipBlock } from "@/design";
import { CASE_GROUPS } from "@/features/cases/caseListView";
import { formatDateTime, formatInt, formatPriceShort } from "@/lib/format";
import { useMe } from "../session/useCitizenSession";
import { CitizenBlock, SessionExpiredState, isUnauthorized } from "../shared/CitizenBlock";
import { buildTodos } from "./dashboardView";

const processing = [...(CASE_GROUPS.find((g) => g.key === "processing")?.states ?? [])];

/** Đếm tổng bản ghi theo meta.total_items của một lời gọi page_size=1. */
function useCaseCount(key: string, states: string[]) {
  return useQuery({
    queryKey: ["case-count", key],
    queryFn: async () => {
      const b = await unwrap(
        api.transaction.GET("/cases", {
          params: { query: { page: 1, page_size: 1, ...(states.length ? { state: states as never } : {}) } },
        }),
      );
      return b.meta?.total_items ?? 0;
    },
  });
}

function Stat({ label, sub, value, tone }: { label: string; sub: string; value: number | undefined; tone: string }) {
  return (
    <div className={`cd cd-stat cd-stat--${tone}`}>
      <span className="cd-stat__tag">{label}</span>
      <span className="cd-stat__n tn">{value === undefined ? "—" : formatInt(value)}</span>
      <span className="cd-stat__sub">{sub}</span>
    </div>
  );
}

function Stats() {
  const total = useCaseCount("all", []);
  const waiting = useCaseCount("processing", processing);
  const done = useCaseCount("completed", ["completed"]);
  const saved = useQuery({
    queryKey: ["saved-count"],
    queryFn: async () => (await unwrap(api.transaction.GET("/me/saved-listings", { params: { query: { page: 1, page_size: 1 } } }))).meta?.total_items ?? 0,
  });
  return (
    <section className="cdb-stats" aria-label="Số hồ sơ theo nhóm trạng thái">
      <Stat label="Tổng" sub="Hồ sơ giao dịch" value={total.data} tone="i" />
      <Stat label="Đang xử lý" sub="Hồ sơ cơ quan đang xử lý" value={waiting.data} tone="w" />
      <Stat label="Hoàn thành" sub="Giao dịch đã hoàn tất" value={done.data} tone="ok" />
      <Stat label="Đã lưu" sub="Tin đã lưu" value={saved.data} tone="acc" />
    </section>
  );
}

function Todos() {
  const cases = useQuery({
    queryKey: ["cases", "action"],
    queryFn: () => unwrap(api.transaction.GET("/cases", { params: { query: { page: 1, page_size: 50, state: ["draft", "awaiting_supplement"] } } })),
  });
  const complaints = useQuery({ queryKey: ["complaints"], queryFn: () => unwrap(api.transaction.GET("/complaints", { params: { query: { page: 1, page_size: 50 } } })) });
  const privacy = useQuery({ queryKey: ["privacy-requests"], queryFn: () => unwrap(api.identity.GET("/me/privacy-requests", { params: { query: { page: 1, page_size: 50 } } })) });
  const failed = [cases, complaints, privacy].find((q) => q.isError);
  return (
    <section className="cd cdb-block" aria-labelledby="cdb-todo">
      <div className="cdb-block__head">
        <h2 id="cdb-todo" className="cc-h2">
          Việc cần làm có hạn
        </h2>
        <MockNote />
      </div>
      {failed ? (
        isUnauthorized(failed.error) ? (
          <SessionExpiredState />
        ) : (
          // Lỗi khối việc cần làm phải báo rõ: việc có thời hạn, người dân có thể mất quyền nếu không biết (docs/07 C-07).
          <ErrorState
            blockName="Việc cần làm có hạn"
            message="Chưa tải được việc cần làm có hạn. Hãy mở mục Hồ sơ của tôi để kiểm tra yêu cầu bổ sung và thời hạn, hoặc thử lại."
            onRetry={() => {
              void cases.refetch();
              void complaints.refetch();
              void privacy.refetch();
            }}
          />
        )
      ) : cases.isPending || complaints.isPending || privacy.isPending ? (
        <LoadingState label="Đang tải việc cần làm có hạn" />
      ) : (
        (() => {
          const items = buildTodos(cases.data?.data ?? [], complaints.data?.data ?? [], privacy.data?.data ?? []);
          if (items.length === 0) return <p className="cc-sub cdb-pad">Không có việc nào cần bạn làm lúc này.</p>;
          return (
            <ul className="cdb-todos">
              {items.map((t) => (
                <li key={t.key} className="cdb-todo">
                  <Link href={t.href} className="cdb-todo__title">
                    {t.title}
                  </Link>
                  <span className="cc-muted">{t.detail}</span>
                  <span className="cdb-todo__due tn">{t.dueAt ? `Hạn ${formatDateTime(t.dueAt)}` : "Không có hạn"}</span>
                </li>
              ))}
            </ul>
          );
        })()
      )}
    </section>
  );
}

function Recent() {
  const q = useQuery({
    queryKey: ["cases", "recent"],
    queryFn: () => unwrap(api.transaction.GET("/cases", { params: { query: { page: 1, page_size: 5 } } })),
  });
  return (
    <section className="cd cdb-block" aria-labelledby="cdb-recent">
      <div className="cdb-block__head">
        <h2 id="cdb-recent" className="cc-h2">
          Giao dịch gần đây
        </h2>
        <Link href="/ho-so" className="cc-link">
          Xem tất cả
        </Link>
      </div>
      <CitizenBlock
        query={q}
        blockName="Giao dịch gần đây"
        forbiddenWhat="xem hồ sơ"
      >
        {(d) =>
          (d.data ?? []).length === 0 ? (
            <FirstSteps />
          ) : (
          <div className="table-wrap">
            <table className="table cdb-table">
              <caption className="sr-only">Năm hồ sơ gần đây</caption>
              <thead>
                <tr>
                  <th scope="col">Mã hồ sơ</th>
                  <th scope="col">Thửa đất</th>
                  <th scope="col">Địa chỉ</th>
                  <th scope="col" className="num">
                    Giá
                  </th>
                  <th scope="col">Trạng thái</th>
                </tr>
              </thead>
              <tbody>
                {(d.data ?? []).map((c) => (
                  <tr key={c.id ?? c.case_code} className="tr">
                    <td data-label="Mã hồ sơ">
                      <Link href={`/ho-so/${encodeURIComponent(c.case_code ?? "")}`} className="mono cdb-code">
                        {c.case_code}
                      </Link>
                    </td>
                    <td data-label="Thửa đất" className="mono">
                      {c.parcel_code}
                    </td>
                    <td data-label="Địa chỉ">{c.address_display}</td>
                    <td data-label="Giá" className="num tn">
                      {formatPriceShort(c.declared_price_vnd)}
                    </td>
                    <td data-label="Trạng thái">{c.state && c.case_type ? <CaseStateBadge state={c.state} caseType={c.case_type} /> : "—"}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          )
        }
      </CitizenBlock>
    </section>
  );
}

/** Người dùng mới chưa có hồ sơ: khối chỉ dẫn ba bước đầu tiên kèm nút nộp hồ sơ và nút tra cứu (docs/07 C-07). */
function FirstSteps() {
  return (
    <div className="cdb-first">
      <p className="sec">Bạn chưa có hồ sơ giao dịch nào. Bắt đầu theo ba bước:</p>
      <ol className="cdb-first__steps">
        <li>Mở mục Thửa đất của tôi để xem thửa đất đứng tên bạn và điều kiện giao dịch.</li>
        <li>Chọn hình thức giao dịch, khai thông tin và tải giấy tờ kèm theo. Giấy tờ nhân thân lấy từ VNeID.</li>
        <li>Ký số và gửi hồ sơ; theo dõi tiến độ tại mục Hồ sơ của tôi.</li>
      </ol>
      <div className="cc-actions">
        <ButtonLink href="/ho-so/tao" size="sm">
          Nộp hồ sơ
        </ButtonLink>
        <ButtonLink href="/tra-cuu" size="sm" variant="secondary">
          Tra cứu
        </ButtonLink>
      </div>
    </div>
  );
}

const QUICK = [
  { href: "/tra-cuu", title: "Tra cứu thửa đất", sub: "Tìm kiếm theo số tờ, số thửa", icon: Search },
  { href: "/ban-do", title: "Bản đồ quy hoạch", sub: "Xem quy hoạch sử dụng đất trên bản đồ", icon: MapPin },
  { href: "/thua-dat-cua-toi", title: "Xác minh pháp lý", sub: "Kiểm tra tình trạng pháp lý thửa đất của bạn", icon: ShieldCheck },
] as const;

/** C-07 — Bảng điều khiển công dân (CitizenDashboard.dc.html). */
export function DashboardPage() {
  const me = useMe();
  const name = me.data?.data?.full_name;
  const needsOnboarding = me.isSuccess && !me.data?.data?.onboarding_completed_at;
  return (
    <div className="p-wide cdb-page">
      <header className="cdb-band">
        <div>
          <h1 className="cdb-band__title">{name ? `Xin chào, ${name}` : "Bảng điều khiển"}</h1>
          <p className="cdb-band__sub">Tổng quan hoạt động giao dịch của bạn trên Sàn giao dịch đất đai TP. Cần Thơ</p>
        </div>
        <div className="cdb-band__actions">
          <Link href="/ho-so/tao" className="cdb-band__btn cdb-band__btn--on">
            <Plus size={15} aria-hidden="true" /> Tạo giao dịch mới
          </Link>
          <Link href="/tra-cuu" className="cdb-band__btn">
            <Search size={15} aria-hidden="true" /> Tra cứu
          </Link>
        </div>
      </header>
      {needsOnboarding ? (
        <div className="cd cc-alert cc-alert--warn" role="status">
          <p className="cc-alert__title">Bạn chưa hoàn thiện hồ sơ lần đầu</p>
          <p className="cc-alert__text">Khai thông tin liên hệ và đồng ý xử lý dữ liệu cá nhân để nộp được hồ sơ giao dịch.</p>
          <ButtonLink href="/hoan-thien-ho-so" size="sm">
            Hoàn thiện hồ sơ
          </ButtonLink>
        </div>
      ) : null}
      <Stats />
      <Todos />
      <Recent />
      <section aria-labelledby="cdb-quick">
        <h2 id="cdb-quick" className="cc-h2 cdb-quick__h">
          Thao tác nhanh
        </h2>
        <div className="cdb-quick">
          {QUICK.map(({ href, title, sub, icon: Icon }) => (
            <Link key={href} href={href} className="cd cdb-quick__item">
              <span className="cdb-quick__icon" aria-hidden="true">
                <Icon size={18} />
              </span>
              <span>
                <span className="cdb-quick__title">{title}</span>
                <span className="cdb-quick__sub">{sub}</span>
              </span>
            </Link>
          ))}
          <WipBlock
            title="AI Định giá"
            description="Gợi ý khoảng giá tham khảo cho thửa đất dựa trên giao dịch đã công bố."
            icon={<LineChart size={18} />}
          />
        </div>
      </section>
    </div>
  );
}
