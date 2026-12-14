"use client";

import "./integrations.css";
import { Ban, Database, EyeOff, Lock } from "lucide-react";
import Link from "next/link";
import { useState } from "react";
import { errorMessage } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, ButtonLink, EmptyState } from "@/design";
import { formatInt, formatPercent } from "@/lib/format";
import { Dialog, PageBar, Panel, StatRow } from "../common/ui";
import { useCan } from "../common/useCan";
import {
  EMPTY_FILTERS,
  RESULT_CODES,
  applyFilters,
  exportOutcome,
  hasFilters,
  latencyText,
  statsByConnector,
  statusTone,
  type ApiCall,
  type ApiCallFilters,
} from "./apiCalls";
import { useApiCalls, useExportApiCalls, useIntegrations, useRetentionPolicies } from "./queries";
import type { IntegrationEndpoint } from "./syncErrors";

const timeFmt = new Intl.DateTimeFormat("vi-VN", { timeZone: "Asia/Ho_Chi_Minh", hour: "2-digit", minute: "2-digit", second: "2-digit", hour12: false });
const dateFmt = new Intl.DateTimeFormat("vi-VN", { timeZone: "Asia/Ho_Chi_Minh", day: "2-digit", month: "2-digit" });

function when(iso: string | undefined): { time: string; day: string } {
  if (!iso) return { time: "—", day: "" };
  const d = new Date(iso);
  return Number.isNaN(d.getTime()) ? { time: "—", day: "" } : { time: timeFmt.format(d), day: dateFmt.format(d) };
}

type IntegrationsData = NonNullable<ReturnType<typeof useIntegrations>["data"]>;

function Stats({ data }: { data: IntegrationsData | undefined }) {
  const m = data?.meta;
  return (
    <StatRow
      label="Số liệu nhật ký gọi kết nối"
      items={[
        { label: "Lượt gọi 24 giờ", value: formatInt(m?.calls_24h) },
        {
          label: "Tỷ lệ thành công",
          value: formatPercent(m?.success_rate_24h ?? null),
          note: m?.success_rate_24h === null || m?.success_rate_24h === undefined ? "chưa có số liệu 24 giờ" : "trong 24 giờ",
        },
        // CẦN CHỐT: T3.3-APICALL-STATS — hợp đồng chưa có độ trễ p95 và số lượt bị từ chối (403, 429) trong kỳ.
        { label: "Độ trễ p95", value: "—", note: "chưa có trong số liệu tổng hợp" },
        { label: "Lượt bị từ chối", value: "—", note: "mã 403 và 429 · chưa có trong số liệu tổng hợp" },
      ]}
    />
  );
}

interface FilterBarProps {
  value: ApiCallFilters;
  endpoints: readonly IntegrationEndpoint[];
  onApply: (f: ApiCallFilters) => void;
}

function FilterBar({ value, endpoints, onApply }: FilterBarProps) {
  const [draft, setDraft] = useState<ApiCallFilters>(value);
  return (
    <form
      className="a-filters acl-filters"
      onSubmit={(e) => {
        e.preventDefault();
        onApply(draft);
      }}
    >
      <div className="a-filters__field">
        <label className="field__label" htmlFor="acl-ep">
          Đầu nối
        </label>
        <select id="acl-ep" className="field__control field__control--dense" value={draft.endpoint} onChange={(e) => setDraft({ ...draft, endpoint: e.target.value })}>
          <option value="">{endpoints.length ? `Tất cả ${endpoints.length === 8 ? "tám" : formatInt(endpoints.length)} đầu nối` : "Tất cả đầu nối"}</option>
          {endpoints.map((ep) => (
            <option key={ep.code} value={ep.code}>
              {ep.name ?? ep.code}
            </option>
          ))}
        </select>
      </div>
      <div className="a-filters__field">
        <label className="field__label" htmlFor="acl-from">
          Từ ngày
        </label>
        <input id="acl-from" type="date" className="field__control field__control--dense" value={draft.from} onChange={(e) => setDraft({ ...draft, from: e.target.value })} />
      </div>
      <div className="a-filters__field">
        <label className="field__label" htmlFor="acl-to">
          Đến ngày
        </label>
        <input id="acl-to" type="date" className="field__control field__control--dense" value={draft.to} onChange={(e) => setDraft({ ...draft, to: e.target.value })} />
      </div>
      <div className="a-filters__field">
        <label className="field__label" htmlFor="acl-code">
          Mã kết quả
        </label>
        <select id="acl-code" className="field__control field__control--dense" value={draft.status} onChange={(e) => setDraft({ ...draft, status: e.target.value })}>
          <option value="">Mọi mã kết quả</option>
          {RESULT_CODES.map((c) => (
            <option key={c.value} value={String(c.value)}>
              {c.label}
            </option>
          ))}
        </select>
      </div>
      <Button type="submit" variant="secondary" size="sm">
        Lọc
      </Button>
    </form>
  );
}

function CallTable({ rows, nameOf }: { rows: readonly ApiCall[]; nameOf: (code: string | undefined) => string }) {
  return (
    <div className="table-wrap" tabIndex={0} role="region" aria-label="Lượt gọi gần nhất">
      <table className="table table--dense">
        <caption className="sr-only">Lượt gọi kết nối</caption>
        <thead>
          <tr>
            <th scope="col">Thời điểm</th>
            <th scope="col">Đầu nối</th>
            <th scope="col">Thao tác</th>
            <th scope="col">Mã kết quả</th>
            <th scope="col" className="num">
              Độ trễ
            </th>
            <th scope="col" className="num">
              Thử lại
            </th>
          </tr>
        </thead>
        <tbody>
          {rows.map((c) => {
            const w = when(c.occurred_at);
            return (
              <tr key={c.id} className={c.http_status === 403 ? "acl-row--denied" : undefined}>
                <td>
                  <span className="a-cell2">
                    <span className="tn mono">{w.time}</span>
                    <span className="a-cell2__sub tn">{w.day}</span>
                  </span>
                </td>
                <td>{nameOf(c.endpoint_code)}</td>
                <td className="mono acl-op">{c.operation ?? "—"}</td>
                <td>
                  <Badge tone={statusTone(c.http_status)}>{c.http_status !== null && c.http_status !== undefined ? String(c.http_status) : (c.result_code ?? "—")}</Badge>
                </td>
                <td className="num tn">{latencyText(c, formatInt)}</td>
                <td className={(c.retry_count ?? 0) > 0 ? "num tn a-text-w" : "num tn"}>{formatInt(c.retry_count ?? 0)}</td>
              </tr>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}

function filterText(f: ApiCallFilters, nameOf: (code: string) => string): string {
  return [
    f.endpoint ? `đầu nối ${nameOf(f.endpoint)}` : "",
    f.status ? `mã ${f.status}` : "",
    f.from ? `từ ${f.from.split("-").reverse().join("/")}` : "",
    f.to ? `đến ${f.to.split("-").reverse().join("/")}` : "",
  ]
    .filter(Boolean)
    .join(", ");
}

function ExportDialog({ filters, onClose }: { filters: ApiCallFilters; onClose: () => void }) {
  const [format, setFormat] = useState<"csv" | "xlsx">("xlsx");
  const [purpose, setPurpose] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const exp = useExportApiCalls();
  const outcome = exp.isSuccess ? exportOutcome(exp.data?.data) : null;
  function submit(): void {
    if (!purpose.trim()) {
      setErr("Nêu mục đích kết xuất để người duyệt xem xét.");
      return;
    }
    setErr(null);
    const f: Record<string, string> = {};
    if (filters.endpoint) f.endpoint_code = filters.endpoint;
    if (filters.status) f.http_status = filters.status;
    if (filters.from) f.occurred_from = filters.from;
    if (filters.to) f.occurred_to = filters.to;
    exp.mutate({ format, purpose: purpose.trim(), filters: f });
  }
  return (
    <Dialog
      title="Kết xuất nhật ký theo bộ lọc"
      onClose={onClose}
      busy={exp.isPending}
      footer={
        outcome ? (
          <Button size="sm" onClick={onClose}>
            Đóng
          </Button>
        ) : (
          <>
            <Button variant="secondary" size="sm" onClick={onClose} disabled={exp.isPending}>
              Huỷ
            </Button>
            <Button size="sm" onClick={submit} disabled={exp.isPending}>
              {exp.isPending ? "Đang gửi…" : "Gửi yêu cầu kết xuất"}
            </Button>
          </>
        )
      }
    >
      {outcome ? (
        <p className="a-modal__lead" role="status">
          {outcome.pendingApproval
            ? "Yêu cầu vượt 500 bản ghi nên đang chờ lãnh đạo phê duyệt trước khi tạo tệp."
            : "Đã tạo yêu cầu kết xuất. Tệp sẵn sàng khi xử lý xong."}
          {outcome.code ? (
            <>
              {" "}
              Mã yêu cầu <span className="mono">{outcome.code}</span>.
            </>
          ) : null}
        </p>
      ) : (
        <>
          <p className="a-modal__lead">
            Kết xuất theo bộ lọc đang áp{hasFilters(filters) ? "" : " (toàn bộ nhật ký trong phạm vi của bạn)"}. Vượt 500 bản ghi thì cần lãnh đạo phê
            duyệt. Nội dung thông điệp ghi trong cửa sổ gỡ lỗi không bao giờ được kết xuất.
          </p>
          <div className="field">
            <label className="field__label" htmlFor="acl-fmt">
              Định dạng
            </label>
            <select id="acl-fmt" className="field__control" value={format} onChange={(e) => setFormat(e.target.value as "csv" | "xlsx")}>
              <option value="xlsx">Bảng tính (XLSX)</option>
              <option value="csv">Văn bản phân cách (CSV)</option>
            </select>
          </div>
          <div className="field">
            <label className="field__label" htmlFor="acl-purpose">
              Mục đích kết xuất <span className="field__req">(bắt buộc)</span>
            </label>
            <textarea id="acl-purpose" className="field__control a-textarea" rows={3} value={purpose} onChange={(e) => setPurpose(e.target.value)} />
          </div>
          {err || exp.isError ? (
            <p className="a-modal__error" role="alert">
              {err ?? errorMessage(exp.error)}
            </p>
          ) : null}
        </>
      )}
    </Dialog>
  );
}

const RETENTION_ROWS: readonly string[] = ["Nhật ký gọi kết nối", "Bản ghi lỗi đồng bộ", "Số liệu tổng hợp theo ngày"];

function RetentionPanel() {
  const q = useRetentionPolicies();
  const policies = q.data?.data ?? [];
  // CẦN CHỐT: T3.3-RETENTION-CODE — danh mục retention_policy chưa có mã nhóm cho ba loại nhật ký này; khớp theo tên nhóm.
  const find = (label: string) => policies.find((p) => p.document_group?.trim().toLowerCase() === label.toLowerCase());
  return (
    <Panel title="Thời hạn lưu" id="acl-retention" aside={<Badge tone="w">Chờ Sở xác định</Badge>}>
      <div className="a-pad">
        <dl className="a-i-sched">
          {RETENTION_ROWS.map((label) => {
            const p = find(label);
            const v = p ? (p.is_permanent ? "Vĩnh viễn" : p.retention_months ? `${formatInt(p.retention_months)} tháng` : "—") : "—";
            return (
              <div key={label}>
                <dt>{label}</dt>
                <dd className="tn">{v}</dd>
              </div>
            );
          })}
        </dl>
        <p className="a-hint acl-gap">
          Thời hạn lưu cụ thể chưa có. Sở Nông nghiệp và Môi trường xác định theo danh mục hồ sơ lưu trữ của Sở. Hiện hệ thống giữ toàn bộ
          nhật ký, chưa bật tác vụ huỷ theo thời hạn.
        </p>
        <Link className="a-link" href="/admin/thoi-han-luu-tru">
          Mở màn Thời hạn lưu trữ →
        </Link>
      </div>
    </Panel>
  );
}

function Side({ endpoints, rows, nameOf }: { endpoints: readonly IntegrationEndpoint[]; rows: readonly ApiCall[]; nameOf: (c: string) => string }) {
  const stats = statsByConnector(
    rows,
    endpoints.map((e) => e.code ?? "").filter(Boolean),
  );
  return (
    <>
      <Panel title="Lượt gọi theo đầu nối" id="acl-by-conn">
        <div className="a-pad">
          <p className="a-hint">Tính trên các lượt gọi đang hiển thị · tỷ lệ thành công ở cột phải</p>
          {stats.length === 0 ? (
            <p className="a-hint">Chưa có đầu nối nào được khai báo.</p>
          ) : (
            <ul className="a-list acl-conn">
              {stats.map((s) => (
                <li key={s.code}>
                  <span className="a-cell2">
                    <span>{nameOf(s.code)}</span>
                    <span className="a-cell2__sub tn">
                      {formatInt(s.calls)} lượt · p95 {s.p95 === null ? "—" : `${formatInt(s.p95)} ms`}
                    </span>
                  </span>
                  <span className={s.successPct === 0 ? "tn a-text-e" : "tn"}>{formatPercent(s.successPct)}</span>
                </li>
              ))}
            </ul>
          )}
        </div>
      </Panel>
      <Panel title="Dữ liệu ghi trong nhật ký" id="acl-data" mock={false}>
        <div className="a-pad">
          <ul className="a-list a-i-rules acl-rules">
            <li>
              <EyeOff size={15} aria-hidden="true" />
              <span>
                Nhật ký <strong>không chứa dữ liệu cá nhân nguyên bản</strong>: không số định danh, không họ tên, không số điện thoại, không nội
                dung giấy tờ.
              </span>
            </li>
            <li>
              <Database size={15} aria-hidden="true" />
              <span>
                Chỉ lưu <strong>mã tham chiếu</strong>: mã hồ sơ, mã thửa đất, mã lượt gọi, mã cán bộ. Muốn xem nội dung phải mở đúng hồ sơ và
                việc mở đó cũng được ghi nhật ký.
              </span>
            </li>
            <li>
              <Ban size={15} aria-hidden="true" />
              <span>
                Thân bản gọi và thân bản trả <strong>không được lưu</strong>. Khi cần điều tra sự cố, bật ghi tạm có thời hạn tối đa 60 phút cho
                một đầu nối, cần người phê duyệt khác người bật và có ghi nhật ký.
              </span>
            </li>
            <li>
              <Lock size={15} aria-hidden="true" />
              <span>
                Nhật ký là bảng <strong>chỉ ghi thêm</strong>, không sửa và không xoá từng bản ghi.
              </span>
            </li>
          </ul>
        </div>
      </Panel>
      <RetentionPanel />
      <Panel title="Hạn mức gọi" id="acl-limits" mock={false} aside={<Badge tone="w">Đề xuất, chưa chốt</Badge>}>
        <div className="a-pad">
          {/* CẦN CHỐT: docs/05 mục 5.9 — số lần thử lại và giãn cách là đề xuất, chưa đối chiếu hạn mức từng đối tác. Artboard ghi 3 lần
              (30 s · 2 phút · 10 phút), docs/05 đề xuất 5 lần; hiển thị theo docs/05. */}
          <dl className="a-i-sched">
            <div>
              <dt>Chi cục Thuế</dt>
              <dd>chờ thoả thuận kết nối</dd>
            </div>
            <div>
              <dt>VNPT iLIS</dt>
              <dd>theo hợp đồng kỹ thuật</dd>
            </div>
            <div>
              <dt>Số lần thử lại tối đa</dt>
              <dd className="tn">5</dd>
            </div>
            <div>
              <dt>Giãn cách thử lại</dt>
              <dd className="tn">30 giây · 2 phút · 8 phút · 30 phút · 2 giờ</dd>
            </div>
          </dl>
          <p className="a-hint acl-gap">
            Lỗi xung đột dữ liệu không thử lại mà vào hàng đợi lỗi ở màn{" "}
            <Link className="a-link" href="/admin/tich-hop">
              Tích hợp hệ thống
            </Link>{" "}
            để cán bộ quyết định cách xử lý. Màn này không xử lý hàng đợi đó.
          </p>
        </div>
      </Panel>
    </>
  );
}

/** A-14 Nhật ký gọi kết nối — theo ApiCallLog.dc.html. */
export function ApiCallLogPage() {
  const can = useCan();
  const integ = useIntegrations();
  const [cursors, setCursors] = useState<(string | undefined)[]>([undefined]);
  const [filters, setFilters] = useState<ApiCallFilters>(EMPTY_FILTERS);
  const [exportOpen, setExportOpen] = useState(false);
  const pageIndex = cursors.length - 1;
  const q = useApiCalls(cursors[pageIndex]);
  const endpoints = integ.data?.data ?? [];
  const nameOf = (code: string | undefined) => endpoints.find((e) => e.code === code)?.name ?? code ?? "—";
  const allRows = q.data?.data ?? [];
  const rows = applyFilters(allRows, filters);
  const denied = endpoints.filter((e) => e.status === "not_connected");
  const next = q.data?.meta?.next_cursor ?? null;

  return (
    <>
      <PageBar
        lead={
          <p className="a-sub">
            Lượt gọi giữa sàn và {endpoints.length === 8 ? "tám" : "các"} hệ thống bên ngoài · chỉ lưu mã tham chiếu, không lưu dữ liệu cá nhân
            nguyên bản
          </p>
        }
        actions={
          <>
            {can("integration.log.export") ? (
              <Button variant="secondary" size="sm" onClick={() => setExportOpen(true)}>
                Kết xuất theo bộ lọc
              </Button>
            ) : null}
            <ButtonLink variant="secondary" size="sm" href="/admin/tich-hop">
              Trạng thái đầu nối
            </ButtonLink>
          </>
        }
      />
      <Stats data={integ.data} />
      <div className="a-i-grid">
        <div className="a-i-main">
          <Panel title="Lượt gọi gần nhất" id="acl-calls">
            <FilterBar value={filters} endpoints={endpoints} onApply={setFilters} />
            <p className="a-hint a-pad acl-note">
              {/* CẦN CHỐT: T3.3-APICALL-FILTER — GET /admin/integrations/api-calls chưa khai tham số lọc (docs/04 mục 3.18 có nêu). */}
              Bộ lọc áp trên các lượt gọi của trang đang xem. Lọc trên toàn bộ nhật ký sẽ có khi máy chủ nhận tham số lọc.
            </p>
            <QueryBlock
              query={q}
              blockName="Lượt gọi gần nhất"
              forbiddenWhat="xem nhật ký gọi kết nối"
              isEmpty={(d) => (d.data ?? []).length === 0}
              empty={{ title: "Chưa có lượt gọi nào", reason: "Nhật ký chưa ghi lượt gọi nào tới hệ thống bên ngoài trong phạm vi của bạn." }}
            >
              {() =>
                rows.length === 0 ? (
                  <EmptyState
                    title="Không có lượt gọi khớp bộ lọc"
                    reason={`Bộ lọc đang áp: ${filterText(filters, nameOf)}.`}
                    action={
                      <Button variant="secondary" size="sm" onClick={() => setFilters(EMPTY_FILTERS)}>
                        Xoá bộ lọc
                      </Button>
                    }
                  />
                ) : (
                  <CallTable rows={rows} nameOf={nameOf} />
                )
              }
            </QueryBlock>
            <div className="acl-pager">
              <span className="a-hint">
                Hiển thị {formatInt(rows.length)} lượt gọi · trang {formatInt(pageIndex + 1)}
              </span>
              <span className="acl-pager__btns">
                <Button variant="secondary" size="sm" disabled={pageIndex === 0 || q.isFetching} onClick={() => setCursors(cursors.slice(0, -1))}>
                  Trước
                </Button>
                <Button variant="secondary" size="sm" disabled={!next || q.isFetching} onClick={() => next && setCursors([...cursors, next])}>
                  Sau
                </Button>
              </span>
            </div>
          </Panel>
          {denied.length > 0 ? (
            <section className="cd a-block acl-denied" aria-labelledby="acl-denied">
              <div className="a-block__head">
                <h2 id="acl-denied" className="sec">
                  {denied.length === 2 ? "Hai đầu nối trả mã 403" : `${formatInt(denied.length)} đầu nối trả mã 403`}
                </h2>
              </div>
              <div className="a-pad">
                <p className="a-hint">
                  {denied.map((d) => d.name ?? d.code).join(" và ")} chưa được cấp quyền truy cập. Lượt gọi vẫn được ghi nhật ký để chứng minh sàn
                  đã cố gắng tra cứu tự động trước khi chuyển sang nhập tay.
                </p>
                <ul className="a-list a-i-missing acl-gap">
                  {denied.map((d) => (
                    <li key={d.code}>
                      <p className="a-i-missing__name">{d.name ?? d.code}</p>
                      <p className="a-hint">{d.risk_note ?? (d.sync_mode === "manual_entry" ? "Đang nhập tay" : "Chưa có ghi chú rủi ro.")}</p>
                    </li>
                  ))}
                </ul>
              </div>
            </section>
          ) : null}
        </div>
        <div className="a-i-side">
          <Side endpoints={endpoints} rows={allRows} nameOf={(c) => nameOf(c)} />
        </div>
      </div>
      {exportOpen ? <ExportDialog filters={filters} onClose={() => setExportOpen(false)} /> : null}
    </>
  );
}
