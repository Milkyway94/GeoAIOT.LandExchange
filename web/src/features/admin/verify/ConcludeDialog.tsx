"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { Button } from "@/design";
import { ARTICLE55_LABELS, type ConditionCode } from "@/design/status/article55";
import {
  DEFAULT_SOURCE,
  buildConclusionBody,
  conclusionError,
  conclusionErrorText,
  versionFromEtag,
  type DataSource,
  type ManualConclusion,
} from "../common/decisions";
import { DATA_SOURCE_LABEL } from "../common/labels";
import { Dialog } from "../common/ui";
import type { DecisionOutcome } from "./DecisionDialogs";

/** Dòng cần kết luận: một khoản Điều 55 (ghi ngay) hoặc kiểm bổ sung thứ năm (gửi cùng quyết định duyệt). */
export type ConcludeTarget =
  | { kind: "condition"; code: ConditionCode; clause: number; dataSource: DataSource | undefined }
  | { kind: "supplementary"; dataSource: DataSource | undefined; draft: ManualConclusion | null };

interface ConcludeDialogProps {
  caseId: string;
  caseCode: string;
  /** Version hồ sơ vừa đọc (transaction_case.version, cùng giá trị ETag của GET /admin/cases/{id}), gửi làm If-Match. */
  caseVersion: number | undefined;
  target: ConcludeTarget;
  onClose: () => void;
  onDone: (outcome: DecisionOutcome) => void;
  /** Kiểm bổ sung: lưu kết luận ở trình duyệt (không có endpoint ghi riêng, QT-V55-2). */
  onSaveDraft?: (draft: ManualConclusion) => void;
}

const SOURCES = Object.keys(DATA_SOURCE_LABEL) as DataSource[];

function titleOf(t: ConcludeTarget): string {
  return t.kind === "condition" ? `Kết luận khoản ${t.clause}: ${ARTICLE55_LABELS[t.code]}` : "Kết luận kiểm bổ sung: Không bị hạn chế quyền";
}

function initial(t: ConcludeTarget): ManualConclusion {
  if (t.kind === "supplementary" && t.draft) return t.draft;
  const fallback = t.kind === "condition" ? DEFAULT_SOURCE[t.code] : DEFAULT_SOURCE.no_right_restriction;
  // Dòng máy kiểm để lại nguồn "cán bộ kiểm thủ công" thì vẫn gợi ý nguồn chính của khoản.
  const source = t.dataSource && t.dataSource !== "officer_manual" ? t.dataSource : fallback;
  return { result: "pass", dataSource: source, sourceReference: "", evidenceNote: "" };
}

/**
 * Kết luận thủ công một dòng còn chờ (docs/07 A-04, UI-04 "nút kết luận thủ công"): chọn đạt hoặc không đạt, nguồn dữ
 * liệu, căn cứ đã tra cứu và ghi chú chứng cứ. Khoản Điều 55 gọi PATCH /admin/cases/{id}/verification/{condition_code}
 * (case.eligibility.decide) với If-Match là version của hồ sơ (docs/04 QT-VD1, task T2.C13). Thành công thì version hồ sơ
 * tăng và trả trong ETag: cập nhật ngay bộ đệm chi tiết hồ sơ để kết luận khoản kế tiếp và quyết định duyệt dùng version
 * mới. 409 CONFLICT_STALE_VERSION: hồ sơ vừa đổi ở nơi khác, tải lại hồ sơ và bảng kiểm, giữ hộp thoại và dữ liệu đã nhập.
 */
export function ConcludeDialog({ caseId, caseCode, caseVersion, target, onClose, onDone, onSaveDraft }: ConcludeDialogProps) {
  const [draft, setDraft] = useState<ManualConclusion>(() => initial(target));
  const [touched, setTouched] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const qc = useQueryClient();
  const validation = conclusionError(draft);
  const reloadCase = () => {
    void qc.invalidateQueries({ queryKey: ["admin", "case"] });
    void qc.invalidateQueries({ queryKey: ["admin", "verifications"] });
  };
  const mutation = useMutation({
    mutationFn: async (version: number | undefined) => {
      if (target.kind !== "condition") throw new Error("Kiểm bổ sung không ghi qua endpoint này.");
      // If-Match bắt buộc (QT-VD1): chưa đọc được version thì không gửi, tránh 400 thiếu If-Match.
      if (version === undefined) throw new ApiError(409, "Chưa đọc được phiên bản hồ sơ.", "CONFLICT_STALE_VERSION");
      let etag: string | null = null;
      await unwrap(
        api.transaction
          .PATCH("/admin/cases/{id}/verification/{condition_code}", {
            params: { path: { id: caseId, condition_code: target.code }, header: { "If-Match": String(version) } },
            body: buildConclusionBody(draft),
          })
          .then((r) => {
            etag = r.response.headers.get("ETag");
            return r;
          }),
      );
      return versionFromEtag(etag);
    },
    onSuccess: (newVersion) => {
      if (newVersion !== null) {
        // Cập nhật ngay version trong bộ đệm chi tiết hồ sơ (khoá ["admin", "case", case_code]) trước khi tải lại.
        qc.setQueriesData<{ id?: string; version?: number }>({ queryKey: ["admin", "case"] }, (old) =>
          old && typeof old === "object" && old.id === caseId && "version" in old ? { ...old, version: newVersion } : old,
        );
      }
      reloadCase();
      const label = target.kind === "condition" ? `khoản ${target.clause} Điều 55` : "kiểm bổ sung";
      onDone({
        title: `Đã ghi kết luận ${label} cho hồ sơ ${caseCode}`,
        lines: [
          `Kết luận: ${draft.result === "pass" ? "Đạt" : "Không đạt"} — nguồn ${DATA_SOURCE_LABEL[draft.dataSource]}.`,
          draft.result === "pass"
            ? "Kết luận được ghi vào nhật ký kiểm toán. Đủ bốn khoản đạt thì nút duyệt được bật."
            : "Kết luận được ghi vào nhật ký kiểm toán. Khoản không đạt thì hồ sơ chỉ có thể từ chối theo mẫu lý do tương ứng.",
        ],
      });
    },
    onError: (e: unknown) => {
      setSubmitError(conclusionErrorText(e));
      if (e instanceof ApiError && (e.code === "CONFLICT_STALE_VERSION" || e.code === "CASE_INVALID_TRANSITION")) reloadCase();
    },
  });

  function submit(): void {
    setTouched(true);
    setSubmitError(null);
    if (validation) return;
    if (target.kind === "supplementary") {
      onSaveDraft?.(draft);
      return;
    }
    mutation.mutate(caseVersion);
  }

  return (
    <Dialog
      title={titleOf(target)}
      onClose={onClose}
      busy={mutation.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={mutation.isPending}>
            Huỷ
          </Button>
          <Button size="sm" onClick={submit} disabled={mutation.isPending}>
            {mutation.isPending ? "Đang ghi…" : target.kind === "condition" ? "Ghi kết luận" : "Lưu kết luận để duyệt"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        {target.kind === "condition"
          ? "Kết luận chính thức của cán bộ, thay kết quả máy kiểm sơ bộ. Ghi rõ nguồn đã tra cứu để đối chiếu khi cần."
          : "Kiểm bổ sung thứ năm theo Luật Đất đai 2024, không thuộc Điều 55. Kết luận được gửi kèm và ký số cùng quyết định duyệt."}
      </p>
      <fieldset className="a-reasons">
        <legend className="field__label">
          Kết luận <span className="field__req">(bắt buộc)</span>
        </legend>
        {(["pass", "fail"] as const).map((r) => (
          <label key={r} className={draft.result === r ? "a-reason on" : "a-reason"}>
            <input type="radio" name="conclusion_result" value={r} checked={draft.result === r} onChange={() => setDraft({ ...draft, result: r })} />
            <span className="a-reason__name">{r === "pass" ? "Đạt" : "Không đạt"}</span>
          </label>
        ))}
      </fieldset>
      <div className="field">
        <label className="field__label" htmlFor="cl-source">
          Nguồn dữ liệu đã tra cứu <span className="field__req">(bắt buộc)</span>
        </label>
        <select id="cl-source" className="field__control" value={draft.dataSource} onChange={(e) => setDraft({ ...draft, dataSource: e.target.value as DataSource })}>
          {SOURCES.map((s) => (
            <option key={s} value={s}>
              {DATA_SOURCE_LABEL[s]}
            </option>
          ))}
        </select>
      </div>
      <div className="field">
        <label className="field__label" htmlFor="cl-ref">
          Căn cứ đã tra cứu <span className="field__req">(bắt buộc)</span>
        </label>
        <input
          id="cl-ref"
          className="field__control"
          value={draft.sourceReference}
          maxLength={500}
          aria-describedby={touched && validation ? "cl-err" : undefined}
          onChange={(e) => setDraft({ ...draft, sourceReference: e.target.value })}
        />
      </div>
      <div className="field">
        <label className="field__label" htmlFor="cl-note">
          Ghi chú chứng cứ
        </label>
        <textarea
          id="cl-note"
          className="field__control a-textarea"
          rows={2}
          maxLength={2000}
          value={draft.evidenceNote}
          onChange={(e) => setDraft({ ...draft, evidenceNote: e.target.value })}
        />
      </div>
      {touched && validation ? (
        <p id="cl-err" className="field__error" role="alert">
          {validation}
        </p>
      ) : null}
      {submitError ? (
        <p className="field__error a-modal__error" role="alert">
          {submitError}
        </p>
      ) : null}
    </Dialog>
  );
}
