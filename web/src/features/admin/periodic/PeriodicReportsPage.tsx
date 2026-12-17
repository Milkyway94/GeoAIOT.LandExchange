"use client";

import { useQuery, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable } from "@/design";
import { formatDate, formatDateTime, formatInt } from "@/lib/format";
import { Flash, FormDialog } from "../common/FormDialog";
import { CASE_TYPE_LABEL } from "../common/labels";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel, StatRow } from "../common/ui";
import { toBillion } from "../reports/reportModel";
import { ScheduleRules } from "./ScheduleRules";
import {
  canPrepare,
  countReports,
  figuresOf,
  FREQUENCY_LABEL,
  isClosed,
  PERIODIC_STATUS_VIEW,
  type Frequency,
  type PeriodicReport,
  type PeriodicStatus,
  type Schedule,
} from "./periodicModel";
import { localityText } from "@/lib/locality";

/** Dòng cơ quan trên mẫu báo cáo: "Uỷ ban nhân dân <địa phương> · Sở Nông nghiệp và Môi trường" (task T4.27); chưa cấu hình tên địa phương thì chỉ tên Sở. */
function periodicReportOrg(): string {
  const { locality } = localityText();
  return locality ? `Uỷ ban nhân dân ${locality} · Sở Nông nghiệp và Môi trường` : "Sở Nông nghiệp và Môi trường";
}

const KEY = ["admin", "periodic-reports"] as const;
const SYNC_QUEUE_HREF = "/admin/tich-hop#hang-doi";

export function useSchedules() {
  return useQuery({
    queryKey: [...KEY, "schedules"],
    queryFn: () => unwrap(api.reporting.GET("/admin/periodic-report-schedules", { params: { query: { page: 1, page_size: 100 } } })),
  });
}

function usePeriodicReports() {
  return useQuery({
    queryKey: [...KEY, "list"],
    queryFn: () => unwrap(api.reporting.GET("/admin/periodic-reports", { params: { query: { page: 1, page_size: 100 } } })),
  });
}

function PrepareDialog({ report, name, onClose, onDone }: { report: PeriodicReport; name: string; onClose: () => void; onDone: (m: string) => void }) {
  const qc = useQueryClient();
  const [notes, setNotes] = useState("");
  return (
    <FormDialog
      title={`Lập báo cáo — ${name}, ${report.period_label ?? ""}`}
      lead={
        <p>
          Hệ thống tính số liệu của kỳ từ cùng nguồn với màn Báo cáo và thống kê, chốt theo mốc kỳ ({formatDate(report.period_from)} –{" "}
          {formatDate(report.period_to)}). Lập và chốt kỳ là hai bước của hai mã quyền khác nhau.
        </p>
      }
      submitLabel={report.status === "preparing" ? "Lập lại với số liệu mới" : "Lập báo cáo"}
      onClose={onClose}
      onSubmit={() =>
        unwrap(
          api.reporting.POST("/admin/periodic-reports/{id}/prepare", {
            params: { path: { id: report.id ?? "" }, header: { "If-Match": String(report.version ?? "") } },
            body: { notes: notes.trim() || null },
          }),
        )
      }
      onDone={() => {
        void qc.invalidateQueries({ queryKey: KEY });
        onDone(`Đã lập báo cáo ${name}, ${report.period_label ?? ""}. Báo cáo chưa nộp cho đến khi được chốt và ký.`);
      }}
    >
      <div className="field">
        <label className="field__label" htmlFor="pr-notes">
          Ghi chú của người lập
        </label>
        <textarea id="pr-notes" className="field__control a-textarea" rows={3} value={notes} onChange={(e) => setNotes(e.target.value)} />
      </div>
    </FormDialog>
  );
}

function Preview({ report, name, onPrepare, canPrep }: { report: PeriodicReport; name: string; onPrepare: () => void; canPrep: boolean }) {
  const fg = figuresOf(report);
  const status = report.status as PeriodicStatus;
  return (
    <Panel title={`Xem trước — ${name}, ${report.period_label ?? ""}`} id="pr-preview" aside={<Badge tone={PERIODIC_STATUS_VIEW[status].tone}>{PERIODIC_STATUS_VIEW[status].label}</Badge>}>
      <div className="a-pad a-stack">
        <p className="a-sub">
          Bản lập ngày {formatDateTime(report.prepared_at)} bởi {report.prepared_by?.full_name ?? "—"}. Số liệu chốt đến {formatDate(report.period_to)}.
        </p>
        <div className="a-doc">
          <p className="a-doc__org">{periodicReportOrg()}</p>
          <p className="a-doc__title">{name.toUpperCase()}</p>
          <p className="a-sub">Kỳ báo cáo: {report.period_label} · Số liệu chốt đến {formatDate(report.period_to)}</p>
          <dl className="a-kv a-kv--grid3">
            <div><dt>Số hồ sơ trong kỳ</dt><dd className="tn a-kv__big">{formatInt(fg.case_count ?? null)}</dd></div>
            <div><dt>Tổng giá trị (tỷ đồng)</dt><dd className="tn a-kv__big">{toBillion(fg.total_value_vnd)}</dd></div>
            <div><dt>Thu ngân sách (tỷ đồng)</dt><dd className="tn a-kv__big">{toBillion(fg.revenue_total_vnd)}</dd></div>
          </dl>
          {fg.by_case_type?.length ? (
            <ul className="a-list">
              {fg.by_case_type.map((t) => (
                <li key={t.case_type} className="a-row-between">
                  <span>{CASE_TYPE_LABEL[t.case_type] ?? t.case_type}</span>
                  <span className="tn">
                    {formatInt(t.case_count)} hồ sơ · từ chối {formatInt(t.rejected_count ?? null)} · trả lại {formatInt(t.returned_count ?? null)}
                  </span>
                </li>
              ))}
            </ul>
          ) : null}
          {fg.notes ? <p className="a-sub">Ghi chú: {fg.notes}</p> : null}
        </div>
        <p className="a-hint">Bố cục và chỉ tiêu trên theo cấu trúc nội bộ. Khi có biểu mẫu chính thức, hệ thống sẽ ánh xạ lại từng chỉ tiêu; số liệu không phải tính lại.</p>
        <div className="a-actions">
          {/* CẦN CHỐT: cách nộp báo cáo (docs/07 A-20) quyết định phần ký số; chưa dựng nút chốt và ký. */}
          <DisabledAction label="Ký số và đánh dấu đã nộp" reason="Cách nộp báo cáo chưa chốt nên chưa ký và nộp được." />
          {canPrep && !isClosed(status) ? (
            <Button variant="secondary" size="sm" onClick={onPrepare}>
              Lập lại với số liệu mới
            </Button>
          ) : null}
        </div>
      </div>
    </Panel>
  );
}

function SubmissionOptions() {
  const rows = [
    ["Xuất tệp rồi nộp", "Sàn xuất tệp theo biểu mẫu, cán bộ ký số và nộp qua hệ thống của cơ quan cấp trên. Ít phụ thuộc nhất."],
    ["Nhập tay vào hệ thống của cơ quan cấp trên", "Sàn chỉ hiển thị số liệu để cán bộ nhập lại. Rủi ro sai số khi nhập."],
    ["Kết nối trực tiếp", "Sàn gọi thẳng sang hệ thống nhận báo cáo. Cần tài liệu kỹ thuật và quyền truy cập, hiện chưa có."],
  ];
  return (
    <Panel title="Cách nộp" id="pr-submit" aside={<Badge tone="w">Chưa chốt</Badge>} mock={false}>
      <div className="a-pad a-stack">
        <p className="a-hint">Ba phương án đang để ngỏ. Chọn phương án nào ảnh hưởng tới phần kết xuất và chữ ký số, nên cần chốt trước khi làm phần này.</p>
        <ol className="a-list">
          {rows.map(([t, d]) => (
            <li key={t}>
              <p className="a-setting__name">{t}</p>
              <p className="a-sub">{d}</p>
            </li>
          ))}
        </ol>
      </div>
    </Panel>
  );
}

type FreqFilter = "" | Frequency;

/** A-20 Báo cáo định kỳ theo biểu mẫu — theo PeriodicReports.dc.html. */
export function PeriodicReportsPage() {
  const can = useCan();
  const list = usePeriodicReports();
  const sch = useSchedules();
  const [freq, setFreq] = useState<FreqFilter>("");
  const [status, setStatus] = useState<"" | PeriodicStatus>("");
  const [selected, setSelected] = useState<string | null>(null);
  const [preparing, setPreparing] = useState<PeriodicReport | null>(null);
  const [flash, setFlash] = useState<string | null>(null);
  const schedules: Schedule[] = sch.data?.data ?? [];
  const nameOf = (code: string | undefined) => schedules.find((s) => s.code === code)?.name ?? code ?? "—";
  const canPrep = can("periodic_report.prepare");
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Báo cáo phải nộp theo biểu mẫu của cơ quan cấp trên: có kỳ, có hạn, có người lập và có dấu vết đã nộp.</p>}
        actions={<DisabledAction label="Lập báo cáo kỳ mới" reason="Kỳ báo cáo do lịch kỳ tạo sẵn; lập từng kỳ bằng nút trong bảng." />}
      />
      <Flash text={flash} onClose={() => setFlash(null)} />
      <QueryBlock query={list} blockName="Kỳ báo cáo" forbiddenWhat="xem báo cáo định kỳ">
        {(d) => {
          const rows = d.data ?? [];
          const c = countReports(rows, schedules);
          const fq = Object.entries(c.byFrequency).map(([k, n]) => `${formatInt(n)} ${FREQUENCY_LABEL[k as Frequency].toLowerCase()}`).join(" · ");
          const filtered = rows.filter(
            (r) => (!status || r.status === status) && (!freq || schedules.find((s) => s.code === r.schedule_code)?.frequency === freq),
          );
          const current = rows.find((r) => r.id === selected) ?? rows.find((r) => r.status === "preparing");
          const overdue = rows.filter((r) => r.status === "overdue");
          return (
            <>
              <StatRow
                label="Số liệu kỳ báo cáo"
                items={[
                  { label: "Kỳ báo cáo đang theo dõi", value: formatInt(d.meta?.total_items ?? c.total), note: fq || undefined },
                  { label: "Đã nộp", value: formatInt(c.finalized) },
                  { label: "Chưa lập", value: formatInt(c.notStarted) },
                  { label: "Quá hạn", value: formatInt(c.overdue), tone: c.overdue > 0 ? "e" : undefined },
                ]}
              />
              <p className="cd a-warn" role="note">
                Danh mục biểu mẫu báo cáo và số hiệu từng biểu mẫu chưa được cung cấp. Cột biểu mẫu để trống; bố cục báo cáo đang theo cấu trúc nội bộ và
                sẽ thay bằng biểu mẫu chính thức khi có. Hạn nộp đang hiển thị theo mốc do Sở tạm đặt trong hệ thống, không phải hạn đã được xác nhận.
              </p>
              <div className="a-cases">
                <div className="a-stack">
                  <Panel title="Kỳ báo cáo" id="pr-list">
                    <div className="a-filters">
                      <select className="field__control" aria-label="Lọc theo kỳ" value={freq} onChange={(e) => setFreq(e.target.value as FreqFilter)}>
                        <option value="">Mọi kỳ</option>
                        {(Object.keys(FREQUENCY_LABEL) as Frequency[]).map((k) => (
                          <option key={k} value={k}>{FREQUENCY_LABEL[k]}</option>
                        ))}
                      </select>
                      <select className="field__control" aria-label="Lọc theo trạng thái" value={status} onChange={(e) => setStatus(e.target.value as "" | PeriodicStatus)}>
                        <option value="">Mọi trạng thái</option>
                        {(Object.keys(PERIODIC_STATUS_VIEW) as PeriodicStatus[]).map((k) => (
                          <option key={k} value={k}>{PERIODIC_STATUS_VIEW[k].label}</option>
                        ))}
                      </select>
                    </div>
                    <DataTable
                      caption="Kỳ báo cáo"
                      rows={filtered}
                      rowKey={(r) => r.id ?? ""}
                      totalItems={filtered.length}
                      unitLabel="kỳ"
                      empty={{ title: "Không có kỳ báo cáo nào khớp bộ lọc", reason: "Đổi bộ lọc kỳ hoặc trạng thái để xem kỳ khác." }}
                      columns={[
                        {
                          key: "n",
                          header: "Báo cáo và biểu mẫu",
                          render: (r) => (
                            <span className="a-cell2">
                              <strong>{nameOf(r.schedule_code)}</strong>
                              <span className="a-cell2__sub">Biểu mẫu — Chờ Sở cung cấp</span>
                            </span>
                          ),
                        },
                        { key: "p", header: "Kỳ", render: (r) => r.period_label ?? "—" },
                        {
                          key: "d",
                          header: "Hạn nộp",
                          render: (r) => (
                            <span className="a-cell2">
                              <span className="tn">{formatDate(r.due_at)}</span>
                              {r.due_at ? <span className="a-cell2__sub">Mốc Sở tạm đặt</span> : null}
                            </span>
                          ),
                        },
                        { key: "s", header: "Trạng thái", render: (r) => <Badge tone={PERIODIC_STATUS_VIEW[r.status as PeriodicStatus].tone}>{PERIODIC_STATUS_VIEW[r.status as PeriodicStatus].label}</Badge> },
                        { key: "by", header: "Người lập", render: (r) => r.prepared_by?.full_name ?? "—" },
                        {
                          key: "a",
                          header: "Thao tác",
                          render: (r) =>
                            r.status === "not_started" || r.status === "overdue" ? (
                              canPrep ? (
                                <Button size="sm" variant={r.status === "overdue" ? "primary" : "secondary"} onClick={() => setPreparing(r)}>
                                  {r.status === "overdue" ? "Lập ngay" : "Lập báo cáo"}
                                </Button>
                              ) : (
                                "—"
                              )
                            ) : (
                              <Button size="sm" variant="secondary" onClick={() => setSelected(r.id ?? null)}>
                                {isClosed(r.status) ? "Xem báo cáo" : "Xem trước"}
                              </Button>
                            ),
                        },
                      ]}
                    />
                  </Panel>
                  {current && current.prepared_at ? (
                    <Preview report={current} name={nameOf(current.schedule_code)} canPrep={canPrep && canPrepare(current.status)} onPrepare={() => setPreparing(current)} />
                  ) : null}
                </div>
                <aside className="a-cases__side">
                  <SubmissionOptions />
                  <Panel title="Khác gì màn Báo cáo & thống kê" id="pr-diff" mock={false}>
                    <div className="a-pad a-stack">
                      <p className="a-hint">Màn này là báo cáo phải nộp: có kỳ, có hạn, có người lập và có dấu vết đã nộp.</p>
                      <p className="a-hint">Màn Báo cáo và thống kê là báo cáo quản trị, xem bất kỳ lúc nào, không có hạn nộp.</p>
                      <p className="a-hint">Hai màn dùng cùng một nguồn số liệu. Báo cáo định kỳ chốt số theo mốc kỳ và không đổi sau khi lập.</p>
                      <Link className="a-link" href="/admin/bao-cao">Mở màn Báo cáo & thống kê →</Link>
                    </div>
                  </Panel>
                  <ScheduleRules query={sch} onDone={setFlash} />
                  <Panel title="Kỳ đang quá hạn" id="pr-overdue" mock={false}>
                    <div className="a-pad a-stack">
                      {overdue.length === 0 ? (
                        <p className="a-hint">Không có kỳ nào quá hạn.</p>
                      ) : (
                        <ul className="a-list">
                          {overdue.map((r) => (
                            <li key={r.id}>
                              {nameOf(r.schedule_code)}, {r.period_label}: hạn {formatDate(r.due_at)}, chưa lập.
                            </li>
                          ))}
                        </ul>
                      )}
                      <p className="a-sub">Nguyên nhân thường gặp: giao dịch nộp tiền chưa đối soát được với Kho bạc đang nằm ở hàng đợi lỗi đồng bộ.</p>
                      <Link className="a-link" href={SYNC_QUEUE_HREF}>Mở hàng đợi lỗi đồng bộ →</Link>
                    </div>
                  </Panel>
                </aside>
              </div>
            </>
          );
        }}
      </QueryBlock>
      {preparing ? (
        <PrepareDialog
          report={preparing}
          name={nameOf(preparing.schedule_code)}
          onClose={() => setPreparing(null)}
          onDone={(m) => {
            setSelected(preparing.id ?? null);
            setPreparing(null);
            setFlash(m);
          }}
        />
      ) : null}
    </>
  );
}
