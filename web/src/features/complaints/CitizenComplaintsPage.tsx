"use client";

import "./complaints.css";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useId, useRef, useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { errorMessage, fieldErrors, unwrap } from "@/api/errors";
import { Badge, Button } from "@/design";
import { CitizenBlock } from "@/features/citizen/shared/CitizenBlock";
import { formatDate } from "@/lib/format";
import {
  COMPLAINT_STATUS_VIEW,
  COMPLAINT_TYPE_INFO,
  COMPLAINT_TYPES,
  draftErrors,
  type Complaint,
  type ComplaintDraft,
} from "./complaintModel";

const EMPTY: ComplaintDraft = { type: null, caseId: "", title: "", content: "", confirmed: false };

function SentItem({ c }: { c: Complaint }) {
  const st = COMPLAINT_STATUS_VIEW[c.status ?? "submitted"];
  const last = c.responses?.[c.responses.length - 1];
  return (
    <li className="cd kn-item">
      <div className="kn-item__head">
        <span className="mono">{c.complaint_code}</span>
        <span className="cc-muted">{c.complaint_type ? COMPLAINT_TYPE_INFO[c.complaint_type].short : ""}</span>
        <Badge tone={st.tone}>{st.label}</Badge>
      </div>
      <p className="kn-item__title">{c.title}</p>
      <p className="cc-muted tn">
        Gửi ngày {formatDate(c.submitted_at)} · Hạn trả lời {formatDate(c.due_at)}
        {c.case_code ? ` · hồ sơ ${c.case_code}` : ""}
      </p>
      {c.filed_after_deadline ? <p className="kn-warn">Khiếu nại gửi sau thời hiệu 30 ngày kể từ ngày nhận quyết định; cơ quan vẫn nhận và xem xét.</p> : null}
      {last ? (
        <p className="kn-item__resp">
          {last.responded_by_unit}: {last.content} <span className="cc-muted">Căn cứ: {last.legal_basis}</span>
        </p>
      ) : c.assigned_unit ? (
        <p className="kn-item__resp">Cơ quan đã tiếp nhận và chuyển {c.assigned_unit} giải trình.</p>
      ) : null}
    </li>
  );
}

function NewForm({ onSent }: { onSent: (c: Complaint) => void }) {
  const qc = useQueryClient();
  const id = useId();
  const [d, setD] = useState<ComplaintDraft>(EMPTY);
  const [touched, setTouched] = useState(false);
  const key = useRef<string>(crypto.randomUUID());
  const cases = useQuery({ queryKey: ["cases", "for-complaint"], queryFn: () => unwrap(api.transaction.GET("/cases", { params: { query: { page: 1, page_size: 50 } } })) });
  const errs = touched ? draftErrors(d) : {};
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.transaction.POST("/complaints", {
          params: { header: { "Idempotency-Key": key.current } },
          body: { complaint_type: d.type!, case_id: d.caseId || null, title: d.title.trim(), content: d.content.trim(), declaration_confirmed: true },
        }),
      ),
    onSuccess: (r) => {
      void qc.invalidateQueries({ queryKey: ["complaints"] });
      key.current = crypto.randomUUID();
      setD(EMPTY);
      setTouched(false);
      if (r.data) onSent(r.data);
    },
  });
  const server = fieldErrors(m.error);
  function submit(e: FormEvent) {
    e.preventDefault();
    setTouched(true);
    if (Object.keys(draftErrors(d)).length === 0) m.mutate();
  }
  return (
    <form className="cd cc-block kn-form" onSubmit={submit} noValidate aria-label="Gửi phản ánh, kiến nghị, khiếu nại">
      <h2 className="cc-h2">Nội dung bạn muốn gửi</h2>
      <p className="cc-muted">Chọn đúng loại để hồ sơ được chuyển tới đúng bộ phận và áp đúng thời hạn trả lời theo luật.</p>
      <fieldset className="kn-types">
        <legend className="field__label">Loại văn bản <span className="field__req">(bắt buộc)</span></legend>
        {COMPLAINT_TYPES.map((t) => (
          <label key={t} className={d.type === t ? "kn-type is-on" : "kn-type"}>
            <input type="radio" name={`${id}-type`} checked={d.type === t} onChange={() => setD({ ...d, type: t })} />
            <span className="kn-type__name">{COMPLAINT_TYPE_INFO[t].label}</span>
            <span className="cc-muted">{COMPLAINT_TYPE_INFO[t].hint}</span>
            <span className="kn-type__due">{COMPLAINT_TYPE_INFO[t].deadline}</span>
          </label>
        ))}
        {errs.type ? <span className="field__error" role="alert">{errs.type}</span> : null}
      </fieldset>
      <label className="field">
        <span className="field__label">Liên quan đến hồ sơ nào</span>
        <select className="field__control" value={d.caseId} onChange={(e) => setD({ ...d, caseId: e.target.value })}>
          <option value="">Không liên quan hồ sơ cụ thể</option>
          {(cases.data?.data ?? []).map((c) => (
            <option key={c.id} value={c.id}>{c.case_code}{c.address_display ? ` — ${c.address_display}` : ""}</option>
          ))}
        </select>
      </label>
      <label className="field">
        <span className="field__label">Tiêu đề <span className="field__req">(bắt buộc)</span></span>
        <input className="field__control" value={d.title} aria-invalid={errs.title ? true : undefined} onChange={(e) => setD({ ...d, title: e.target.value })} />
        {errs.title || server.title ? <span className="field__error" role="alert">{errs.title ?? server.title}</span> : null}
      </label>
      <label className="field">
        <span className="field__label">Nội dung chi tiết <span className="field__req">(bắt buộc)</span></span>
        <textarea className="field__control a-textarea" rows={6} value={d.content} aria-invalid={errs.content ? true : undefined} onChange={(e) => setD({ ...d, content: e.target.value })} />
        <span className="field__hint">Nêu càng cụ thể thì cơ quan càng xử lý nhanh. Tránh thông tin không liên quan tới sự việc.</span>
        {errs.content || server.content ? <span className="field__error" role="alert">{errs.content ?? server.content}</span> : null}
      </label>
      <div className="field">
        <span className="field__label">Tài liệu kèm theo</span>
        <p className="kn-files" aria-disabled="true">
          Chưa nhận tệp kèm theo trên cổng này: hợp đồng gửi văn bản chưa có trường tệp. Bạn có thể nộp tài liệu khi cơ quan liên hệ.
        </p>
      </div>
      <label className="cc-check">
        <input type="checkbox" checked={d.confirmed} onChange={(e) => setD({ ...d, confirmed: e.target.checked })} />
        Tôi cam đoan nội dung trình bày là đúng sự thật và chịu trách nhiệm trước pháp luật về nội dung đã gửi.
      </label>
      {errs.confirmed ? <span className="field__error" role="alert">{errs.confirmed}</span> : null}
      {m.isError ? <p className="field__error" role="alert">{errorMessage(m.error)} Nội dung bạn đã nhập vẫn được giữ nguyên.</p> : null}
      <div className="cc-actions">
        <Button type="submit" disabled={m.isPending}>{m.isPending ? "Đang gửi…" : "Gửi đi"}</Button>
        <span className="a-disabled">
          <Button type="button" variant="secondary" disabled aria-describedby={`${id}-draft`}>Lưu nháp</Button>
          <span id={`${id}-draft`} className="a-disabled__why">Chưa lưu nháp được trên sàn.</span>
        </span>
      </div>
    </form>
  );
}

/** C-14 Phản ánh, kiến nghị, khiếu nại — theo Complaints.dc.html. Công dân đăng nhập bằng VNeID; không có biểu mẫu mật khẩu. */
export function CitizenComplaintsPage() {
  const list = useQuery({ queryKey: ["complaints"], queryFn: () => unwrap(api.transaction.GET("/complaints", { params: { query: { page: 1, page_size: 50 } } })) });
  const [tab, setTab] = useState<"new" | "sent">("new");
  const [receipt, setReceipt] = useState<Complaint | null>(null);
  const count = list.data?.data?.length ?? 0;
  return (
    <div className="p-narrow kn-page">
      <header className="p-head">
        <h1 className="c-page-title">Phản ánh, kiến nghị và khiếu nại</h1>
        <p className="c-lead">
          Gửi ý kiến về chất lượng phục vụ, hoặc khiếu nại khi bạn cho rằng quyền lợi của mình bị ảnh hưởng. Mỗi loại có thời hạn trả lời riêng theo quy định
          pháp luật.
        </p>
      </header>
      <div className="tabs" role="tablist" aria-label="Phản ánh">
        <button type="button" role="tab" aria-selected={tab === "new"} className={tab === "new" ? "tb on" : "tb"} onClick={() => setTab("new")}>Gửi mới</button>
        <button type="button" role="tab" aria-selected={tab === "sent"} className={tab === "sent" ? "tb on" : "tb"} onClick={() => setTab("sent")}>
          Đã gửi <span className="chip__n tn">{count}</span>
        </button>
      </div>
      {receipt ? (
        <div className="cc-alert cc-alert--ok" role="status">
          <p className="cc-alert__title">Đã gửi {receipt.complaint_code}. Giấy biên nhận số {receipt.receipt_no ?? "—"}.</p>
          <p className="cc-alert__text">Hạn trả lời {formatDate(receipt.due_at)}. Dùng mã {receipt.complaint_code} để tra cứu kết quả.</p>
          {receipt.filed_after_deadline ? <p className="kn-warn">Khiếu nại đã quá thời hiệu 30 ngày kể từ ngày nhận quyết định; cơ quan vẫn nhận và xem xét.</p> : null}
        </div>
      ) : null}
      <div className="kn-layout">
        <div className="kn-main">
          {tab === "new" ? (
            <NewForm
              onSent={(c) => {
                setReceipt(c);
                setTab("sent");
              }}
            />
          ) : (
            <section className="cd cc-block" aria-labelledby="kn-sent">
              <h2 id="kn-sent" className="cc-h2">Văn bản bạn đã gửi</h2>
              <CitizenBlock
                query={list}
                blockName="Văn bản đã gửi"
                forbiddenWhat="xem văn bản đã gửi"
                isEmpty={(d) => (d.data ?? []).length === 0}
                empty={{ title: "Bạn chưa gửi văn bản nào", reason: "Văn bản đã gửi sẽ hiện ở đây kèm hạn trả lời và kết quả." }}
              >
                {(d) => (
                  <ul className="kn-list">
                    {(d.data ?? []).map((c) => (
                      <SentItem key={c.id} c={c} />
                    ))}
                  </ul>
                )}
              </CitizenBlock>
            </section>
          )}
        </div>
        <aside className="kn-side">
          <section className="cd cc-block" aria-labelledby="kn-diff">
            <h2 id="kn-diff" className="cc-h3">Phân biệt ba loại</h2>
            <p><strong>Phản ánh, kiến nghị.</strong> Góp ý về cách phục vụ, thủ tục rườm rà, xử lý chậm. Không nhằm thay đổi một quyết định cụ thể.</p>
            <p><strong>Khiếu nại.</strong> Khi bạn cho rằng một quyết định hành chính xâm phạm quyền lợi của mình, ví dụ hồ sơ bị từ chối. Phải gửi trong 30 ngày kể từ ngày nhận quyết định.</p>
            <p><strong>Tố cáo.</strong> Khi phát hiện cán bộ có hành vi vi phạm pháp luật. Danh tính người tố cáo được bảo vệ theo quy định.</p>
          </section>
          <section className="cd cc-block" aria-labelledby="kn-rights">
            <h2 id="kn-rights" className="cc-h3">Quyền của bạn</h2>
            <ul className="kn-bullets">
              <li>Được nhận giấy biên nhận ngay khi gửi, có mã tra cứu.</li>
              <li>Được trả lời bằng văn bản trong thời hạn, nêu rõ căn cứ pháp lý.</li>
              <li>Nếu không đồng ý kết quả, được khiếu nại lần hai hoặc khởi kiện hành chính ra toà.</li>
            </ul>
          </section>
          <section className="cd cc-block" aria-labelledby="kn-other">
            <h2 id="kn-other" className="cc-h3">Kênh khác</h2>
            <p className="cc-muted">Tiếp công dân trực tiếp tại trụ sở Sở Nông nghiệp và Môi trường theo lịch tiếp công dân của Sở.</p>
            <p className="cc-muted">Cổng Dịch vụ công quốc gia.</p>
          </section>
        </aside>
      </div>
    </div>
  );
}
