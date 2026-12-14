"use client";

import { useInfiniteQuery, useQuery } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components as Bc } from "@/api/generated/blockchain-service";
import { Badge, Button, DataTable, type Column } from "@/design";
import { formatInt } from "@/lib/format";
import { ANCHOR_PENDING_TEXT, anchorDisplay } from "../common/anchor";
import { AUDIT_CATEGORY_LABEL, AUDIT_RESULT_VIEW, NETWORK_LABEL, type AnchorNetwork, type AuditCategory } from "../common/labels";
import { PageBar, Panel, StatRow } from "../common/ui";
import { ACTOR_KINDS, ACTOR_KIND_LABEL, auditTextQuery, clientIpError, isActorKind, type ActorKind } from "./auditFilters";
import { SecurityAlerts } from "./SecurityAlerts";
import { LedgerStatusTable } from "./LedgerStatus";
import { actorDisplay } from "../common/actor";

type AuditLogEntry = Bc["schemas"]["AuditLogEntry"];
const LIMIT = 50;
const CATEGORIES = Object.keys(AUDIT_CATEGORY_LABEL) as AuditCategory[];
const NETWORKS = Object.keys(NETWORK_LABEL) as AnchorNetwork[];
type AnchorFilter = "" | "pending" | "anchored";
const ANCHOR_FILTER_LABEL: Readonly<Record<Exclude<AnchorFilter, "">, string>> = { pending: "Đang chờ ghi mốc", anchored: "Đã vào lô ghi mốc" };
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
  const netRaw = p?.get("lop") ?? "";
  const ancRaw = p?.get("ghi_moc") ?? "";
  const actorRaw = p?.get("nguoi") ?? "";
  const f = {
    category: (CATEGORIES as string[]).includes(catRaw) ? (catRaw as AuditCategory) : ("" as const),
    day: /^\d{4}-\d{2}-\d{2}$/.test(dayRaw) ? dayRaw : todayVn(new Date()),
    network: (NETWORKS as string[]).includes(netRaw) ? (netRaw as AnchorNetwork) : ("" as const),
    anchor: (ancRaw === "pending" || ancRaw === "anchored" ? ancRaw : "") as AnchorFilter,
    target: p?.get("doi_tuong") ?? "",
    actor: (isActorKind(actorRaw) ? actorRaw : "") as ActorKind | "",
    ip: p?.get("ip") ?? "",
  };
  const update = (patch: Partial<typeof f>) => {
    const n = { ...f, ...patch };
    const q = new URLSearchParams();
    if (n.category) q.set("nhom", n.category);
    if (n.day) q.set("ngay", n.day);
    if (n.network) q.set("lop", n.network);
    if (n.anchor) q.set("ghi_moc", n.anchor);
    if (n.target.trim()) q.set("doi_tuong", n.target.trim());
    if (n.actor) q.set("nguoi", n.actor);
    if (n.ip.trim()) q.set("ip", n.ip.trim());
    router.replace(`${pathname}?${q.toString()}`, { scroll: false });
  };
  return { f, update };
}

/** Cột ghi mốc: not_applicable là không thuộc diện; thuộc diện mà chưa vào lô là "đang chờ ghi mốc", không mã giả. */
function anchorCell(e: AuditLogEntry) {
  if (e.anchor_status === "not_applicable" || (!e.anchor && !e.anchor_status)) return <span className="a-sub">Không cần ghi mốc</span>;
  if (!e.anchor) return <Badge tone="w">{ANCHOR_PENDING_TEXT}</Badge>;
  const v = anchorDisplay(e.anchor);
  if (v.kind === "none") return <span className="a-sub">—</span>;
  return (
    <span className="a-cell2">
      <Badge tone={v.kind === "confirmed" ? "ok" : v.kind === "unknown" ? "m" : "w"}>{v.kind === "unknown" ? "Chưa đọc được lô" : v.text}</Badge>
      {v.kind !== "unknown" && v.networkLabel ? <span className="a-cell2__sub">{v.networkLabel}</span> : null}
    </span>
  );
}

const COLUMNS: Column<AuditLogEntry>[] = [
  { key: "time", header: "Thời gian", render: (e) => <span className="tn">{e.occurred_at ? timeFmt.format(new Date(e.occurred_at)) : "—"}</span> },
  { key: "actor", header: "Người dùng", render: (e) => (e.actor_label || e.actor_kind ? actorDisplay(e) : "—") },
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

/** A-10 Nhật ký kiểm toán và bảo mật — theo AuditLog.dc.html. Chỉ đọc; nhật ký bất biến. */
export function AuditLogPage() {
  const { f, update } = useAuditFilters();
  const [draftTarget, setDraftTarget] = useState(f.target);
  const [draftIp, setDraftIp] = useState(f.ip);
  const [ipTouched, setIpTouched] = useState(false);
  const ipError = clientIpError(draftIp);
  function applyText(e: FormEvent): void {
    e.preventDefault();
    setIpTouched(true);
    if (!ipError) update({ target: draftTarget, ip: draftIp });
  }
  const q = useInfiniteQuery({
    queryKey: ["admin", "audit-logs", f],
    initialPageParam: undefined as string | undefined,
    queryFn: ({ pageParam }) =>
      unwrap(
        api.blockchain.GET("/admin/audit-logs", {
          params: {
            query: {
              ...(f.category ? { category: [f.category] } : {}),
              ...(f.network ? { network: f.network } : {}),
              ...(f.anchor ? { anchor_status: f.anchor } : {}),
              ...auditTextQuery(f),
              ...dayRange(f.day),
              limit: LIMIT,
              ...(pageParam ? { cursor: pageParam } : {}),
            },
          },
        }),
      ),
    getNextPageParam: (last) => last.meta?.next_cursor ?? undefined,
  });
  const rows = q.data?.pages.flatMap((p) => p.data ?? []);
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Nhật ký bất biến: không ai sửa hay xoá được, kể cả quản trị hệ thống.</p>}
        // CẦN CHỐT: CC-180 (T2.3c-AUDIT-EXPORT) — tuyến POST /admin/audit-logs/export chưa mở tới khi có kênh
        // sang reporting-service; ẩn nút "Xuất nhật ký" của artboard, không kết xuất trực tiếp bỏ qua phê duyệt.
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
            <label className="sr-only" htmlFor="a-al-net">
              Lớp sổ cái
            </label>
            <select id="a-al-net" className="field__control field__control--dense" value={f.network} onChange={(e) => update({ network: e.target.value as AnchorNetwork | "" })}>
              <option value="">Mọi lớp sổ cái</option>
              {NETWORKS.map((n) => (
                <option key={n} value={n}>
                  {NETWORK_LABEL[n]}
                </option>
              ))}
            </select>
            <label className="sr-only" htmlFor="a-al-anchor">
              Trạng thái ghi mốc
            </label>
            <select id="a-al-anchor" className="field__control field__control--dense" value={f.anchor} onChange={(e) => update({ anchor: e.target.value as AnchorFilter })}>
              <option value="">Mọi trạng thái ghi mốc</option>
              {(Object.keys(ANCHOR_FILTER_LABEL) as Exclude<AnchorFilter, "">[]).map((k) => (
                <option key={k} value={k}>
                  {ANCHOR_FILTER_LABEL[k]}
                </option>
              ))}
            </select>
            <label className="sr-only" htmlFor="a-al-actor">
              Loại người thực hiện
            </label>
            <select id="a-al-actor" className="field__control field__control--dense" value={f.actor} onChange={(e) => update({ actor: e.target.value as ActorKind | "" })}>
              <option value="">Mọi người thực hiện</option>
              {ACTOR_KINDS.map((k) => (
                <option key={k} value={k}>
                  {ACTOR_KIND_LABEL[k]}
                </option>
              ))}
            </select>
          </div>
          <form className="a-filters a-filters--sub" role="search" aria-label="Lọc theo đối tượng và địa chỉ IP" onSubmit={applyText} noValidate>
            <label className="sr-only" htmlFor="a-al-target">
              Mã đối tượng
            </label>
            <input
              id="a-al-target"
              className="field__control field__control--dense"
              placeholder="Mã đối tượng, ví dụ mã hồ sơ"
              value={draftTarget}
              onChange={(e) => setDraftTarget(e.target.value)}
            />
            <span className="a-filters__field">
              <label className="sr-only" htmlFor="a-al-ip">
                Địa chỉ IP hoặc dải CIDR
              </label>
              <input
                id="a-al-ip"
                className="field__control field__control--dense mono"
                placeholder="IP hoặc dải, ví dụ 10.80.12.0/24"
                value={draftIp}
                inputMode="text"
                autoComplete="off"
                spellCheck={false}
                aria-invalid={ipTouched && ipError !== null}
                aria-describedby={ipTouched && ipError ? "a-al-ip-err" : undefined}
                onChange={(e) => setDraftIp(e.target.value)}
                onBlur={() => setIpTouched(true)}
              />
              {ipTouched && ipError ? (
                <span id="a-al-ip-err" className="field__error" role="alert">
                  {ipError}
                </span>
              ) : null}
            </span>
            <Button type="submit" variant="secondary" size="sm">
              Lọc
            </Button>
          </form>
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
            empty={{
              title: "Không có sự kiện khớp bộ lọc",
              reason: "Thử chọn ngày khác hoặc bỏ lọc nhóm hành động, người thực hiện, đối tượng, địa chỉ IP, lớp sổ cái, trạng thái ghi mốc.",
            }}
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
