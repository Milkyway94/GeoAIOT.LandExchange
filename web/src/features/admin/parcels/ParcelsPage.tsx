"use client";

import { keepPreviousData, useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components as Lp } from "@/api/generated/land-parcel-service";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable, Pagination, type Column } from "@/design";
import { ARTICLE55_LABELS, ARTICLE55_ORDER } from "@/design/status/article55";
import { useLandTypes } from "@/features/public/catalog/catalogs";
import { useOfficerAdminUnits } from "../common/adminUnits";
import { formatArea, formatDateTime, formatInt } from "@/lib/format";
import { UnitName } from "../common/UnitName";
import { CERT_STATUS_VIEW, SYNC_STATUS_VIEW, type ParcelSyncStatus } from "../common/labels";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel, StatRow } from "../common/ui";
import { RunSyncButton } from "../integrations/SyncJobs";

/** Hàng đợi lỗi đồng bộ của đầu nối iLIS ở A-11 (bộ lọc trên URL). */
export const SYNC_QUEUE_HREF = "/admin/tich-hop?dau_noi=ilis#hang-doi";

type AdminParcel = Lp["schemas"]["AdminParcel"];
const PAGE_SIZE = 20;
const MISMATCHED: ParcelSyncStatus[] = ["mismatched_owner", "mismatched_area", "mismatched_address"];

function useParcelFilters() {
  const p = useSearchParams();
  const router = useRouter();
  const pathname = usePathname();
  const syncRaw = p?.get("ilis") ?? "";
  const f = {
    q: p?.get("q") ?? "",
    unit: p?.get("dia_ban") ?? "",
    landType: p?.get("loai_dat") ?? "",
    sync: (Object.keys(SYNC_STATUS_VIEW) as string[]).includes(syncRaw) ? (syncRaw as ParcelSyncStatus) : ("" as const),
    page: Math.max(1, Number(p?.get("trang")) || 1),
  };
  const update = (patch: Partial<typeof f>) => {
    const n = { ...f, page: 1, ...patch };
    const q = new URLSearchParams();
    if (n.q) q.set("q", n.q);
    if (n.unit) q.set("dia_ban", n.unit);
    if (n.landType) q.set("loai_dat", n.landType);
    if (n.sync) q.set("ilis", n.sync);
    if (n.page > 1) q.set("trang", String(n.page));
    const s = q.toString();
    router.replace(`${pathname}${s ? `?${s}` : ""}`, { scroll: false });
  };
  return { f, update };
}

/** Đếm theo bộ lọc bằng total_items của GET /admin/parcels (page_size 1), không cần endpoint tổng hợp riêng. */
function useParcelCount(key: string, sync?: ParcelSyncStatus[]) {
  return useQuery({
    queryKey: ["admin", "parcels", "count", key],
    queryFn: async () =>
      (await unwrap(api.landParcel.GET("/admin/parcels", { params: { query: { page_size: 1, ...(sync ? { sync_status: sync } : {}) } } }))).meta?.total_items ?? null,
  });
}

function Stats() {
  const total = useParcelCount("total");
  const syncing = useParcelCount("syncing", ["syncing"]);
  const errors = useParcelCount("mismatch", MISMATCHED);
  const dash = useQuery({ queryKey: ["admin", "dashboard"], queryFn: () => unwrap(api.reporting.GET("/admin/dashboard")) });
  const digitized = dash.data?.data?.digitization?.digitized_parcel_count ?? null;
  return (
    <StatRow
      label="Số liệu thửa đất"
      items={[
        { label: "Tổng số thửa trong phạm vi", value: formatInt(total.data) },
        // Mẫu số tỷ lệ số hoá CẦN CHỐT (D-07, CC-39): chỉ hiển thị tử số, không tính tỷ lệ.
        { label: "Đã số hoá", value: formatInt(digitized), note: digitized === null ? "Chưa có nguồn số liệu" : undefined },
        { label: "Đang đồng bộ iLIS", value: formatInt(syncing.data) },
        { label: "Lệch dữ liệu với iLIS", value: formatInt(errors.data), tone: (errors.data ?? 0) > 0 ? "e" : undefined },
      ]}
    />
  );
}

const STATUS_TEXT: Readonly<Record<string, string>> = { healthy: "Ổn định", degraded: "Chậm", down: "Gián đoạn", not_connected: "Chưa kết nối" };

function SyncCard({ mismatched }: { mismatched: number | null | undefined }) {
  const q = useQuery({ queryKey: ["admin", "integrations"], queryFn: () => unwrap(api.integration.GET("/admin/integrations")) });
  const ilis = q.data?.data?.find((i) => i.code === "ilis");
  const tone = ilis?.status === "healthy" ? "ok" : ilis?.status === "degraded" ? "w" : "e";
  return (
    <section className="cd a-sync" aria-label="Kết nối VNPT iLIS">
      <QueryBlock query={q} blockName="Kết nối VNPT iLIS">
        {() =>
          ilis ? (
            <div className="a-sync__row">
              <p>
                Kết nối VNPT iLIS: <Badge tone={tone}>{STATUS_TEXT[ilis.status ?? ""] ?? "—"}</Badge>
              </p>
              <p className="a-sub tn">
                Đồng bộ lần cuối: {formatDateTime(ilis.last_sync_at)}
                {mismatched !== null && mismatched !== undefined ? ` · ${formatInt(mismatched)} thửa lệch dữ liệu` : ""}
                {ilis.pending_error_count ? ` · ${formatInt(ilis.pending_error_count)} lỗi đồng bộ chờ xử lý` : ""}
              </p>
              {/* Hàng đợi lỗi đồng bộ xử lý ở A-11 (T2.11); ở đây chỉ dẫn sang, lọc sẵn đầu nối iLIS. */}
              <Link className="a-link" href={SYNC_QUEUE_HREF}>
                Xem hàng đợi lỗi đồng bộ →
              </Link>
            </div>
          ) : (
            <p className="a-hint">Chưa có dữ liệu trạng thái đầu nối VNPT iLIS.</p>
          )
        }
      </QueryBlock>
    </section>
  );
}

/** Số thửa theo trạng thái đối chiếu địa chỉ (count_by_status); khoá vắng mặt là 0 khi máy chủ đã trả phản hồi. */
export function resolutionCount(counts: Readonly<Record<string, number>> | undefined, status: string): number | null {
  if (!counts) return null;
  return counts[status] ?? 0;
}

function AddressResolution() {
  // Lấy vài thửa cần xác minh thủ công làm ví dụ; số đếm theo trạng thái là của toàn hàng chờ trong phạm vi.
  const q = useQuery({
    queryKey: ["admin", "address-resolution"],
    queryFn: () => unwrap(api.landParcel.GET("/admin/parcels/address-resolution", { params: { query: { address_resolution_status: "needs_manual", page_size: 5 } } })),
  });
  return (
    <Panel title="Chuyển đổi địa chỉ sau sáp nhập" id="a-p-addr" aside={<Badge tone="w">Đang xử lý</Badge>}>
      <div className="a-pad">
        <p className="a-sub">GCN đã cấp trước 01/7/2025 còn ghi địa chỉ theo đơn vị hành chính cũ · Nghị quyết 1668/NQ-UBTVQH15</p>
        <QueryBlock query={q} blockName="Chuyển đổi địa chỉ">
          {(d) => {
            const counts = d.data.count_by_status;
            const examples = d.data.items;
            return (
              <div className="a-grid-2">
                <dl className="a-kv">
                  <div><dt>Đã đối chiếu tự động</dt><dd className="tn a-kv__big">{formatInt(resolutionCount(counts, "auto_matched"))}</dd></div>
                  <div><dt>Cần xác minh thủ công — địa chỉ cũ tách vào 2+ đơn vị mới</dt><dd className="tn a-kv__big a-text-w">{formatInt(resolutionCount(counts, "needs_manual"))}</dd></div>
                  <div><dt>Không khớp — cần cán bộ địa chính xử lý</dt><dd className="tn a-kv__big a-text-e">{formatInt(resolutionCount(counts, "unresolved"))}</dd></div>
                  <div><dt>Chờ đối chiếu</dt><dd className="tn">{formatInt(resolutionCount(counts, "pending"))}</dd></div>
                </dl>
                <div>
                  <p className="lb">Ví dụ trường hợp cần xác minh</p>
                  {examples.length === 0 ? (
                    <p className="a-hint">Chưa có trường hợp nào cần xác minh.</p>
                  ) : (
                    <ul className="a-list">
                      {examples.map((e) => (
                        <li key={e.id}>
                          <strong>{e.legacy_address_text ?? e.legacy_admin_unit?.name ?? "Địa chỉ cũ chưa ghi"}</strong>{" "}
                          <span className="tn a-sub">· thửa {e.parcel_code}</span>
                        </li>
                      ))}
                    </ul>
                  )}
                </div>
              </div>
            );
          }}
        </QueryBlock>
      </div>
    </Panel>
  );
}

/** Bốn khoản Điều 55 và kiểm bổ sung — chỉ đọc. Artboard có công tắc bật/tắt; không dựng vì không được tắt kiểm Điều 55. */
function Article55Config() {
  return (
    <Panel title="Điều kiện pháp lý — Điều 55 Luật Kinh doanh bất động sản 2023" id="a-p-a55" aside={<Badge tone="i">4 khoản bắt buộc + 1 kiểm bổ sung</Badge>} mock={false}>
      <div className="a-pad">
        <p className="a-hint">
          Hệ thống áp dụng cả bốn khoản khi tự động kiểm tra hồ sơ trước khi cho phép đăng giao dịch; không có tuỳ chọn tắt. Bốn khoản của Điều 55 là căn cứ
          được dẫn trong văn bản từ chối; kiểm bổ sung không phải khoản của Điều 55.
        </p>
        <ol className="a55__list">
          {ARTICLE55_ORDER.map((c, i) => (
            <li key={c} className="a55__row">
              <div>
                <p className="a55__name">{ARTICLE55_LABELS[c]}</p>
                <p className="a55__src">Khoản {i + 1}, Điều 55</p>
              </div>
              <Badge tone="ok">Luôn áp dụng</Badge>
            </li>
          ))}
        </ol>
        <div className="a55__supp">
          <p className="lb">Kiểm bổ sung — không thuộc Điều 55</p>
          <div className="a55__row">
            <div>
              <p className="a55__name">Không bị hạn chế quyền (đang thế chấp, thuộc quy hoạch thu hồi, có quyết định hạn chế quyền)</p>
              <p className="a55__src">Sàn tự thêm — không dẫn làm khoản của Điều 55 trong văn bản từ chối</p>
            </div>
            <Badge tone="ok">Luôn áp dụng</Badge>
          </div>
        </div>
      </div>
    </Panel>
  );
}

function useResync() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => unwrap(api.landParcel.POST("/admin/parcels/{id}/resync", { params: { path: { id } }, body: {} })),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ["admin", "parcels"] }),
  });
}

function columns(canSync: boolean, resync: ReturnType<typeof useResync>): Column<AdminParcel>[] {
  const cols: Column<AdminParcel>[] = [
    { key: "code", header: "Mã thửa", render: (p) => <span className="mono">{p.parcel_code}</span> },
    { key: "sheet", header: "Số tờ BĐ", render: (p) => <span className="tn">{p.map_sheet_no ?? "—"}</span> },
    { key: "addr", header: "Địa chỉ", render: (p) => p.admin_unit?.name ?? p.address_text ?? <UnitName unit={p.admin_unit} /> },
    { key: "area", header: "Diện tích", numeric: true, render: (p) => formatArea(p.area_m2) },
    { key: "owner", header: "Chủ sử dụng", render: (p) => p.owners?.[0]?.full_name ?? "—" },
    {
      key: "cert",
      header: "GCN",
      render: (p) => (p.certificate?.status ? <Badge tone={CERT_STATUS_VIEW[p.certificate.status].tone}>{CERT_STATUS_VIEW[p.certificate.status].label}</Badge> : "—"),
    },
    { key: "ilis", header: "iLIS", render: (p) => <Badge tone={SYNC_STATUS_VIEW[p.sync_status].tone}>{SYNC_STATUS_VIEW[p.sync_status].label}</Badge> },
  ];
  if (canSync) {
    cols.push({
      key: "act",
      header: "Hành động",
      render: (p) =>
        MISMATCHED.includes(p.sync_status) || p.sync_status === "not_found" ? (
          <Button variant="secondary" size="sm" disabled={resync.isPending} onClick={() => resync.mutate(p.id)}>
            Đọc lại iLIS
          </Button>
        ) : (
          "—"
        ),
    });
  }
  return cols;
}

/** A-06 Quản lý thửa đất và hồ sơ pháp lý — theo LandParcelManagement.dc.html. Sàn không ghi đè iLIS. */
export function ParcelsPage() {
  const { f, update } = useParcelFilters();
  const can = useCan();
  const units = useOfficerAdminUnits();
  const landTypes = useLandTypes();
  const resync = useResync();
  const [draft, setDraft] = useState(f.q);
  const mismatched = useParcelCount("mismatch", MISMATCHED);
  const integrations = useQuery({ queryKey: ["admin", "integrations"], queryFn: () => unwrap(api.integration.GET("/admin/integrations")) });
  const ilis = integrations.data?.data?.find((i) => i.code === "ilis");
  const ilisDown = ilis && (ilis.status === "down" || ilis.status === "not_connected") ? { lastSyncAt: ilis.last_sync_at } : null;
  const query = useQuery({
    queryKey: ["admin", "parcels", "list", f],
    queryFn: () =>
      unwrap(
        api.landParcel.GET("/admin/parcels", {
          params: {
            query: {
              ...(f.q ? { q: f.q } : {}),
              ...(f.unit ? { admin_unit_code: [f.unit] } : {}),
              ...(f.landType ? { land_type_code: [f.landType] } : {}),
              ...(f.sync ? { sync_status: [f.sync] } : {}),
              page: f.page,
              page_size: PAGE_SIZE,
            },
          },
        }),
      ),
    placeholderData: keepPreviousData,
  });
  function search(e: FormEvent): void {
    e.preventDefault();
    update({ q: draft.trim() });
  }
  return (
    <>
      <PageBar
        actions={
          <>
            {/* POST /admin/sync-jobs theo SyncJobCreate (T2.C2); iLIS lỗi thì vô hiệu kèm thời điểm thành công cuối. */}
            <RunSyncButton ilisDown={ilisDown} />
            {/* docs/07 cuối mục 3: nhập thửa đất hàng loạt chưa có endpoint. */}
            <DisabledAction label="Nhập thửa đất" variant="primary" reason="Chưa có endpoint nhập thửa đất hàng loạt (docs/07, CẦN CHỐT)." />
          </>
        }
      />
      <Stats />
      <SyncCard mismatched={mismatched.data} />
      <AddressResolution />
      {resync.isError ? (
        <p className="field__error" role="alert">
          {errorMessage(resync.error)}
        </p>
      ) : null}
      {resync.isSuccess ? (
        <p className="a-hint" role="status">
          Đã gửi yêu cầu đọc lại thửa đất từ VNPT iLIS. Sàn không ghi đè iLIS; lệch dữ liệu vẫn chờ cán bộ xử lý.
        </p>
      ) : null}
      <section className="cd a-block" aria-label="Danh sách thửa đất">
        <form className="a-filters" role="search" onSubmit={search}>
          <label className="sr-only" htmlFor="a-p-q">
            Tìm thửa đất
          </label>
          <input id="a-p-q" className="field__control field__control--dense a-filters__q" placeholder="Tìm theo mã thửa, số tờ bản đồ, chủ sử dụng…" value={draft} onChange={(e) => setDraft(e.target.value)} />
          <label className="sr-only" htmlFor="a-p-unit">
            Địa bàn
          </label>
          <select id="a-p-unit" className="field__control field__control--dense" value={f.unit} onChange={(e) => update({ unit: e.target.value })}>
            <option value="">Tất cả địa bàn trong phạm vi</option>
            {(units.data?.data ?? []).map((u) => (
              <option key={u.code} value={u.code}>
                {u.name ?? u.code}
              </option>
            ))}
          </select>
          <label className="sr-only" htmlFor="a-p-lt">
            Loại đất
          </label>
          <select id="a-p-lt" className="field__control field__control--dense" value={f.landType} onChange={(e) => update({ landType: e.target.value })}>
            <option value="">Tất cả loại đất</option>
            {(landTypes.data?.data ?? []).map((t) => (
              <option key={t.code} value={t.code}>
                {t.name ?? t.code}
              </option>
            ))}
          </select>
          <label className="sr-only" htmlFor="a-p-sync">
            Trạng thái iLIS
          </label>
          <select id="a-p-sync" className="field__control field__control--dense" value={f.sync} onChange={(e) => update({ sync: e.target.value as ParcelSyncStatus | "" })}>
            <option value="">Trạng thái iLIS: tất cả</option>
            {(Object.keys(SYNC_STATUS_VIEW) as ParcelSyncStatus[]).map((s) => (
              <option key={s} value={s}>
                {SYNC_STATUS_VIEW[s].label}
              </option>
            ))}
          </select>
          <Button type="submit" variant="secondary" size="sm">
            Tìm
          </Button>
        </form>
        <DataTable
          caption="Danh sách thửa đất"
          columns={columns(can("parcel.sync.trigger"), resync)}
          rows={query.data?.data}
          rowKey={(p) => p.id}
          isLoading={query.isPending}
          error={query.isError ? errorMessage(query.error) : null}
          onRetry={() => void query.refetch()}
          totalItems={query.data?.meta?.total_items}
          unitLabel="thửa đất"
          dense
          empty={{ title: "Không có thửa đất khớp bộ lọc", reason: "Thử đổi địa bàn, loại đất hoặc trạng thái đồng bộ." }}
        />
        <Pagination page={f.page} totalPages={query.data?.meta?.total_pages ?? 1} onChange={(page) => update({ page })} />
      </section>
      <Article55Config />
    </>
  );
}
