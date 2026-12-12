"use client";

import { useInfiniteQuery, useQuery } from "@tanstack/react-query";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components as Bc } from "@/api/generated/blockchain-service";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable, type Column } from "@/design";
import { formatDateTime, formatInt } from "@/lib/format";
import { anchorDisplay } from "../common/anchor";
import { AUDIT_CATEGORY_LABEL, AUDIT_RESULT_VIEW, type AuditCategory } from "../common/labels";
import { parseSecurityAlerts } from "../common/untyped";
import { DisabledAction, PageBar, Panel, StatRow } from "../common/ui";
import { LedgerStatusTable } from "./LedgerStatus";

type AuditLogEntry = Bc["schemas"]["AuditLogEntry"];
const LIMIT = 50;
const CATEGORIES = Object.keys(AUDIT_CATEGORY_LABEL) as AuditCategory[];
const timeFmt = new Intl.DateTimeFormat("vi-VN", { timeZone: "Asia/Ho_Chi_Minh", hour: "2-digit", minute: "2-digit", second: "2-digit", hour12: false });

/** Ngày hôm nay theo giờ Việt Nam, dạng YYYY-MM-DD. */
export function todayVn(now: Date): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone: "Asia/Ho_Chi_Minh" }).format(now);
}

/** Khoảng thời gian một ngày theo giờ Việt Nam (+07:00). */
export function dayRange(day: string): { occurred_from: string; occurred_to: string } {
  return { occurred_from: `${day}T00:00:00+07:00`, occurred_to: `${day}T23:59:59+07:00` };
}

function useAuditFilters() {
  const p = useSearchParams();
  const router = useRouter();
  const pathname = usePathname();
  const catRaw = p?.get("nhom") ?? "";
  const dayRaw = p?.get("ngay") ?? "";
  const f = {
    category: (CATEGORIES as string[]).includes(catRaw) ? (catRaw as AuditCategory) : ("" as const),
    day: /^\d{4}-\d{2}-\d{2}$/.test(dayRaw) ? dayRaw : todayVn(new Date()),
  };
  const update = (patch: Partial<typeof f>) => {
    const n = { ...f, ...patch };
    const q = new URLSearchParams();
    if (n.category) q.set("nhom", n.category);
    if (n.day) q.set("ngay", n.day);
    router.replace(`${pathname}?${q.toString()}`, { scroll: false });
  };
  return { f, update };
}

function anchorCell(e: AuditLogEntry) {
  if (!e.anchor) return <span className="a-sub">Không cần ghi mốc</span>;
  const v = anchorDisplay(e.anchor);
  if (v.kind === "none") return <span className="a-sub">—</span>;
  return (
    <span className="a-cell2">
      <Badge tone={v.kind === "confirmed" ? "ok" : "w"}>{v.text}</Badge>
      {v.networkLabel ? <span className="a-cell2__sub">{v.networkLabel}</span> : null}
    </span>
  );
}

const COLUMNS: Column<AuditLogEntry>[] = [
  { key: "time", header: "Thời gian", render: (e) => <span className="tn">{e.occurred_at ? timeFmt.format(new Date(e.occurred_at)) : "—"}</span> },
  { key: "actor", header: "Người dùng", render: (e) => e.actor_label ?? (e.actor_kind === "unknown" ? "Không xác định" : "—") },
  {
    key: "action",
    header: "Hành động",
    render: (e) => (
      <span className="a-cell2">
        <span>{e.action_label ?? e.action_code}</span>
        {e.is_sensitive ? <span className="a-cell2__sub a-text-w">Thao tác nhạy cảm</span> : null}
      </span>
    ),
  },
  { key: "target", header: "Đối tượng", render: (e) => <span className="mono">{e.target_label ?? "—"}</span> },
  { key: "ip", header: "IP", render: (e) => <span className="mono">{e.client_ip ?? "—"}</span> },
  { key: "result", header: "Kết quả", render: (e) => (e.result ? <Badge tone={AUDIT_RESULT_VIEW[e.result].tone}>{AUDIT_RESULT_VIEW[e.result].label}</Badge> : "—") },
  { key: "anchor", header: "Ghi mốc sổ cái", render: anchorCell },
];

function Summary({ day }: { day: string }) {
  const q = useQuery({ queryKey: ["admin", "audit-summary", day], queryFn: () => unwrap(api.blockchain.GET("/admin/audit-logs/summary", { params: { query: { day } } })) });
  const s = q.data?.data;
  return (
    <StatRow
      label="Tổng hợp nhật ký trong ngày"
      items={[
        { label: "Sự kiện trong ngày", value: formatInt(s?.event_count) },
        { label: "Đăng nhập thất bại", value: formatInt(s?.failed_login_count), tone: (s?.failed_login_count ?? 0) > 0 ? "w" : undefined },
        { label: "Cảnh báo bất thường", value: formatInt(s?.anomaly_alert_count), tone: (s?.anomaly_alert_count ?? 0) > 0 ? "e" : undefined },
        { label: "Thao tác nhạy cảm", value: formatInt(s?.sensitive_action_count) },
      ]}
    />
  );
}

function SecurityAlerts() {
  const q = useQuery({ queryKey: ["admin", "security-alerts"], queryFn: () => unwrap(api.blockchain.GET("/admin/audit-logs/security-alerts")) });
  return (
    <Panel title="Cảnh báo bảo mật" id="a-al-alerts">
      <div className="a-pad">
        <QueryBlock
          query={q}
          blockName="Cảnh báo bảo mật"
          forbiddenWhat="xem cảnh báo bảo mật"
          isEmpty={(d) => parseSecurityAlerts(d.data).length === 0}
          empty={{ title: "Không có cảnh báo bảo mật", reason: "Chưa ghi nhận hành vi bất thường nào." }}
        >
          {(d) => (
            <ul className="a-alerts">
              {parseSecurityAlerts(d.data).map((a) => (
                <li key={a.id} className={`a-alerts__row a-alerts__row--${a.severity}`}>
                  <p className="a-alerts__title">{a.title}</p>
                  {a.detail ? <p className="a-sub">{a.detail}</p> : null}
                  {a.occurredAt ? <p className="a-sub tn">{formatDateTime(a.occurredAt)}</p> : null}
                </li>
              ))}
            </ul>
          )}
        </QueryBlock>
        {/* docs/07 cuối mục 3: chưa có endpoint xác nhận đã xử lý cảnh báo bảo mật. */}
      </div>
    </Panel>
  );
}

/** A-10 Nhật ký kiểm toán và bảo mật — theo AuditLog.dc.html. Chỉ đọc; nhật ký bất biến. */
export function AuditLogPage() {
  const { f, update } = useAuditFilters();
  const q = useInfiniteQuery({
    queryKey: ["admin", "audit-logs", f],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam }) =>
      unwrap(
        api.blockchain.GET("/admin/audit-logs", {
          params: { query: { ...(f.category ? { category: [f.category] } : {}), ...dayRange(f.day), limit: LIMIT, ...(pageParam ? { cursor: pageParam } : {}) } },
        }),
      ),
    getNextPageParam: (last) => last.meta?.next_cursor ?? undefined,
  });
  const rows = q.data?.pages.flatMap((p) => p.data ?? []);
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Nhật ký bất biến: không ai sửa hay xoá được, kể cả quản trị hệ thống.</p>}
        actions={<DisabledAction label="Xuất nhật ký" reason="Lược đồ yêu cầu xuất nhật ký chưa chốt trong đặc tả API." />}
      />
      <Summary day={f.day} />
      <div className="a-cases">
        <section className="cd a-block" aria-label="Nhật ký sự kiện">
          <div className="a-filters">
            <label className="sr-only" htmlFor="a-al-cat">
              Nhóm hành động
            </label>
            <select id="a-al-cat" className="field__control field__control--dense" value={f.category} onChange={(e) => update({ category: e.target.value as AuditCategory | "" })}>
              <option value="">Tất cả hành động</option>
              {CATEGORIES.map((c) => (
                <option key={c} value={c}>
                  {AUDIT_CATEGORY_LABEL[c]}
                </option>
              ))}
            </select>
            <label className="sr-only" htmlFor="a-al-day">
              Ngày
            </label>
            <input id="a-al-day" type="date" className="field__control field__control--dense" value={f.day} onChange={(e) => update({ day: e.target.value })} />
          </div>
          <DataTable
            caption="Nhật ký kiểm toán"
            columns={COLUMNS}
            rows={rows}
            rowKey={(e) => e.id ?? `${e.occurred_at}-${e.action_code}`}
            isLoading={q.isPending}
            error={q.isError ? errorMessage(q.error) : null}
            onRetry={() => void q.refetch()}
            unitLabel="sự kiện"
            dense
            empty={{ title: "Không có sự kiện trong ngày đã chọn", reason: "Thử chọn ngày khác hoặc bỏ lọc nhóm hành động." }}
          />
          {q.hasNextPage ? (
            <div className="table__foot">
              <Button variant="secondary" size="sm" disabled={q.isFetchingNextPage} onClick={() => void q.fetchNextPage()}>
                {q.isFetchingNextPage ? "Đang tải…" : "Xem thêm sự kiện"}
              </Button>
            </div>
          ) : null}
        </section>
        <div className="a-cases__side">
          <SecurityAlerts />
          <Panel title="Ghi nhật ký bất biến — ba lớp sổ cái" id="a-al-ledger">
            <div className="a-pad">
              <p className="a-hint">
                Mọi thao tác duyệt, từ chối hồ sơ và thay đổi dữ liệu pháp lý đều ghi mốc, không thể tắt. Sổ cái không khả dụng thì bản ghi nằm chờ, nghiệp vụ vẫn
                chạy.
              </p>
              <LedgerStatusTable />
            </div>
          </Panel>
        </div>
      </div>
    </>
  );
}
