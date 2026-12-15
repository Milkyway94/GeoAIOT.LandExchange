"use client";

import { useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { FormDialog, ReasonField, requireText } from "../common/FormDialog";
import { openDraft, placeholdersIn, type TemplateRow, type VersionLite } from "./templateModel";

export const TEMPLATES_KEY = ["admin", "templates"] as const;

interface DoneProps {
  onClose: () => void;
  onDone: (m: string) => void;
}

/** Soạn hoặc sửa bản nháp (template.draft). Không có nút gộp lưu và phát hành (AC-006). */
export function TemplateDraftDialog({ t, base, onClose, onDone }: DoneProps & { t: TemplateRow; base?: VersionLite }) {
  const qc = useQueryClient();
  const draft = openDraft(t);
  const start = draft ?? base;
  const [title, setTitle] = useState(start?.title ?? "");
  const [body, setBody] = useState(start?.body ?? "");
  const [note, setNote] = useState(draft?.changeNote ?? "");
  const vars = placeholdersIn(body);
  return (
    <FormDialog
      title={`${draft ? "Sửa bản nháp" : "Soạn bản nháp"} — ${t.code}`}
      lead={<p>Sửa mẫu không ghi đè bản cũ: bản nháp là phiên bản mới, chỉ áp dụng sau khi lãnh đạo đơn vị khác người soạn phát hành.</p>}
      submitLabel="Lưu bản nháp"
      onClose={onClose}
      validate={() => (t.group === "notify" ? requireText(title, "Tiêu đề") : null) ?? requireText(body, "Nội dung mẫu") ?? requireText(note, "Nội dung thay đổi", 5)}
      onSubmit={async () => {
        const change = note.trim();
        if (t.group === "form") {
          if (draft) {
            return unwrap(
              api.document.PATCH("/admin/document-templates/{code}/drafts/{draft_id}", {
                params: { path: { code: t.code, draft_id: draft.id }, header: { "If-Match": String(draft.version ?? "") } },
                body: { body, change_note: change },
              }),
            );
          }
          return unwrap(api.document.POST("/admin/document-templates/{code}/drafts", { params: { path: { code: t.code } }, body: { body, change_note: change } }));
        }
        if (draft) {
          return unwrap(
            api.notification.PATCH("/admin/templates/{code}/drafts/{draft_id}", {
              params: { path: { code: t.code, draft_id: draft.id }, header: { "If-Match": String(draft.version ?? "") } },
              body: { title: title.trim(), body, change_note: change },
            }),
          );
        }
        return unwrap(api.notification.POST("/admin/templates/{code}/drafts", { params: { path: { code: t.code } }, body: { title: title.trim(), body, change_note: change } }));
      }}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: TEMPLATES_KEY });
        onDone(`Đã lưu bản nháp của mẫu ${t.code}. Mẫu chưa áp dụng cho đến khi được phát hành.`);
      }}
    >
      {t.group === "notify" ? (
        <label className="field">
          <span className="field__label">Tiêu đề <span className="field__req">(bắt buộc)</span></span>
          <input className="field__control" value={title} onChange={(e) => setTitle(e.target.value)} />
        </label>
      ) : null}
      <ReasonField label="Nội dung mẫu" value={body} onChange={setBody} rows={8} hint={`Biến thay thế viết dạng {{ten_bien}}. Đang có: ${vars.length ? vars.join(", ") : "chưa có biến"}.`} />
      <ReasonField label="Nội dung thay đổi" value={note} onChange={setNote} rows={2} hint="Ghi vào lịch sử phiên bản và nhật ký kiểm toán." />
    </FormDialog>
  );
}

/** Phát hành bản nháp (template.publish). Người phát hành khác người soạn; máy chủ chặn ở tầng quyền. */
export function TemplatePublishDialog({ t, onClose, onDone }: DoneProps & { t: TemplateRow }) {
  const qc = useQueryClient();
  const draft = openDraft(t);
  const [from, setFrom] = useState("");
  return (
    <FormDialog
      title={`Phát hành bản nháp — ${t.code}`}
      lead={
        <p>
          Bản nháp phiên bản {draft?.versionNo ?? "—"} do {draft?.draftedBy ?? "—"} soạn. Phát hành thất bại thì bản nháp giữ nguyên. Văn bản đã gửi trước đó
          vẫn tra lại đúng phiên bản đã dùng.
        </p>
      }
      submitLabel="Phát hành"
      onClose={onClose}
      onSubmit={() => {
        const effective = from ? new Date(`${from}T00:00:00+07:00`).toISOString() : null;
        if (t.group === "form") {
          return unwrap(
            api.document.POST("/admin/document-templates/{code}/drafts/{draft_id}/publish", {
              params: { path: { code: t.code, draft_id: draft?.id ?? "" } },
              body: { effective_from: effective },
            }),
          );
        }
        return unwrap(
          api.notification.POST("/admin/templates/{code}/drafts/{draft_id}/publish", {
            params: { path: { code: t.code, draft_id: draft?.id ?? "" } },
            body: { effective_from: effective },
          }),
        );
      }}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: TEMPLATES_KEY });
        onDone(`Đã phát hành phiên bản mới của mẫu ${t.code}.`);
      }}
    >
      <label className="field">
        <span className="field__label">Ngày hiệu lực</span>
        <input type="date" className="field__control" value={from} onChange={(e) => setFrom(e.target.value)} />
        <span className="field__hint">Để trống là hiệu lực ngay khi phát hành.</span>
      </label>
    </FormDialog>
  );
}

/** Ngừng áp dụng một phiên bản đã phát hành: bắt buộc lý do. */
export function TemplateWithdrawDialog({ t, v, onClose, onDone }: DoneProps & { t: TemplateRow; v: VersionLite }) {
  const qc = useQueryClient();
  const [reason, setReason] = useState("");
  return (
    <FormDialog
      title={`Ngừng áp dụng ${t.code} v${v.versionNo}`}
      lead={<p>Phiên bản đã dùng cho văn bản đã gửi vẫn được lưu để tra lại; chỉ không dùng cho văn bản mới.</p>}
      submitLabel="Ngừng áp dụng"
      danger
      onClose={onClose}
      validate={() => requireText(reason, "Lý do ngừng áp dụng", 10)}
      onSubmit={() =>
        t.group === "form"
          ? unwrap(
              api.document.POST("/admin/document-templates/{code}/versions/{version_no}/withdraw", {
                params: { path: { code: t.code, version_no: v.versionNo } },
                body: { reason: reason.trim() },
              }),
            )
          : unwrap(
              api.notification.POST("/admin/templates/{code}/versions/{version_no}/withdraw", {
                params: { path: { code: t.code, version_no: String(v.versionNo) } },
                body: { reason: reason.trim() },
              }),
            )
      }
      onDone={() => {
        void qc.invalidateQueries({ queryKey: TEMPLATES_KEY });
        onDone(`Đã ngừng áp dụng ${t.code} v${v.versionNo}.`);
      }}
    >
      <ReasonField label="Lý do ngừng áp dụng" value={reason} onChange={setReason} />
    </FormDialog>
  );
}
