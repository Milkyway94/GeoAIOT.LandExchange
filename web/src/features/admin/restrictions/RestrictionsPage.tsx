"use client";

import { keepPreviousData, useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable, Pagination, Tabs, type Column } from "@/design";
import { formatDate, formatDateTime, formatInt } from "@/lib/format";
import { UnitName } from "../common/UnitName";
import type { ParcelRestriction } from "../common/decisions";
import {
  RESTRICTION_SOURCE_LABEL,
  RESTRICTION_SOURCES,
  RESTRICTION_STATUS_VIEW,
  RESTRICTION_TYPE_LABEL,
  RESTRICTION_TYPES,
  type RestrictionSource,
  type RestrictionStatus,
  type RestrictionType,
} from "../common/labels";
import { useCan } from "../common/useCan";
import { PageBar, Panel, StatRow } from "../common/ui";
import { CreateRestrictionDialog, ReleaseDialog, type CreateResult } from "./RestrictionDialogs";

const PAGE_SIZE = 20;
type TypeTab = "all" | RestrictionType;
type StatusFilter = "effective" | "ended" | "all";

const STATUS_FILTER: Readonly<Record<StatusFilter, RestrictionStatus[] | undefined>> = {
  effective: ["active", "expiring", "pending_review"],
  // "Đã hết hiệu lực" gồm cả văn bản hết hạn chờ xác nhận gỡ và văn bản đã gỡ.
  ended: ["expired", "released"],
  all: undefined,
};

/** Nguồn ứng với đầu nối nào trong integration_endpoint (db/land_parcel V001). Nguồn khác chưa có đầu nối. */
const SOURCE_CONNECTOR: Partial<Record<RestrictionSource, string>> = { ilis_sync: "ilis", court_manual: "court" };

function useRestrictionFilters() {
  const p = useSearchParams();
  const router = useRouter();
  const pathname = usePathname();
  const tab: TypeTab = (RESTRICTION_TYPES as readonly string[]).includes(p?.get("loai") ?? "") ? (p?.get("loai") as RestrictionType) : "all";
  const statusRaw = p?.get("trang_thai");
  const status: StatusFilter = statusRaw === "ended" || statusRaw === "all" ? statusRaw : "effective";
  const srcRaw = p?.get("nguon") ?? "";
  const source: RestrictionSource | "" = (RESTRICTION_SOURCES as readonly string[]).includes(srcRaw) ? (srcRaw as RestrictionSource) : "";
  const parcel = p?.get("thua") ?? "";
  const docNo = p?.get("so_vb") ?? "";
  const page = Math.max(1, Number(p?.get("trang")) || 1);
  const update = (patch: Partial<{ tab: TypeTab; status: StatusFilter; source: RestrictionSource | ""; parcel: string; docNo: string; page: number }>) => {
    const next = { tab, status, source, parcel, docNo, page: 1, ...patch };
    const q = new URLSearchParams();
    if (next.tab !== "all") q.set("loai", next.tab);
    if (next.status !== "effective") q.set("trang_thai", next.status);
    if (next.source) q.set("nguon", next.source);
    if (next.parcel) q.set("thua", next.parcel);
    if (next.docNo) q.set("so_vb", next.docNo);
    if (next.page > 1) q.set("trang", String(next.page));
    const s = q.toString();
    router.replace(`${pathname}${s ? `?${s}` : ""}`, { scroll: false });
  };
  return { tab, status, source, parcel, docNo, page, update };
}

function columns(canRelease: boolean, onRelease: (r: ParcelRestriction) => void): Column<ParcelRestriction>[] {
  const cols: Column<ParcelRestriction>[] = [
    { key: "doc", header: "Số văn bản", render: (r) => <span className="mono">{r.document_no}</span> },
    { key: "type", header: "Loại", render: (r) => RESTRICTION_TYPE_LABEL[r.restriction_type] },
    { key: "auth", header: "Cơ quan ban hành", render: (r) => r.issuing_authority },
    {
      key: "parcel",
      header: "Thửa đất",
      render: (r) => (
        <span className="a-cell2">
          <span className="mono">{r.parcel?.parcel_code ?? "—"}</span>
          <span className="a-cell2__sub"><UnitName unit={r.parcel?.admin_unit} /></span>
        </span>
      ),
    },
    { key: "from", header: "Hiệu lực", render: (r) => <span className="tn">{formatDate(r.effective_from)}</span> },
    { key: "to", header: "Đến", render: (r) => <span className="tn">{r.effective_to ? formatDate(r.effective_to) : (r.effective_to_note ?? "Chưa xác định")}</span> },
    {
      key: "status",
      header: "Trạng thái",
      render: (r) => (
        <Badge tone={r.impact === "partial_limit" && r.status === "active" ? "w" : RESTRICTION_STATUS_VIEW[r.status].tone}>
          {r.impact === "partial_limit" && r.status === "active" ? "Hạn chế một phần" : RESTRICTION_STATUS_VIEW[r.status].label}
        </Badge>
      ),
    },
  ];
  if (canRelease) {
    cols.push({
      key: "act",
      header: "Hành động",
      render: (r) =>
        r.status === "released" ? (
          "—"
        ) : (
          <Button variant="secondary" size="sm" onClick={() => onRelease(r)}>
            Gỡ chặn
          </Button>
        ),
    });
  }
  return cols;
}

function SourcesPanel({ bySource }: { bySource: Record<string, number> | undefined }) {
  const integrations = useQuery({ queryKey: ["admin", "integrations"], queryFn: () => unwrap(api.integration.GET("/admin/integrations")) });
  const conn = (s: RestrictionSource) => {
    const code = SOURCE_CONNECTOR[s];
    return code ? integrations.data?.data?.find((i) => i.code === code) : undefined;
  };
  const court = conn("court_manual");
  return (
    <Panel title="Nguồn tiếp nhận" id="a-r-sources">
      <div className="a-pad">
        <p className="a-hint">Văn bản ngăn chặn đến từ nhiều nguồn. Nguồn nào chưa nối thì cán bộ phải nhập tay kèm bản scan.</p>
        <ul className="a-sources">
          {RESTRICTION_SOURCES.map((s) => {
            const c = conn(s);
            return (
              <li key={s} className="a-sources__row">
                <span>
                  <span className="a-sources__name">{RESTRICTION_SOURCE_LABEL[s]}</span>
                  <span className="a-sources__meta">
                    {c
                      ? c.status === "not_connected"
                        ? "Chưa nối — nhập tay từ văn bản giấy"
                        : `Đầu nối ${c.name ?? c.code}: ${c.status === "healthy" ? "hoạt động" : c.status === "degraded" ? "chậm" : "gián đoạn"}${c.last_sync_at ? ` · ${formatDateTime(c.last_sync_at)}` : ""}`
                      : "Chưa có nguồn trạng thái đầu nối"}
                  </span>
                </span>
                <span className="tn a-sources__n">{bySource && bySource[s] !== undefined ? `${formatInt(bySource[s])} VB` : "—"}</span>
              </li>
            );
          })}
        </ul>
        {court?.status === "not_connected" ? (
          <p className="a-warn">
            Nguồn Toà án chưa liên thông là rủi ro lớn nhất: bản án hoặc quyết định áp dụng biện pháp khẩn cấp có thể chưa kịp cập nhật khi hồ sơ đã sang bước
            công chứng.
          </p>
        ) : null}
      </div>
    </Panel>
  );
}

function ImpactPanel() {
  return (
    <Panel title="Tác động lên Điều 55" id="a-r-impact" mock={false}>
      <div className="a-pad a-stack">
        <div>
          <p className="a55__name">Khoản 3 Điều 55 — quyền sử dụng đất không bị kê biên, không bị áp dụng biện pháp khác để bảo đảm thi hành án</p>
          <p className="a55__src">Xác định theo văn bản kê biên, ngăn chặn của Cơ quan Thi hành án dân sự và Toà án</p>
        </div>
        <div className="a55__supp">
          <p className="lb">Tác động lên kiểm bổ sung — không thuộc Điều 55</p>
          <p className="a55__name">Không bị hạn chế quyền</p>
          <p className="a55__src">
            Xác định theo đăng ký thế chấp, lớp quy hoạch thu hồi và quyết định hạn chế quyền của cơ quan có thẩm quyền. Không dẫn làm khoản của Điều 55 trong văn
            bản từ chối.
          </p>
        </div>
        <p className="a-hint">Khi có văn bản mới, hệ thống tự đánh dấu thửa đất và tạm dừng mọi hồ sơ đang mở liên quan, thay vì chờ cán bộ phát hiện.</p>
      </div>
    </Panel>
  );
}

function ExpiringPanel() {
  const q = useQuery({
    queryKey: ["admin", "restrictions", "expiring"],
    queryFn: () => unwrap(api.landParcel.GET("/admin/restrictions", { params: { query: { expiring_within_days: 30, page_size: 3 } } })),
  });
  return (
    <Panel title="Sắp hết hiệu lực" id="a-r-expiring">
      <div className="a-pad">
        <QueryBlock
          query={q}
          blockName="Văn bản sắp hết hiệu lực"
          isEmpty={(d) => (d.data ?? []).length === 0}
          empty={{ title: "Không có văn bản hết hiệu lực trong 30 ngày tới", reason: "Danh sách tính trong phạm vi dữ liệu của bạn." }}
        >
          {(d) => (
            <>
              <ul className="a-list">
                {(d.data ?? []).map((r) => (
                  <li key={r.id} className="a-sources__row">
                    <span>
                      <span className="mono">{r.document_no}</span>
                      <span className="a-sources__meta tn">Hết hạn {formatDate(r.effective_to)}</span>
                    </span>
                    <Badge tone="w">Cần rà</Badge>
                  </li>
                ))}
              </ul>
              {(d.meta?.total_items ?? 0) > (d.data ?? []).length ? (
                <p className="a-hint tn">{formatInt((d.meta?.total_items ?? 0) - (d.data ?? []).length)} văn bản khác hết hiệu lực trong 30 ngày tới.</p>
              ) : null}
              <p className="a-hint">Hết hiệu lực không tự gỡ chặn — cán bộ phải xác nhận trước khi thửa đất được giao dịch lại.</p>
            </>
          )}
        </QueryBlock>
      </div>
    </Panel>
  );
}

/** A-05 Ngăn chặn và hạn chế quyền — theo Restrictions.dc.html. */
export function RestrictionsPage() {
  const f = useRestrictionFilters();
  const can = useCan();
  const [searchBy, setSearchBy] = useState<"doc" | "parcel">(f.parcel && !f.docNo ? "parcel" : "doc");
  const [draft, setDraft] = useState(f.docNo || f.parcel);
  const [creating, setCreating] = useState<RestrictionSource | null>(null);
  const [releasing, setReleasing] = useState<ParcelRestriction | null>(null);
  const [created, setCreated] = useState<CreateResult | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const query = useQuery({
    queryKey: ["admin", "restrictions", f.tab, f.status, f.source, f.parcel, f.docNo, f.page],
    queryFn: () =>
      unwrap(
        api.landParcel.GET("/admin/restrictions", {
          params: {
            query: {
              ...(f.tab !== "all" ? { restriction_type: [f.tab] } : {}),
              ...(STATUS_FILTER[f.status] ? { status: STATUS_FILTER[f.status] } : {}),
              ...(f.source ? { source: [f.source] } : {}),
              ...(f.parcel ? { parcel_code: f.parcel } : {}),
              ...(f.docNo ? { document_no: f.docNo } : {}),
              page: f.page,
              page_size: PAGE_SIZE,
            },
          },
        }),
      ),
    placeholderData: keepPreviousData,
  });
  const meta = query.data?.meta;
  const suspended = created?.side_effects?.suspended_cases ?? [];

  function search(e: FormEvent): void {
    e.preventDefault();
    const v = draft.trim();
    f.update(searchBy === "doc" ? { docNo: v, parcel: "" } : { parcel: v, docNo: "" });
  }

  return (
    <>
      <PageBar
        lead={<p className="a-sub">Căn cứ xác định khoản 3 Điều 55 Luật Kinh doanh bất động sản 2023 và kiểm bổ sung về hạn chế quyền</p>}
        actions={
          can("restriction.create") ? (
            <>
              <Button variant="secondary" size="sm" onClick={() => setCreating("court_manual")}>
                Nhập từ văn bản giấy
              </Button>
              <Button size="sm" onClick={() => setCreating("enforcement_agency")}>
                Ghi nhận văn bản
              </Button>
            </>
          ) : null
        }
      />
      {suspended.length > 0 ? (
        <div className="cd cd--alert-err a-alert" role="alert">
          <div>
            <p className="a-alert__title">{formatInt(suspended.length)} hồ sơ đang mở có thửa đất vừa bị ngăn chặn</p>
            <p>Hệ thống đã tự tạm dừng các hồ sơ này và gửi thông báo cho cán bộ phụ trách.</p>
            <p className="tn">
              {suspended.map((c, i) => (
                <span key={c}>
                  {i > 0 ? ", " : ""}
                  <Link className="mono a-link" href={`/admin/ho-so/${encodeURIComponent(c)}`}>
                    {c}
                  </Link>
                </span>
              ))}
            </p>
          </div>
          <Button variant="secondary" size="sm" onClick={() => setCreated(null)}>
            Đóng
          </Button>
        </div>
      ) : null}
      {message ? (
        <div className="cd a-outcome" role="status">
          <p>{message}</p>
          <Button variant="secondary" size="sm" onClick={() => setMessage(null)}>
            Đóng thông báo
          </Button>
        </div>
      ) : null}
      <StatRow
        label="Số liệu văn bản ngăn chặn"
        items={[
          { label: "Văn bản đang hiệu lực", value: formatInt(meta?.active_count) },
          { label: "Thửa đất bị ảnh hưởng", value: formatInt(meta?.affected_parcel_count) },
          { label: "Mới nhận 7 ngày qua", value: formatInt(meta?.new_last_7d) },
          { label: "Sắp hết hiệu lực 30 ngày", value: formatInt(meta?.expiring_in_30d), tone: (meta?.expiring_in_30d ?? 0) > 0 ? "w" : undefined },
        ]}
      />
      <div className="a-cases">
        <section className="cd a-block" aria-label="Danh sách văn bản ngăn chặn">
          <div className="a-block__head a-block__head--tabs">
            <Tabs<TypeTab>
              items={[
                { key: "all" as TypeTab, label: "Tất cả", count: meta?.active_count },
                // by_type đếm văn bản đang hiệu lực; loại vắng mặt hiểu là 0 (RestrictionListMeta).
                ...RESTRICTION_TYPES.map((t) => ({ key: t as TypeTab, label: RESTRICTION_TYPE_LABEL[t], count: meta?.by_type ? (meta.by_type[t] ?? 0) : undefined })),
              ]}
              value={f.tab}
              onChange={(tab) => f.update({ tab })}
              label="Loại văn bản"
              idPrefix="a-restr"
              variant="chip"
            />
          </div>
          <form className="a-filters" role="search" onSubmit={search}>
            <label className="sr-only" htmlFor="a-r-by">
              Tìm theo
            </label>
            <select id="a-r-by" className="field__control field__control--dense" value={searchBy} onChange={(e) => setSearchBy(e.target.value as "doc" | "parcel")}>
              <option value="doc">Số văn bản</option>
              <option value="parcel">Mã thửa đất</option>
            </select>
            <label className="sr-only" htmlFor="a-r-q">
              {searchBy === "doc" ? "Số văn bản" : "Mã thửa đất"}
            </label>
            <input
              id="a-r-q"
              className="field__control field__control--dense a-filters__q"
              placeholder={searchBy === "doc" ? "Số văn bản, khớp một phần" : "Mã thửa đất"}
              value={draft}
              onChange={(e) => setDraft(e.target.value)}
            />
            <label className="sr-only" htmlFor="a-r-src">
              Nguồn
            </label>
            <select id="a-r-src" className="field__control field__control--dense" value={f.source} onChange={(e) => f.update({ source: e.target.value as RestrictionSource | "" })}>
              <option value="">Tất cả nguồn</option>
              {RESTRICTION_SOURCES.map((s) => (
                <option key={s} value={s}>
                  {RESTRICTION_SOURCE_LABEL[s]}
                </option>
              ))}
            </select>
            <label className="sr-only" htmlFor="a-r-status">
              Hiệu lực
            </label>
            <select id="a-r-status" className="field__control field__control--dense" value={f.status} onChange={(e) => f.update({ status: e.target.value as StatusFilter })}>
              <option value="effective">Đang hiệu lực</option>
              <option value="ended">Đã hết hiệu lực</option>
              <option value="all">Tất cả</option>
            </select>
            <Button type="submit" variant="secondary" size="sm">
              Tìm
            </Button>
          </form>
          <div id="a-restr-panel" role="tabpanel" aria-labelledby={`a-restr-tab-${f.tab}`}>
            <DataTable
              caption="Văn bản ngăn chặn và hạn chế quyền"
              columns={columns(can("restriction.release"), setReleasing)}
              rows={query.data?.data}
              rowKey={(r) => r.id}
              isLoading={query.isPending}
              error={query.isError ? errorMessage(query.error) : null}
              onRetry={() => void query.refetch()}
              totalItems={meta?.total_items}
              unitLabel="văn bản"
              dense
              empty={{ title: "Không có văn bản khớp bộ lọc", reason: "Thử đổi loại văn bản, nguồn hoặc trạng thái hiệu lực." }}
            />
            <Pagination page={f.page} totalPages={meta?.total_pages ?? 1} onChange={(page) => f.update({ page })} />
          </div>
        </section>
        <div className="a-cases__side">
          <SourcesPanel bySource={meta?.by_source} />
          <ImpactPanel />
          <ExpiringPanel />
        </div>
      </div>
      {creating ? (
        <CreateRestrictionDialog
          initialSource={creating}
          onClose={() => setCreating(null)}
          onDone={(r) => {
            setCreating(null);
            setCreated(r ?? null);
            setMessage(`Đã ghi nhận văn bản ${r?.document_no ?? ""}. Thửa đất được đánh dấu theo mức tác động của văn bản.`);
          }}
        />
      ) : null}
      {releasing ? (
        <ReleaseDialog
          restriction={releasing}
          onClose={() => setReleasing(null)}
          onDone={(msg) => {
            setReleasing(null);
            setMessage(msg);
          }}
        />
      ) : null}
    </>
  );
}
