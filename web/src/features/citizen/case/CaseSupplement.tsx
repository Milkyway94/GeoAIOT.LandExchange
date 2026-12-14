"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { AlertCircle, Clock, Upload } from "lucide-react";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Button } from "@/design";
import { formatDate } from "@/lib/format";
import type { CaseType } from "@/design";
import { documentTypeName, uploadDocument, useDocumentTypes, validateFile } from "../shared/documents";
import { daysLeft } from "./caseDetailView";

type SupplementRequest = components["schemas"]["SupplementRequest"];

interface Props {
  caseId: string;
  caseType: CaseType;
  supplement: SupplementRequest;
  now: Date;
}

/**
 * Yêu cầu bổ sung đang mở (CitizenCaseDetail.dc.html): việc cần làm, hạn và hậu quả nếu quá hạn.
 * Tải từng giấy tờ được yêu cầu rồi gửi bằng POST /cases/{id}/supplements/{sup_id}/fulfil.
 */
export function CaseSupplement({ caseId, caseType, supplement, now }: Props) {
  const client = useQueryClient();
  const types = supplement.requested_document_types ?? [];
  const catalog = useDocumentTypes(caseType).data;
  const [uploaded, setUploaded] = useState<Record<string, string>>({});
  const [rowError, setRowError] = useState<Record<string, string>>({});
  const left = daysLeft(supplement.due_at, now);

  const upload = useMutation({
    mutationFn: ({ code, file }: { code: string; file: File }) => uploadDocument(caseId, code, file, supplement.id),
    onSuccess: (_d, v) => {
      setUploaded((u) => ({ ...u, [v.code]: v.file.name }));
      setRowError((e) => ({ ...e, [v.code]: "" }));
    },
    onError: (err, v) => setRowError((e) => ({ ...e, [v.code]: errorMessage(err) })),
  });

  const fulfil = useMutation({
    mutationFn: () =>
      unwrap(
        api.transaction.POST("/cases/{id}/supplements/{sup_id}/fulfil", {
          params: { path: { id: caseId, sup_id: supplement.id ?? "" } },
        }),
      ),
    onSuccess: () => void client.invalidateQueries({ queryKey: ["case", caseId] }),
  });

  function onPick(code: string, file: File | undefined): void {
    if (!file) return;
    const problem = validateFile(file, catalog?.find((t) => t.code === code));
    if (problem) {
      setRowError((e) => ({ ...e, [code]: problem }));
      return;
    }
    upload.mutate({ code, file });
  }

  const allUploaded = types.length > 0 && types.every((t) => uploaded[t]);
  const done = fulfil.isSuccess;

  return (
    <section className="cd cc-alert cc-alert--warn cc-supp" aria-labelledby="cc-supp-title">
      <span className="cc-supp__icon" aria-hidden="true">
        <AlertCircle size={18} />
      </span>
      <div className="cc-supp__body">
        <h2 id="cc-supp-title" className="cc-alert__title">
          {done ? "Đã gửi giấy tờ bổ sung" : `Bạn cần nộp lại ${types.length} giấy tờ`}
        </h2>
        <p className="cc-alert__text">{supplement.reason_text}</p>
        {!done ? (
          <ul className="cc-supp__list">
            {types.map((code) => {
              const id = `cc-supp-${code}`;
              const err = rowError[code];
              return (
                <li key={code} className="cc-supp__row">
                  <span className="cc-supp__name">{documentTypeName(code, catalog)}</span>
                  {uploaded[code] ? <span className="bd bd-ok">Đã tải: {uploaded[code]}</span> : null}
                  <label htmlFor={id} className="btn btn--primary btn--sm cc-file">
                    <Upload size={15} aria-hidden="true" />
                    Tải giấy tờ lên
                  </label>
                  <input
                    id={id}
                    type="file"
                    className="sr-only"
                    accept=".pdf,.jpg,.jpeg,.png"
                    aria-describedby={err ? `${id}-error` : undefined}
                    onChange={(e) => onPick(code, e.target.files?.[0])}
                  />
                  {err ? (
                    <span id={`${id}-error`} className="field__error" role="alert">
                      {err}
                    </span>
                  ) : null}
                </li>
              );
            })}
          </ul>
        ) : null}
        <div className="cc-supp__due">
          <Clock size={14} aria-hidden="true" />
          <strong className="tn">
            Hạn nộp: {formatDate(supplement.due_at)}
            {left !== null ? (left > 0 ? ` (còn ${left} ngày)` : " (đã quá hạn)") : ""}
          </strong>
        </div>
        <p className="cc-alert__meta">
          Quá hạn mà không nộp, hồ sơ sẽ bị trả lại và bạn phải nộp một hồ sơ mới. Thời gian chờ bổ sung không tính vào
          thời hạn xử lý của cơ quan.
        </p>
        {!done ? (
          <div className="cc-actions">
            <Button size="sm" onClick={() => fulfil.mutate()} disabled={!allUploaded || fulfil.isPending}>
              {fulfil.isPending ? "Đang gửi…" : "Gửi giấy tờ bổ sung"}
            </Button>
            {!allUploaded ? <span className="cc-alert__meta">Tải đủ giấy tờ được yêu cầu để gửi.</span> : null}
          </div>
        ) : null}
        {fulfil.isError ? (
          <p className="field__error" role="alert">
            {errorMessage(fulfil.error)}
          </p>
        ) : null}
      </div>
    </section>
  );
}
