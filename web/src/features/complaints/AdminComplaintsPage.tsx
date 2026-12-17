"use client";

import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable } from "@/design";
import { Flash, FormDialog, ReasonField, requireText } from "@/features/admin/common/FormDialog";
import { useCan } from "@/features/admin/common/useCan";
import { PageBar, Panel, StatRow } from "@/features/admin/common/ui";
import { useOfficer } from "@/layout/useOfficer";
import { formatDate, formatDateTime, formatInt } from "@/lib/format";
import {
  COMPLAINT_STATUS_VIEW,
  COMPLAINT_TYPE_INFO,
  COMPLAINT_TYPES,
  CONCLUSION_LABEL,
  reporterText,
  type Complaint,
  type ComplaintStatus,
  type ComplaintType,
  type Conclusion,
} from "./complaintModel";

const KEY = ["admin", "complaints"] as const;
type Dialog = { kind: "assign" | "respond"; c: Complaint };

function AssignDialog({ c, onClose, onDone }: { c: Complaint; onClose: () => void; onDone: (m: string) => void }) {
  const qc = useQueryClient();
  const [unit, setUnit] = useState(c.assigned_unit ?? "");
  const [note, setNote] = useState("");
  return (
    <FormDialog
      title={`Chuyển đơn vị giải trình — ${c.complaint_code ?? ""}`}
      lead={<p>Người giải quyết khiếu nại không được là người đã ra quyết định bị khiếu nại (BR-071); máy chủ kiểm khi phân công.</p>}
      submitLabel="Chuyển đơn vị"
      onClose={onClose}
      validate={() => requireText(unit, "Đơn vị giải trình")}
      onSubmit={() => unwrap(api.transaction.POST("/admin/complaints/{id}/assign", { params: { path: { id: c.id ?? "" } }, body: { assigned_unit: unit.trim(), note: note.trim() || null } }))}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: KEY });
        onDone(`Đã chuyển ${c.complaint_code ?? ""} cho ${unit.trim()} giải trình.`);
      }}
    >
      <label className="field">
        <span className="field__label">Đơn vị giải trình <span className="field__req">(bắt buộc)</span></span>
        <input className="field__control" value={unit} onChange={(e) => setUnit(e.target.value)} />
      </label>
      <div className="field">
        <label className="field__label" htmlFor="kn-as-note">Ghi chú</label>
        <textarea id="kn-as-note" className="field__control a-textarea" rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
    </FormDialog>
  );
}

function RespondDialog({ c, onClose, onDone }: { c: Complaint; onClose: () => void; onDone: (m: string) => void }) {
  const qc = useQueryClient();
  const [content, setContent] = useState("");
  const [basis, setBasis] = useState("");
  const [conclusion, setConclusion] = useState<Conclusion | "">("");
  const [no, setNo] = useState("");
  const [final, setFinal] = useState(true);
  return (
    <FormDialog
      title={`Văn bản trả lời — ${c.complaint_code ?? ""}`}
      lead={<p>Văn bản trả lời là của đơn vị có thẩm quyền, bắt buộc nêu căn cứ pháp lý. Sàn không phán quyết tranh chấp giữa các bên.</p>}
      submitLabel="Lưu văn bản trả lời"
      onClose={onClose}
      validate={() => requireText(content, "Nội dung trả lời", 10) ?? requireText(basis, "Căn cứ pháp lý", 5) ?? (conclusion ? null : "Chọn kết luận.")}
      onSubmit={() =>
        unwrap(
          api.transaction.POST("/admin/complaints/{id}/responses", {
            params: { path: { id: c.id ?? "" } },
            body: { content: content.trim(), legal_basis: basis.trim(), conclusion: conclusion as Conclusion, response_no: no.trim() || null, is_final: final },
          }),
        )
      }
      onDone={() => {
        void qc.invalidateQueries({ queryKey: KEY });
        onDone(`Đã lưu văn bản trả lời ${c.complaint_code ?? ""}.`);
      }}
    >
      <label className="field">
        <span className="field__label">Kết luận <span className="field__req">(bắt buộc)</span></span>
        <select className="field__control" value={conclusion} onChange={(e) => setConclusion(e.target.value as Conclusion | "")}>
          <option value="">Chọn kết luận</option>
          {(Object.keys(CONCLUSION_LABEL) as Conclusion[]).map((k) => (
            <option key={k} value={k}>{CONCLUSION_LABEL[k]}</option>
          ))}
        </select>
      </label>
      <ReasonField label="Nội dung trả lời" value={content} onChange={setContent} rows={4} />
      <ReasonField label="Căn cứ pháp lý" value={basis} onChange={setBasis} rows={2} />
      <label className="field">
        <span className="field__label">Số văn bản</span>
        <input className="field__control" value={no} onChange={(e) => setNo(e.target.value)} />
      </label>
      <label className="a-check">
        <input type="checkbox" checked={final} onChange={(e) => setFinal(e.target.checked)} />
        Văn bản trả lời cuối cùng (đóng vụ việc, gửi kết quả cho công dân)
      </label>
    </FormDialog>
  );
}

function Detail({ c, onAction }: { c: Complaint; onAction: (d: Dialog) => void }) {
  const can = useCan();
  const roles = useOfficer().data?.roles ?? [];
  const open = c.status === "submitted" || c.status === "processing";
  const st = COMPLAINT_STATUS_VIEW[c.status ?? "submitted"];
  return (
    <Panel title={`${c.complaint_code ?? ""} — ${c.title ?? ""}`} id="kn-detail" aside={<Badge tone={st.tone}>{st.label}</Badge>}>
      <div className="a-pad a-stack">
        <p className="a-sub">
          {c.complaint_type ? COMPLAINT_TYPE_INFO[c.complaint_type].label : "—"} · Người gửi: {reporterText(c)}
          {c.case_code ? ` · hồ sơ ${c.case_code}` : ""} · lần {c.appeal_round ?? 1}
        </p>
        {c.content ? <p className="a-preview__body">{c.content}</p> : null}
        <p className="a-sub tn">
          Gửi {formatDateTime(c.submitted_at)} · Hạn trả lời {formatDate(c.due_at)}
          {c.assigned_unit ? ` · Đơn vị giải trình: ${c.assigned_unit}` : ""}
        </p>
        {c.filed_after_deadline ? <p className="a-warn">Khiếu nại gửi sau thời hiệu 30 ngày kể từ ngày nhận quyết định (BR-074).</p> : null}
        {(c.responses ?? []).map((r, i) => (
          <div key={`${r.response_no ?? i}-${r.responded_at}`} className="cd a-pad">
            <p className="a-setting__name">{CONCLUSION_LABEL[r.conclusion as Conclusion] ?? r.conclusion} · {r.responded_by_unit}</p>
            <p>{r.content}</p>
            <p className="a-sub">Căn cứ: {r.legal_basis} · {formatDateTime(r.responded_at)}{r.response_no ? ` · số ${r.response_no}` : ""}</p>
          </div>
        ))}
        {open && can("complaint.handle") ? (
          <div className="a-actions">
            {roles.includes("unit_leader") ? <Button variant="secondary" size="sm" onClick={() => onAction({ kind: "assign", c })}>Chuyển đơn vị giải trình</Button> : null}
            {roles.some((r) => r === "verification_officer" || r === "unit_leader") ? <Button size="sm" onClick={() => onAction({ kind: "respond", c })}>Lưu văn bản trả lời</Button> : null}
          </div>
        ) : null}
      </div>
    </Panel>
  );
}

/**
 * A-22 Xử lý phản ánh, kiến nghị, khiếu nại, tố cáo (/admin/phan-anh, docs/07 A-22, đề xuất của tài liệu ở T4.C3).
 * Không có artboard, không có mục điều hướng; vào từ A-01 và A-03 (ComplaintsEntry). Dựng theo docs/04 mục 3.11.
 * CẦN CHỐT: CC-236. Danh tính người tố cáo che khi API trả identity_hidden (BR-072).
 */
export function AdminComplaintsPage() {
  const [type, setType] = useState<"" | ComplaintType>("");
  const [status, setStatus] = useState<"" | ComplaintStatus>("");
  const [overdue, setOverdue] = useState(false);
  const [openId, setOpenId] = useState<string | null>(null);
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [flash, setFlash] = useState<string | null>(null);
  const q = useQuery({
    queryKey: [...KEY, type, status, overdue],
    queryFn: () =>
      unwrap(
        api.transaction.GET("/admin/complaints", {
          params: { query: { page: 1, page_size: 100, ...(type ? { complaint_type: [type] } : {}), ...(status ? { status: [status] } : {}), ...(overdue ? { overdue: true } : {}) } },
        }),
      ),
  });
  const done = (m: string) => {
    setDialog(null);
    setFlash(m);
  };
  return (
    <>
      <PageBar lead={<p className="a-sub">Sàn tiếp nhận và lưu văn bản trả lời của cơ quan có thẩm quyền; sàn không phán quyết tranh chấp.</p>} />
      <Flash text={flash} onClose={() => setFlash(null)} />
      <QueryBlock query={q} blockName="Phản ánh, khiếu nại, tố cáo" forbiddenWhat="xử lý phản ánh, khiếu nại, tố cáo">
        {(d) => {
          const rows = d.data ?? [];
          const open = rows.find((c) => c.id === openId);
          return (
            <>
              <StatRow
                label="Số liệu phản ánh, khiếu nại"
                items={[
                  ...COMPLAINT_TYPES.map((t) => ({ label: COMPLAINT_TYPE_INFO[t].label, value: formatInt(rows.filter((c) => c.complaint_type === t).length) })),
                  { label: "Quá hạn trả lời", value: formatInt(rows.filter((c) => c.overdue).length), tone: rows.some((c) => c.overdue) ? ("e" as const) : undefined },
                ]}
              />
              <Panel title="Danh sách văn bản" id="kn-list">
                <div className="a-filters">
                  <select className="field__control" aria-label="Lọc theo loại" value={type} onChange={(e) => setType(e.target.value as "" | ComplaintType)}>
                    <option value="">Mọi loại</option>
                    {COMPLAINT_TYPES.map((t) => (
                      <option key={t} value={t}>{COMPLAINT_TYPE_INFO[t].label}</option>
                    ))}
                  </select>
                  <select className="field__control" aria-label="Lọc theo trạng thái" value={status} onChange={(e) => setStatus(e.target.value as "" | ComplaintStatus)}>
                    <option value="">Mọi trạng thái</option>
                    {(Object.keys(COMPLAINT_STATUS_VIEW) as ComplaintStatus[]).filter((s) => s !== "draft").map((s) => (
                      <option key={s} value={s}>{COMPLAINT_STATUS_VIEW[s].label}</option>
                    ))}
                  </select>
                  <label className="a-filter-check">
                    <input type="checkbox" checked={overdue} onChange={(e) => setOverdue(e.target.checked)} /> Chỉ quá hạn
                  </label>
                </div>
                <DataTable
                  caption="Danh sách văn bản"
                  rows={rows}
                  rowKey={(c) => c.id ?? ""}
                  totalItems={d.meta?.total_items}
                  unitLabel="văn bản"
                  empty={{ title: "Không có văn bản nào khớp bộ lọc", reason: "Văn bản trong phạm vi địa bàn của bạn sẽ hiện ở đây." }}
                  columns={[
                    { key: "c", header: "Mã", render: (c) => <span className="mono">{c.complaint_code}</span> },
                    { key: "t", header: "Loại", render: (c) => (c.complaint_type ? COMPLAINT_TYPE_INFO[c.complaint_type].short : "—") },
                    { key: "ti", header: "Tiêu đề", render: (c) => c.title },
                    { key: "p", header: "Người gửi", render: (c) => (c.identity_hidden ? <Badge tone="m">Danh tính được bảo vệ</Badge> : reporterText(c)) },
                    { key: "h", header: "Hồ sơ", render: (c) => (c.case_code ? <span className="mono">{c.case_code}</span> : "—") },
                    { key: "d", header: "Hạn trả lời", render: (c) => <span className={c.overdue ? "tn a-text-e" : "tn"}>{formatDate(c.due_at)}</span> },
                    { key: "s", header: "Trạng thái", render: (c) => <Badge tone={COMPLAINT_STATUS_VIEW[c.status ?? "submitted"].tone}>{COMPLAINT_STATUS_VIEW[c.status ?? "submitted"].label}</Badge> },
                    {
                      key: "x",
                      header: "Thao tác",
                      render: (c) => (
                        <Button variant="secondary" size="sm" onClick={() => setOpenId(c.id ?? null)} aria-label={`Mở ${c.complaint_code ?? ""}`}>
                          Mở
                        </Button>
                      ),
                    },
                  ]}
                />
              </Panel>
              {open ? <Detail c={open} onAction={setDialog} /> : null}
            </>
          );
        }}
      </QueryBlock>
      {dialog?.kind === "assign" ? <AssignDialog c={dialog.c} onClose={() => setDialog(null)} onDone={done} /> : null}
      {dialog?.kind === "respond" ? <RespondDialog c={dialog.c} onClose={() => setDialog(null)} onDone={done} /> : null}
    </>
  );
}
