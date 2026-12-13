"use client";

// Khối "Xem thử" bản nháp mẫu thông báo cho màn A-15 (FormTemplates.dc.html: "khối xem trước một mẫu kèm
// danh sách biến thay thế"). Không ghi gì, không gửi gì. Thiếu giá trị placeholder: lỗi hiện tại ô tương ứng.
// A-15 chưa dựng route (task sau); khối này dựng sẵn theo hợp đồng T2.C5 để màn A-15 dùng.
import { useMutation } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { Button } from "@/design";
import {
  PREVIEW_CHANNEL_LABEL,
  buildPreviewBody,
  hasUnplacedError,
  placeholderErrors,
  type PreviewChannel,
} from "./preview";

export interface TemplatePreviewProps {
  templateCode: string;
  draftId: string;
  /** TemplateVersion.placeholders của bản nháp. */
  placeholders: readonly string[];
  /** TemplateVersion.sample_data đã lưu, dùng làm giá trị ban đầu. */
  initialSample?: Readonly<Record<string, unknown>> | null;
}

function initialValues(placeholders: readonly string[], sample: Readonly<Record<string, unknown>> | null | undefined): Record<string, string> {
  const out: Record<string, string> = {};
  for (const p of placeholders) {
    const v = sample?.[p];
    out[p] = typeof v === "string" || typeof v === "number" ? String(v) : "";
  }
  return out;
}

export function TemplatePreview({ templateCode, draftId, placeholders, initialSample }: TemplatePreviewProps) {
  const [values, setValues] = useState<Record<string, string>>(() => initialValues(placeholders, initialSample));
  const [channel, setChannel] = useState<PreviewChannel>("in_app");
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.notification.POST("/admin/templates/{code}/drafts/{draft_id}/preview", {
          params: { path: { code: templateCode, draft_id: draftId } },
          body: buildPreviewBody(placeholders, values, channel),
        }),
      ),
  });
  const fieldErr = placeholderErrors(m.error);
  const result = m.data?.data;
  function submit(e: FormEvent): void {
    e.preventDefault();
    m.mutate();
  }
  return (
    <form className="a-form a-stack" onSubmit={submit} noValidate aria-label="Xem thử bản nháp">
      <div className="field">
        <label className="field__label" htmlFor="tp-channel">
          Kênh gửi
        </label>
        <select id="tp-channel" className="field__control" value={channel} onChange={(e) => setChannel(e.target.value as PreviewChannel)}>
          {(Object.keys(PREVIEW_CHANNEL_LABEL) as PreviewChannel[]).map((c) => (
            <option key={c} value={c}>
              {PREVIEW_CHANNEL_LABEL[c]}
            </option>
          ))}
        </select>
      </div>
      {placeholders.length === 0 ? <p className="a-hint">Bản nháp không có biến thay thế.</p> : null}
      {placeholders.map((p) => {
        const err = fieldErr[p];
        const id = `tp-ph-${p}`;
        return (
          <div className="field" key={p}>
            <label className="field__label mono" htmlFor={id}>
              {`{{${p}}}`}
            </label>
            <input
              id={id}
              className="field__control"
              value={values[p] ?? ""}
              aria-invalid={err !== undefined}
              aria-describedby={err ? `${id}-err` : undefined}
              onChange={(e) => setValues((cur) => ({ ...cur, [p]: e.target.value }))}
            />
            {err ? (
              <p id={`${id}-err`} className="field__error" role="alert">
                {err}
              </p>
            ) : null}
          </div>
        );
      })}
      {m.isError && hasUnplacedError(m.error, placeholders) ? (
        <p className="field__error" role="alert">
          {errorMessage(m.error)}
        </p>
      ) : null}
      <div className="a-actions">
        <Button type="submit" variant="secondary" size="sm" disabled={m.isPending}>
          {m.isPending ? "Đang kết xuất…" : "Xem thử"}
        </Button>
      </div>
      {result && !m.isError ? (
        <div className="a-outcome" role="status">
          <p className="a-outcome__title">{result.title}</p>
          <p className="a-preview__body">{result.body}</p>
          <p className="a-hint">Bản xem thử, không gửi cho công dân.</p>
        </div>
      ) : null}
    </form>
  );
}
