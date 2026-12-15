"use client";

import { useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { FormDialog, ReasonField, requireText } from "../common/FormDialog";
import { EXPIRY_ACTION_LABEL, type DueItem, type ExpiryAction, type RetentionPolicy } from "./retentionModel";

export const RETENTION_KEY = ["admin", "retention"] as const;
const REASON_MIN = 10;

interface DoneProps {
  onClose: () => void;
  onDone: (m: string) => void;
}

/** Sửa một dòng danh mục thời hạn lưu (retention.policy.update). Để trống số tháng là chưa có thời hạn (chờ Sở). */
export function PolicyDialog({ p, onClose, onDone }: DoneProps & { p: RetentionPolicy }) {
  const qc = useQueryClient();
  const [months, setMonths] = useState(p.retention_months === null || p.retention_months === undefined ? "" : String(p.retention_months));
  const [permanent, setPermanent] = useState(Boolean(p.is_permanent));
  const [action, setAction] = useState<ExpiryAction>(p.action_on_expiry ?? "archive");
  const [basis, setBasis] = useState(p.legal_basis ?? "");
  return (
    <FormDialog
      title={`Sửa thời hạn lưu — ${p.name}`}
      lead={<p>Thời hạn lấy theo danh mục hồ sơ lưu trữ của Sở. Không có văn bản của Sở thì để trống; hệ thống không tự đặt con số thay Sở.</p>}
      submitLabel="Lưu thay đổi"
      onClose={onClose}
      validate={() => {
        if (!permanent && months.trim() && !/^\d+$/.test(months.trim())) return "Số tháng phải là số nguyên dương.";
        return requireText(basis, "Căn cứ", 5);
      }}
      onSubmit={() =>
        unwrap(
          api.document.PUT("/admin/retention-policies/{code}", {
            params: { path: { code: p.code }, header: { "If-Match": String(p.version) } },
            body: {
              name: p.name,
              document_group: p.document_group,
              retention_months: permanent || !months.trim() ? null : Number(months.trim()),
              is_permanent: permanent,
              start_event: p.start_event,
              action_on_expiry: action,
              legal_basis: basis.trim(),
              effective_from: p.effective_from,
              effective_to: p.effective_to ?? null,
            },
          }),
        )
      }
      onDone={() => {
        void qc.invalidateQueries({ queryKey: RETENTION_KEY });
        onDone(`Đã lưu thời hạn lưu của nhóm ${p.name}. Thay đổi được ghi vào lịch sử danh mục.`);
      }}
    >
      <label className="a-check">
        <input type="checkbox" checked={permanent} onChange={(e) => setPermanent(e.target.checked)} />
        Lưu vĩnh viễn
      </label>
      {!permanent ? (
        <label className="field">
          <span className="field__label">Thời hạn lưu (tháng)</span>
          <input className="field__control" inputMode="numeric" value={months} onChange={(e) => setMonths(e.target.value)} />
          <span className="field__hint">Để trống nếu Sở chưa xác định.</span>
        </label>
      ) : null}
      <label className="field">
        <span className="field__label">Khi hết thời hạn</span>
        <select className="field__control" value={action} onChange={(e) => setAction(e.target.value as ExpiryAction)}>
          {(Object.keys(EXPIRY_ACTION_LABEL) as ExpiryAction[]).map((a) => (
            <option key={a} value={a}>{EXPIRY_ACTION_LABEL[a]}</option>
          ))}
        </select>
      </label>
      <ReasonField label="Căn cứ" value={basis} onChange={setBasis} rows={2} />
    </FormDialog>
  );
}

/** Lãnh đạo đơn vị xác nhận tiêu huỷ một tài liệu đến hạn (retention.destroy.confirm). Huỷ là không hồi phục. */
export function DestroyDialog({ item, onClose, onDone }: DoneProps & { item: DueItem }) {
  const qc = useQueryClient();
  const [reason, setReason] = useState("");
  const [doc, setDoc] = useState("");
  return (
    <FormDialog
      title={`Xác nhận tiêu huỷ — ${item.object_label ?? ""}`}
      lead={
        <p>
          Huỷ là huỷ không hồi phục, kể cả bản sao lưu; biên bản phải ghi rõ các bản sao lưu đang giữ. Nhật ký của việc huỷ không bị huỷ theo. Sau khi huỷ,
          mọi lần tải giấy tờ này trả thông báo đã tiêu huỷ.
        </p>
      }
      submitLabel="Xác nhận tiêu huỷ"
      danger
      onClose={onClose}
      validate={() => requireText(doc, "Số quyết định hoặc biên bản") ?? requireText(reason, "Lý do", REASON_MIN)}
      onSubmit={() =>
        unwrap(
          api.document.POST("/admin/retention-due-items/{id}/confirm-destruction", {
            params: { path: { id: item.id ?? "" }, header: { "Idempotency-Key": crypto.randomUUID() } },
            body: { reason: reason.trim(), decision_document_no: doc.trim() },
          }),
        )
      }
      onDone={() => {
        void qc.invalidateQueries({ queryKey: RETENTION_KEY });
        onDone(`Đã xác nhận tiêu huỷ ${item.object_label ?? "tài liệu"}. Thao tác được ghi nhật ký kiểm toán.`);
      }}
    >
      <label className="field">
        <span className="field__label">Số quyết định hoặc biên bản huỷ <span className="field__req">(bắt buộc)</span></span>
        <input className="field__control" value={doc} onChange={(e) => setDoc(e.target.value)} />
      </label>
      <ReasonField label="Lý do" value={reason} onChange={setReason} />
    </FormDialog>
  );
}

/** Đặt cờ giữ lại pháp lý cho một hồ sơ (unit_leader): lan sang giấy tờ, thông báo, nhật ký của hồ sơ. */
export function HoldDialog({ onClose, onDone }: DoneProps) {
  const qc = useQueryClient();
  const [code, setCode] = useState("");
  const [reason, setReason] = useState("");
  const [basis, setBasis] = useState("");
  return (
    <FormDialog
      title="Đặt cờ giữ lại pháp lý"
      lead={<p>Hồ sơ đang có khiếu nại hoặc toà đã thụ lý thì không huỷ, kể cả khi đến hạn. Cờ chỉ bỏ được bằng thao tác có ghi lý do.</p>}
      submitLabel="Đặt cờ giữ lại"
      onClose={onClose}
      validate={() => requireText(code, "Mã hồ sơ") ?? requireText(reason, "Lý do", REASON_MIN)}
      onSubmit={async () => {
        const found = await unwrap(api.transaction.GET("/admin/cases", { params: { query: { case_code: code.trim(), page_size: 1 } } }));
        const caseId = found.data?.[0]?.id;
        if (!caseId) throw new Error("not_found");
        return unwrap(
          api.document.POST("/admin/retention-legal-holds", {
            params: { header: { "Idempotency-Key": crypto.randomUUID() } },
            body: { case_id: caseId, reason: reason.trim(), ...(basis.trim() ? { basis_document_no: basis.trim() } : {}) },
          }),
        );
      }}
      describeError={(e) => (e instanceof Error && e.message === "not_found" ? "Không tìm thấy hồ sơ có mã này trong phạm vi dữ liệu của bạn." : null)}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: RETENTION_KEY });
        onDone(`Đã đặt cờ giữ lại pháp lý cho hồ sơ ${code.trim()}.`);
      }}
    >
      <label className="field">
        <span className="field__label">Mã hồ sơ <span className="field__req">(bắt buộc)</span></span>
        <input className="field__control mono" value={code} onChange={(e) => setCode(e.target.value)} />
      </label>
      <ReasonField label="Lý do" value={reason} onChange={setReason} hint="Ví dụ: đang có khiếu nại, toà đã thụ lý." />
      <label className="field">
        <span className="field__label">Số văn bản căn cứ</span>
        <input className="field__control" value={basis} onChange={(e) => setBasis(e.target.value)} />
      </label>
    </FormDialog>
  );
}

/** Gỡ cờ giữ lại pháp lý: nút riêng, bắt buộc lý do (không gộp với đặt cờ). */
export function ReleaseHoldDialog({ id, caseCode, onClose, onDone }: DoneProps & { id: string; caseCode: string }) {
  const qc = useQueryClient();
  const [reason, setReason] = useState("");
  return (
    <FormDialog
      title={`Gỡ cờ giữ lại pháp lý — ${caseCode}`}
      lead={<p>Sau khi gỡ, tài liệu của hồ sơ trở lại danh sách rà soát thời hạn lưu như bình thường.</p>}
      submitLabel="Gỡ cờ giữ lại"
      danger
      onClose={onClose}
      validate={() => requireText(reason, "Lý do gỡ cờ", REASON_MIN)}
      onSubmit={() =>
        unwrap(
          api.document.POST("/admin/retention-legal-holds/{id}/release", {
            params: { path: { id }, header: { "Idempotency-Key": crypto.randomUUID() } },
            body: { reason: reason.trim() },
          }),
        )
      }
      onDone={() => {
        void qc.invalidateQueries({ queryKey: RETENTION_KEY });
        onDone(`Đã gỡ cờ giữ lại pháp lý của hồ sơ ${caseCode}.`);
      }}
    >
      <ReasonField label="Lý do gỡ cờ" value={reason} onChange={setReason} />
    </FormDialog>
  );
}
