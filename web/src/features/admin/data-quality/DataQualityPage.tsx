"use client";

import { useQueries, useQuery, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components as Rp } from "@/api/generated/reporting-service";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable, EmptyState, type BadgeTone } from "@/design";
import { formatDate, formatDateTime, formatInt } from "@/lib/format";
import { Flash, FormDialog } from "../common/FormDialog";
import { UnitName } from "../common/UnitName";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel, StatRow } from "../common/ui";
import { QUEUE_GROUP_CODES, SYNC_ERROR_CODES, SYNC_ERROR_TEXT, type SyncErrorCode } from "../integrations/syncErrors";

type Issue = Rp["schemas"]["DataQualityIssue"];
type Threshold = Rp["schemas"]["DataQualityThreshold"];
export type Impact = "block" | "warn" | "record";

const SYNC_QUEUE_HREF = "/admin/tich-hop#hang-doi";

export const IMPACT_VIEW: Readonly<Record<Impact, { label: string; tone: BadgeTone }>> = {
  block: { label: "Chặn giao dịch", tone: "e" },
  warn: { label: "Cảnh báo", tone: "w" },
  record: { label: "Chỉ ghi nhận", tone: "m" },
};

/** Mức ảnh hưởng của một bản ghi lệch: chặn giao dịch theo cờ; còn lại theo mức nghiêm trọng (low chỉ ghi nhận). */
export function impactOf(i: Pick<Issue, "blocks_transaction" | "severity">): Impact {
  if (i.blocks_transaction) return "block";
  return i.severity === "low" ? "record" : "warn";
}

export interface CodeRow {
  code: SyncErrorCode;
  count: number;
  impact: Impact | null;
}

/** Gom bản ghi lệch đang mở theo mã; mọi mã đều có dòng kể cả khi bằng 0 (xu hướng về 0 là thông tin lãnh đạo theo dõi). */
export function groupIssues(issues: readonly Issue[]): CodeRow[] {
  return SYNC_ERROR_CODES.map((code) => {
    const rows = issues.filter((i) => i.issue_code === code && i.status !== "resolved" && i.status !== "ignored");
    const impacts = rows.map(impactOf);
    const impact: Impact | null = impacts.includes("block") ? "block" : impacts.includes("warn") ? "warn" : impacts.length ? "record" : null;
    return { code, count: rows.length, impact };
  });
}

function useIssues() {
  return useQuery({
    queryKey: ["admin", "data-quality", "issues"],
    queryFn: () => unwrap(api.reporting.GET("/admin/data-quality/issues", { params: { query: { page: 1, page_size: 100 } } })),
  });
}

function useSyncCounts() {
  return useQueries({
    queries: QUEUE_GROUP_CODES.map((code) => ({
      queryKey: ["admin", "sync-errors", "count", code],
      queryFn: async () =>
        (await unwrap(api.integration.GET("/admin/sync-errors", { params: { query: { error_code: [code], status: ["open", "investigating"], page_size: 1 } } }))).meta
          ?.total_items ?? null,
    })),
  });
}

function ThresholdDialog({ t, onClose, onDone }: { t: Threshold; onClose: () => void; onDone: (m: string) => void }) {
  const qc = useQueryClient();
  const [v, setV] = useState(String(t.value ?? ""));
  const n = Number(v.replace(",", "."));
  return (
    <FormDialog
      title={`Ngưỡng — ${t.name}`}
      lead={<p>Đổi ngưỡng không đánh giá lại các bản ghi lệch đã mở; ngưỡng áp cho lần đối chiếu sau.</p>}
      submitLabel="Lưu ngưỡng"
      onClose={onClose}
      validate={() => {
        if (!Number.isFinite(n) || v.trim() === "") return "Nhập ngưỡng là số.";
        if (t.min_value !== null && t.min_value !== undefined && n < t.min_value) return `Ngưỡng tối thiểu là ${t.min_value}.`;
        if (t.max_value !== null && t.max_value !== undefined && n > t.max_value) return `Ngưỡng tối đa là ${t.max_value}.`;
        return null;
      }}
      onSubmit={() =>
        unwrap(
          api.reporting.PUT("/admin/data-quality/thresholds/{code}", {
            params: { path: { code: t.code ?? "" }, header: { "If-Match": String(t.version ?? "") } },
            body: { value: n },
          }),
        )
      }
      onDone={() => {
        void qc.invalidateQueries({ queryKey: ["admin", "data-quality"] });
        onDone(`Đã lưu ngưỡng ${t.name}.`);
      }}
    >
      <div className="field">
        <label className="field__label" htmlFor="dq-thr">
          Giá trị ngưỡng{t.value_type === "percent" ? " (%)" : ""} <span className="field__req">(bắt buộc)</span>
        </label>
        <input id="dq-thr" className="field__control" inputMode="decimal" value={v} onChange={(e) => setV(e.target.value)} />
      </div>
    </FormDialog>
  );
}

function Thresholds({ onDone }: { onDone: (m: string) => void }) {
  const can = useCan();
  const [editing, setEditing] = useState<Threshold | null>(null);
  const q = useQuery({
    queryKey: ["admin", "data-quality", "thresholds"],
    queryFn: () => unwrap(api.reporting.GET("/admin/data-quality/thresholds", { params: { query: { page: 1, page_size: 50 } } })),
  });
  return (
    <Panel title="Ngưỡng gắn cờ lệch dữ liệu" id="dq-thr-panel">
      <div className="a-pad">
        <QueryBlock query={q} blockName="Ngưỡng gắn cờ" isEmpty={(d) => (d.data ?? []).length === 0} empty={{ title: "Chưa khai báo ngưỡng", reason: "Ngưỡng do quản trị hệ thống đặt." }}>
          {(d) => (
            <ul className="a-list">
              {(d.data ?? []).map((t) => (
                <li key={t.code} className="a-row-between">
                  <span>
                    {t.name}
                    <span className="a-sub"> · hiệu lực {formatDate(t.effective_from)}</span>
                  </span>
                  <span className="a-setting__value">
                    <strong className="tn">
                      {formatInt(t.value ?? null)}
                      {t.value_type === "percent" ? "%" : ""}
                    </strong>
                    {can("data_quality.threshold.update") ? (
                      <Button variant="secondary" size="sm" onClick={() => setEditing(t)} aria-label={`Sửa ngưỡng ${t.name}`}>
                        Sửa
                      </Button>
                    ) : null}
                  </span>
                </li>
              ))}
            </ul>
          )}
        </QueryBlock>
      </div>
      {editing ? (
        <ThresholdDialog
          t={editing}
          onClose={() => setEditing(null)}
          onDone={(m) => {
            setEditing(null);
            onDone(m);
          }}
        />
      ) : null}
    </Panel>
  );
}

function IssueList({ issues, code }: { issues: readonly Issue[]; code: SyncErrorCode }) {
  const rows = issues.filter((i) => i.issue_code === code);
  return (
    <Panel title={`Bản ghi lệch — ${SYNC_ERROR_TEXT[code]}`} id="dq-list">
      <DataTable
        caption="Bản ghi lệch"
        rows={rows}
        rowKey={(i) => i.id ?? ""}
        unitLabel="bản ghi"
        empty={{ title: "Không còn bản ghi lệch nào của loại này", reason: "Loại lỗi đã về 0; dòng vẫn giữ để theo dõi xu hướng." }}
        columns={[
          { key: "p", header: "Thửa đất", render: (i) => <span className="mono">{i.parcel_code ?? "—"}</span> },
          { key: "u", header: "Phường, xã", render: (i) => <UnitName unit={i.admin_unit} /> },
          { key: "sv", header: "Theo sàn", render: (i) => i.platform_value ?? "—" },
          { key: "ev", header: "Theo hệ thống ngoài", render: (i) => i.external_value ?? "—" },
          { key: "im", header: "Mức ảnh hưởng", render: (i) => <Badge tone={IMPACT_VIEW[impactOf(i)].tone}>{IMPACT_VIEW[impactOf(i)].label}</Badge> },
          { key: "at", header: "Phát hiện", render: (i) => <span className="tn">{formatDateTime(i.detected_at)}</span> },
        ]}
      />
      <p className="a-pad a-hint">
        Xử lý ở hàng đợi lỗi đồng bộ của màn Tích hợp hệ thống: cán bộ sửa trên iLIS, sàn đọc lại ở đợt đồng bộ tiếp theo và tự đóng lỗi.{" "}
        <Link className="a-link" href={SYNC_QUEUE_HREF}>Mở hàng đợi lỗi đồng bộ →</Link>
      </p>
    </Panel>
  );
}

/** A-19 Chất lượng dữ liệu địa chính — theo DataQuality.dc.html. Sàn chỉ báo lệch, không ghi về iLIS (BR-017, BR-018). */
export function DataQualityPage() {
  const issues = useIssues();
  const sync = useSyncCounts();
  const addr = useQuery({
    queryKey: ["admin", "address-resolution", "counts"],
    queryFn: () => unwrap(api.landParcel.GET("/admin/parcels/address-resolution", { params: { query: { page_size: 1 } } })),
  });
  const [impact, setImpact] = useState<"" | Impact>("");
  const [open, setOpen] = useState<SyncErrorCode | null>(null);
  const [flash, setFlash] = useState<string | null>(null);
  const counts = addr.data?.data?.count_by_status;
  const unresolved = counts ? (counts.needs_manual ?? 0) + (counts.unresolved ?? 0) : null;
  const syncTotal = sync.every((s) => typeof s.data === "number") ? sync.reduce((a, s) => a + (s.data ?? 0), 0) : null;
  return (
    <>
      <PageBar
        lead={<p className="a-sub">VNPT iLIS là nguồn dữ liệu gốc; sàn chỉ báo lệch và lập phiếu đề nghị hiệu chỉnh gửi chi nhánh phụ trách địa bàn.</p>}
        actions={
          <>
            <DisabledAction label="Kết xuất danh sách lỗi" reason="Danh mục mã báo cáo kết xuất chưa có mã cho danh sách lỗi dữ liệu." />
            <DisabledAction label="Chạy kiểm tra ngay" reason="Chưa có endpoint chạy tác vụ kiểm tra định kỳ." />
          </>
        }
      />
      <Flash text={flash} onClose={() => setFlash(null)} />
      {(() => {
          const loaded = issues.data;
          const all = loaded?.data ?? [];
          const open_ = all.filter((i) => i.status !== "resolved" && i.status !== "ignored");
          const rows = groupIssues(all).filter((r) => !impact || r.impact === impact);
          return (
            <>
              <StatRow
                label="Số liệu chất lượng dữ liệu"
                items={[
                  { label: "Thửa đủ thông tin bắt buộc", value: "—", note: "Chưa có nguồn số liệu" },
                  { label: "Bản ghi lệch đang mở", value: loaded ? formatInt(loaded.meta?.total_items ?? open_.length) : "—" },
                  {
                    label: "Lỗi chặn giao dịch",
                    value: loaded ? formatInt(open_.filter((i) => i.blocks_transaction).length) : "—",
                    tone: open_.some((i) => i.blocks_transaction) ? "e" : undefined,
                  },
                  { label: "Địa chỉ chưa ánh xạ được", value: formatInt(unresolved), note: "Địa chỉ cũ trên GCN trước 01/7/2025" },
                ]}
              />
              <div className="a-cases">
                <div className="a-stack">
                  <Panel title="Loại lỗi dữ liệu địa chính" id="dq-types">
                    <QueryBlock query={issues} blockName="Bản ghi lệch dữ liệu" forbiddenWhat="xem bản ghi lệch dữ liệu">
                      {() => (
                        <>
                    <div className="a-filters">
                      <select className="field__control" aria-label="Lọc theo mức ảnh hưởng" value={impact} onChange={(e) => setImpact(e.target.value as "" | Impact)}>
                        <option value="">Mọi mức ảnh hưởng</option>
                        {(Object.keys(IMPACT_VIEW) as Impact[]).map((k) => (
                          <option key={k} value={k}>{IMPACT_VIEW[k].label}</option>
                        ))}
                      </select>
                    </div>
                    <DataTable
                      caption="Loại lỗi dữ liệu"
                      rows={rows}
                      rowKey={(r) => r.code}
                      unitLabel="loại lỗi"
                      empty={{ title: "Không có loại lỗi nào ở mức ảnh hưởng này", reason: "Đổi bộ lọc mức ảnh hưởng để xem loại khác." }}
                      columns={[
                        { key: "c", header: "Loại lỗi", render: (r) => SYNC_ERROR_TEXT[r.code] },
                        { key: "n", header: "Bản ghi", numeric: true, render: (r) => formatInt(r.count) },
                        { key: "i", header: "Mức ảnh hưởng", render: (r) => (r.impact ? <Badge tone={IMPACT_VIEW[r.impact].tone}>{IMPACT_VIEW[r.impact].label}</Badge> : "—") },
                        {
                          key: "a",
                          header: "Cách xử lý",
                          render: (r) => (
                            <Button variant="secondary" size="sm" onClick={() => setOpen(r.code)}>
                              Xem danh sách
                            </Button>
                          ),
                        },
                      ]}
                    />
                        </>
                      )}
                    </QueryBlock>
                    <p className="a-pad a-hint">
                      Ba mức ảnh hưởng: chặn giao dịch — thửa đất bị tạm khoá, không nộp được hồ sơ mới trên thửa đó cho tới khi cán bộ xác minh; cảnh báo — vẫn
                      nộp được, cán bộ thấy cảnh báo khi xác thực; chỉ ghi nhận — đưa vào báo cáo chất lượng dữ liệu, không hiển thị cho công dân.
                    </p>
                  </Panel>
                  {open ? <IssueList issues={all} code={open} /> : null}
                  <Panel title="Tác vụ kiểm tra định kỳ" id="dq-jobs" mock={false}>
                    <EmptyState title="Chưa có nguồn dữ liệu lần chạy tác vụ" reason="Lịch sử lần chạy và lệnh chạy ngay chưa có endpoint (docs/07 mục 3, việc số 6)." />
                  </Panel>
                </div>
                <aside className="a-cases__side">
                  <Panel title="Phạm vi trách nhiệm" id="dq-scope" mock={false}>
                    <ul className="a-list a-pad a-hint">
                      <li>VNPT iLIS là nguồn dữ liệu gốc về hồ sơ địa chính. Sàn không ghi đè và không sửa.</li>
                      <li>Sàn chỉ báo lệch và lập phiếu đề nghị hiệu chỉnh gửi chi nhánh phụ trách địa bàn.</li>
                      <li>Cán bộ sửa dữ liệu trên iLIS; sàn đọc lại ở đợt đồng bộ tiếp theo và tự đóng lỗi.</li>
                      <li>Trùng số thửa trong cùng tờ bản đồ thì khoá cả hai bản ghi cho tới khi chi nhánh kết luận.</li>
                    </ul>
                  </Panel>
                  <Panel title="Lỗi đồng bộ theo dõi ở màn khác" id="dq-sync" aside={<strong className="tn">{formatInt(syncTotal)}</strong>}>
                    <div className="a-pad a-stack">
                      <p className="a-hint">Bốn mã lỗi đồng bộ nằm ở hàng đợi của màn Tích hợp hệ thống. Màn này không lặp lại việc xử lý đó.</p>
                      <ul className="a-list">
                        {QUEUE_GROUP_CODES.map((c, i) => (
                          <li key={c} className="a-row-between">
                            <span>
                              <span className="mono">{c.toUpperCase().replace(/_/g, "-")}</span>
                              <span className="a-sub"> {SYNC_ERROR_TEXT[c]}</span>
                            </span>
                            <strong className="tn">{formatInt(sync[i]?.data ?? null)}</strong>
                          </li>
                        ))}
                      </ul>
                      <Link className="a-link" href={SYNC_QUEUE_HREF}>Mở hàng đợi lỗi đồng bộ →</Link>
                      <Link className="a-link" href="/admin/ban-do-dia-chi">Địa chỉ cũ chưa ánh xạ xử lý ở Bản đồ chuyển đổi địa chỉ →</Link>
                    </div>
                  </Panel>
                  <Thresholds onDone={setFlash} />
                </aside>
              </div>
            </>
          );
        })()}
    </>
  );
}
