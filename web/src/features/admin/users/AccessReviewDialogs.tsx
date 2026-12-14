"use client";

// Hộp thoại rà soát quyền của A-08 (task T2.C5, đề xuất của tài liệu):
// - đánh dấu một tài khoản đã rà soát: POST /admin/users/{id}/access-review (outcome confirmed | adjusted);
// - đóng đợt: POST /admin/access-reviews/{id}/close với If-Match = version của đợt.
// Điều chỉnh vai trò, phạm vi làm bằng PATCH /admin/users/{id} trước khi đánh dấu "đã điều chỉnh".
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { ApiError, errorMessage, unwrap } from "@/api/errors";
import { Button } from "@/design";
import { formatDate, formatInt } from "@/lib/format";
import { Dialog } from "../common/ui";
import {
  REVIEW_NOTE_MAX,
  REVIEW_OUTCOME_LABEL,
  buildCloseBody,
  buildMarkBody,
  closeNoteRequired,
  closeReviewError,
  type AccessReview,
  type ReviewOutcome,
} from "./accessReview";

function reviewScopeText(r: AccessReview): string {
  return r.scope_kind === "city" ? "Toàn thành phố" : (r.registry_branch?.name ?? "Chi nhánh");
}

interface MarkProps {
  officer: { id: string; fullName: string };
  review: AccessReview;
  onClose: () => void;
}

/** Đánh dấu một tài khoản cán bộ đã được rà soát trong đợt đang mở. */
export function MarkAccessReviewDialog({ officer, review, onClose }: MarkProps) {
  const [outcome, setOutcome] = useState<ReviewOutcome | "">("");
  const [note, setNote] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const qc = useQueryClient();
  const m = useMutation({
    mutationFn: (o: ReviewOutcome) =>
      unwrap(api.identity.POST("/admin/users/{id}/access-review", { params: { path: { id: officer.id } }, body: buildMarkBody(review.id, o, note) })),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "access-reviews"] });
      void qc.invalidateQueries({ queryKey: ["admin", "users"] });
      onClose();
    },
    onError: (e: unknown) => setErr(errorMessage(e)),
  });
  function submit(): void {
    if (!outcome) return setErr("Chọn kết quả rà soát.");
    if (note.length > REVIEW_NOTE_MAX) return setErr(`Ghi chú tối đa ${REVIEW_NOTE_MAX} ký tự.`);
    setErr(null);
    m.mutate(outcome);
  }
  return (
    <Dialog
      title="Ghi nhận rà soát quyền"
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
            Huỷ
          </Button>
          <Button size="sm" onClick={submit} disabled={m.isPending}>
            {m.isPending ? "Đang ghi…" : "Ghi nhận đã rà soát"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        Tài khoản <strong>{officer.fullName}</strong> · đợt {reviewScopeText(review)}, hạn {formatDate(review.due_date)}. Đối chiếu vai trò và phạm vi dữ liệu
        với nhân sự thực tế của đơn vị.
      </p>
      <fieldset className="a-reasons">
        <legend className="lb">Kết quả rà soát</legend>
        {(Object.keys(REVIEW_OUTCOME_LABEL) as ReviewOutcome[]).map((o) => (
          <label key={o} className={outcome === o ? "a-reason on" : "a-reason"}>
            <input type="radio" name="review-outcome" value={o} checked={outcome === o} onChange={() => setOutcome(o)} />
            <span>
              <span className="a-reason__name">{REVIEW_OUTCOME_LABEL[o].label}</span>
              <span className="a-reason__basis">{REVIEW_OUTCOME_LABEL[o].hint}</span>
            </span>
          </label>
        ))}
      </fieldset>
      <p className="a-hint">Cần sửa vai trò hay phạm vi thì sửa tài khoản trước, rồi ghi nhận &quot;Đã điều chỉnh&quot;.</p>
      <div className="field">
        <label className="field__label" htmlFor="ar-mark-note">
          Ghi chú
        </label>
        <textarea id="ar-mark-note" className="field__control a-textarea" rows={2} maxLength={REVIEW_NOTE_MAX} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
      {err ? (
        <p className="field__error a-modal__error" role="alert">
          {err}
        </p>
      ) : null}
    </Dialog>
  );
}

/** Đóng một đợt rà soát. Còn tài khoản chưa rà soát thì bắt buộc ghi chú; đợt đã đóng không mở lại. */
export function CloseAccessReviewDialog({ review, onClose }: { review: AccessReview; onClose: () => void }) {
  const [note, setNote] = useState("");
  const [touched, setTouched] = useState(false);
  const qc = useQueryClient();
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.identity.POST("/admin/access-reviews/{id}/close", {
          params: { path: { id: review.id }, header: { "If-Match": String(review.version ?? "") } },
          body: buildCloseBody(note),
        }),
      ),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "access-reviews"] });
      onClose();
    },
  });
  const required = closeNoteRequired(review);
  const invalid = closeReviewError(review, note);
  const stale = m.error instanceof ApiError && m.error.status === 409;
  const remaining = review.account_count - review.reviewed_count;
  return (
    <Dialog
      title="Đóng đợt rà soát quyền"
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
            Huỷ
          </Button>
          <Button
            size="sm"
            disabled={m.isPending}
            onClick={() => {
              setTouched(true);
              if (!invalid) m.mutate();
            }}
          >
            {m.isPending ? "Đang đóng…" : "Đóng đợt"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        Đợt {reviewScopeText(review)}, mở {formatDate(review.opened_at)}. Đã rà soát {formatInt(review.reviewed_count)}/{formatInt(review.account_count)} tài khoản.
      </p>
      {required ? (
        <p className="a-warn">Còn {formatInt(remaining)} tài khoản chưa rà soát. Đóng đợt lúc này phải ghi rõ lý do; số liệu tại thời điểm đóng được ghi vào nhật ký.</p>
      ) : null}
      <p className="a-hint">Đợt đã đóng không mở lại được. Cần rà soát tiếp thì mở đợt mới.</p>
      <div className="field">
        <label className="field__label" htmlFor="ar-close-note">
          Ghi chú đóng đợt {required ? <span className="field__req">(bắt buộc)</span> : null}
        </label>
        <textarea
          id="ar-close-note"
          className="field__control a-textarea"
          rows={3}
          maxLength={REVIEW_NOTE_MAX}
          value={note}
          aria-invalid={touched && invalid !== null}
          aria-describedby={touched && invalid ? "ar-close-err" : undefined}
          onChange={(e) => setNote(e.target.value)}
        />
        {touched && invalid ? (
          <p id="ar-close-err" className="field__error" role="alert">
            {invalid}
          </p>
        ) : null}
      </div>
      {m.isError ? (
        <p className="field__error a-modal__error" role="alert">
          {stale ? "Đợt rà soát đã thay đổi ở nơi khác. Đóng hộp thoại và tải lại danh sách đợt." : errorMessage(m.error)}
        </p>
      ) : null}
    </Dialog>
  );
}
