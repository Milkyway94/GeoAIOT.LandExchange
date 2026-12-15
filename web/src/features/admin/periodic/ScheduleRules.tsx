"use client";

import { useQueryClient, type UseQueryResult } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Button } from "@/design";
import { formatInt } from "@/lib/format";
import { FormDialog } from "../common/FormDialog";
import { useCan } from "../common/useCan";
import { Panel } from "../common/ui";
import { FREQUENCY_LABEL, type Schedule } from "./periodicModel";

type SchedulesBody = { data?: Schedule[] };

function ScheduleDialog({ s, onClose, onDone }: { s: Schedule; onClose: () => void; onDone: (m: string) => void }) {
  const qc = useQueryClient();
  const [days, setDays] = useState(String(s.due_offset_days ?? ""));
  return (
    <FormDialog
      title={`Thời hạn nộp — ${s.name}`}
      lead={<p>Số ngày sau ngày chốt số liệu của kỳ. Hạn này là mốc Sở tạm đặt trong hệ thống; thay đổi được ghi nhật ký kiểm toán.</p>}
      submitLabel="Lưu thời hạn"
      onClose={onClose}
      validate={() => (/^\d+$/.test(days.trim()) ? null : "Nhập số ngày là số nguyên không âm.")}
      onSubmit={() =>
        unwrap(
          api.reporting.PUT("/admin/periodic-report-schedules/{code}", {
            params: { path: { code: s.code ?? "" }, header: { "If-Match": String(s.version ?? "") } },
            body: { due_offset_days: Number(days.trim()) },
          }),
        )
      }
      onDone={() => {
        void qc.invalidateQueries({ queryKey: ["admin", "periodic-reports"] });
        onDone(`Đã lưu thời hạn nộp của ${s.name}.`);
      }}
    >
      <div className="field">
        <label className="field__label" htmlFor="sch-days">
          Số ngày sau ngày chốt <span className="field__req">(bắt buộc)</span>
        </label>
        <input id="sch-days" className="field__control" inputMode="numeric" value={days} onChange={(e) => setDays(e.target.value)} />
      </div>
    </FormDialog>
  );
}

/** Quy tắc chốt số liệu và cấu hình kỳ, thời hạn nộp (periodic_report.schedule.update, chỉ system_admin). */
export function ScheduleRules({ query, onDone }: { query: UseQueryResult<SchedulesBody>; onDone: (m: string) => void }) {
  const can = useCan();
  const [editing, setEditing] = useState<Schedule | null>(null);
  return (
    <Panel title="Quy tắc chốt số liệu" id="pr-rules" mock={false}>
      <div className="a-pad a-stack">
        <ul className="a-list a-hint">
          <li>Kỳ tháng chốt số đến ngày cuối tháng; kỳ quý chốt số đến ngày cuối quý.</li>
          <li>Báo cáo đã nộp khoá, chỉ đọc. Cần sửa thì lập bản đính chính, không sửa bản cũ.</li>
          <li>Mọi lần lập và nộp đều vào nhật ký kiểm toán.</li>
        </ul>
        <QueryBlock query={query} blockName="Lịch kỳ báo cáo" isEmpty={(d) => (d.data ?? []).length === 0} empty={{ title: "Chưa có lịch kỳ báo cáo", reason: "Chưa khai báo kỳ và thời hạn nộp." }}>
          {(d) => (
            <ul className="a-list">
              {(d.data ?? []).map((s) => (
                <li key={s.code} className="a-row-between">
                  <span>
                    {s.name}
                    <span className="a-sub">
                      {" "}
                      · {s.frequency ? FREQUENCY_LABEL[s.frequency] : "—"} · hạn {formatInt(s.due_offset_days ?? null)} ngày sau chốt
                      {s.is_active === false ? " · đang tạm dừng" : ""}
                    </span>
                  </span>
                  {can("periodic_report.schedule.update") ? (
                    <Button variant="secondary" size="sm" onClick={() => setEditing(s)} aria-label={`Sửa thời hạn ${s.name}`}>
                      Sửa
                    </Button>
                  ) : null}
                </li>
              ))}
            </ul>
          )}
        </QueryBlock>
      </div>
      {editing ? (
        <ScheduleDialog
          s={editing}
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
