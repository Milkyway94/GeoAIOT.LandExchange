"use client";

import "./integrations.css";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, ButtonLink } from "@/design";
import { formatDateTime, formatInt, formatPercent } from "@/lib/format";
import { PageBar, Panel, StatRow } from "../common/ui";
import { useIntegrations } from "./queries";
import { SyncErrorQueue } from "./SyncErrorQueue";
import { RunSyncButton, SyncJobsPanel } from "./SyncJobs";
import { INTEGRATION_STATUS_VIEW, describeCron, formatLatency, type IntegrationEndpoint } from "./syncErrors";

type IntegrationsData = NonNullable<ReturnType<typeof useIntegrations>["data"]>;

function Stats({ data }: { data: IntegrationsData | undefined }) {
  const m = data?.meta;
  const missing = m?.total_connectors !== undefined && m.active_connectors !== undefined ? m.total_connectors - m.active_connectors : null;
  return (
    <StatRow
      label="Số liệu tích hợp"
      items={[
        {
          label: "Đầu nối hoạt động",
          value: m?.active_connectors !== undefined && m.total_connectors !== undefined ? `${formatInt(m.active_connectors)} / ${formatInt(m.total_connectors)}` : "—",
          note: missing ? `${formatInt(missing)} đầu nối chưa kết nối` : undefined,
        },
        { label: "Bản ghi lỗi chờ xử lý", value: formatInt(m?.pending_errors), note: "cần cán bộ can thiệp", tone: (m?.pending_errors ?? 0) > 0 ? "e" : undefined },
        {
          label: "Gọi API 24 giờ qua",
          value: formatInt(m?.calls_24h),
          note: m?.success_rate_24h !== undefined && m.success_rate_24h !== null ? `tỷ lệ thành công ${formatPercent(m.success_rate_24h)}` : "Chưa có số liệu tỷ lệ thành công",
        },
        { label: "Độ trễ trung bình", value: m?.avg_latency_ms !== undefined && m.avg_latency_ms !== null ? `${formatInt(m.avg_latency_ms)} ms` : "—" },
      ]}
    />
  );
}

function ConnectorsTable({ rows }: { rows: readonly IntegrationEndpoint[] }) {
  return (
    <div className="table-wrap" tabIndex={0} role="region" aria-label="Trạng thái các đầu nối">
      <table className="table table--dense">
        <caption className="sr-only">Trạng thái các đầu nối</caption>
        <thead>
          <tr>
            <th scope="col">Hệ thống</th>
            <th scope="col">Trạng thái</th>
            <th scope="col" className="num">Độ trễ</th>
            <th scope="col">Đồng bộ cuối</th>
            <th scope="col" className="num">Lỗi chờ</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((ep) => {
            const v = ep.status ? INTEGRATION_STATUS_VIEW[ep.status] : null;
            const slow = ep.avg_latency_ms != null && ep.latency_warning_ms !== undefined && ep.avg_latency_ms > ep.latency_warning_ms;
            const last = ep.status === "not_connected" ? (ep.sync_mode === "manual_entry" ? "nhập tay" : "—") : ep.sync_mode === "realtime" && !ep.last_sync_at ? "realtime" : formatDateTime(ep.last_sync_at);
            return (
              <tr key={ep.code}>
                <th scope="row" className="a-i-sys">
                  <span className={`a-i-dot a-i-dot--${v?.tone ?? "m"}`} aria-hidden="true" />
                  <span className="a-cell2">
                    <span>{ep.name ?? ep.code}</span>
                    <span className="a-cell2__sub">{ep.purpose ?? ep.owner_agency ?? ""}</span>
                  </span>
                </th>
                <td>{v ? <Badge tone={v.tone}>{v.label}</Badge> : "—"}</td>
                <td className={slow ? "num tn a-text-w" : "num tn"}>{formatLatency(ep)}</td>
                <td className="tn">{last}</td>
                <td className={(ep.pending_error_count ?? 0) > 0 ? "num tn a-text-e" : "num tn"}>{formatInt(ep.pending_error_count)}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function Side({ rows }: { rows: readonly IntegrationEndpoint[] }) {
  const missing = rows.filter((r) => r.status === "not_connected");
  const scheduled = rows.filter((r) => r.status !== "not_connected" && (r.sync_schedule_cron || r.sync_mode === "realtime"));
  return (
    <>
      <Panel title={missing.length === 2 ? "Hai đầu nối còn thiếu" : "Đầu nối còn thiếu"} id="a-i-missing">
        <div className="a-pad">
          {missing.length === 0 ? (
            <p className="a-hint">Không có đầu nối nào ở trạng thái chưa kết nối.</p>
          ) : (
            <ul className="a-list a-i-missing">
              {missing.map((m) => (
                <li key={m.code}>
                  <p className="a-i-missing__name">{m.name ?? m.code}</p>
                  <p className="a-hint">{m.risk_note ?? "Chưa có ghi chú rủi ro."}</p>
                </li>
              ))}
            </ul>
          )}
        </div>
      </Panel>
      <Panel title="Lịch đồng bộ" id="a-i-schedule">
        <div className="a-pad">
          {scheduled.length === 0 ? (
            <p className="a-hint">Chưa có lịch đồng bộ nào được cấu hình.</p>
          ) : (
            <dl className="a-i-sched">
              {scheduled.map((r) => (
                <div key={r.code}>
                  <dt>{r.name ?? r.code}</dt>
                  <dd className="tn">{r.sync_mode === "realtime" ? "realtime" : describeCron(r.sync_schedule_cron)}</dd>
                </div>
              ))}
            </dl>
          )}
        </div>
      </Panel>
      <Panel title="Nguyên tắc xử lý xung đột" id="a-i-rules" mock={false}>
        <div className="a-pad">
        <ul className="a-list a-i-rules">
          <li>
            Hồ sơ địa chính trên VNPT iLIS là <strong>nguồn dữ liệu gốc</strong>. Sàn không ghi đè.
          </li>
          <li>
            Khi lệch dữ liệu, thửa đất bị <strong>tạm khoá giao dịch</strong> cho đến khi cán bộ xác minh.
          </li>
          <li>
            Mọi quyết định xử lý lỗi được ghi vào <strong>nhật ký kiểm toán</strong> kèm người quyết định.
          </li>
        </ul>
        </div>
      </Panel>
    </>
  );
}

/** A-11 Tích hợp hệ thống — theo Integrations.dc.html. */
export function IntegrationsPage() {
  const q = useIntegrations();
  const rows = q.data?.data ?? [];
  const ilis = rows.find((r) => r.code === "ilis");
  const ilisDown = ilis && (ilis.status === "down" || ilis.status === "not_connected") ? { lastSyncAt: ilis.last_sync_at } : null;
  const nameOf = (code: string | undefined) => rows.find((r) => r.code === code)?.name ?? code ?? "—";
  return (
    <>
      <PageBar
        lead={<p className="a-sub">{rows.length ? `${formatInt(rows.length)} đầu nối với hệ thống bên ngoài` : "Đầu nối với hệ thống bên ngoài"} · hàng đợi lỗi cần cán bộ xử lý</p>}
        actions={
          <>
            <ButtonLink variant="secondary" size="sm" href="/admin/nhat-ky-ket-noi">
              Nhật ký gọi API
            </ButtonLink>
            <RunSyncButton variant="primary" ilisDown={ilisDown} />
          </>
        }
      />
      <Stats data={q.data} />
      <div className="a-i-grid">
        <div className="a-i-main">
          <Panel title="Trạng thái các đầu nối" id="a-i-conn">
            <QueryBlock
              query={q}
              blockName="Trạng thái các đầu nối"
              forbiddenWhat="xem trạng thái các đầu nối"
              isEmpty={(d) => (d.data ?? []).length === 0}
              empty={{ title: "Chưa có đầu nối nào được khai báo", reason: "Danh mục đầu nối do quản trị hệ thống cấu hình." }}
            >
              {(d) => <ConnectorsTable rows={d.data ?? []} />}
            </QueryBlock>
          </Panel>
          <SyncErrorQueue endpoints={rows} nameOf={nameOf} />
          <SyncJobsPanel />
        </div>
        <div className="a-i-side">
          {q.isSuccess ? <Side rows={rows} /> : null}
        </div>
      </div>
    </>
  );
}
