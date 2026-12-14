"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { Button, LoadingState, ErrorState } from "@/design";
import { formatDate } from "@/lib/format";
import { transactionValueLine } from "./approveValue";
import {
  approveGate,
  buildApproveBody,
  buildRejectBody,
  newIdempotencyKey,
  parseRejectReasons,
  rejectError,
  rejectReasonErrorText,
  supplementError,
  type ManualConclusion,
  type VerificationDetail,
} from "../common/decisions";
import { ANCHOR_PENDING_TEXT } from "../common/anchor";
import { signOfficerAction, useOfficerSigning } from "../common/signing";
import { isSigningError, signatureInvalidText } from "@/features/signing/remoteSigning";
import { SigningPanel } from "@/features/signing/SigningPanel";
import type { RemoteSigning } from "@/features/signing/useRemoteSigning";
import { Dialog } from "../common/ui";

export interface DecisionTarget {
  id: string;
  caseCode: string;
  version: number | undefined;
}

export interface DecisionOutcome {
  title: string;
  lines: string[];
}

interface DialogBaseProps {
  target: DecisionTarget;
  onClose: () => void;
  onDone: (outcome: DecisionOutcome) => void;
}

function ifMatchOf(target: DecisionTarget): string {
  return String(target.version ?? "");
}

function headers(target: DecisionTarget) {
  return { "Idempotency-Key": newIdempotencyKey(), "If-Match": ifMatchOf(target) };
}

/** Lỗi ký hiện ở khối ký (SigningPanel); lỗi của thao tác hiện ở dòng lỗi và cho ký lại bằng yêu cầu mới. */
export function failureHandler(signing: RemoteSigning, setSubmitError: (m: string | null) => void) {
  return (err: unknown) => {
    if (isSigningError(err)) {
      setSubmitError(null);
      return;
    }
    signing.reset();
    setSubmitError(signatureInvalidText(err, "officer") ?? errorMessage(err));
  };
}

/** Nút phụ của UI-11: đang chờ xác nhận ký thì là "Dừng chờ ký", ngoài ra là "Huỷ". */
export function SecondaryButton({ signing, busy, onClose }: { signing: RemoteSigning; busy: boolean; onClose: () => void }) {
  if (signing.state.phase === "pending") {
    return (
      <Button variant="secondary" size="sm" onClick={signing.cancel}>
        Dừng chờ ký
      </Button>
    );
  }
  return (
    <Button variant="secondary" size="sm" onClick={onClose} disabled={busy}>
      Huỷ
    </Button>
  );
}

export function pendingLabel(signing: RemoteSigning): string {
  return signing.state.phase === "signed" ? "Đang gửi…" : "Đang chờ ký số…";
}

function useInvalidateCase() {
  const qc = useQueryClient();
  return () => {
    void qc.invalidateQueries({ queryKey: ["admin", "case"] });
    void qc.invalidateQueries({ queryKey: ["admin", "verifications"] });
    void qc.invalidateQueries({ queryKey: ["admin", "cases"] });
  };
}

/** Dòng trạng thái ghi mốc sau một quyết định: luôn "đang chờ" cho tới khi chi tiết hồ sơ trả mốc đã xác nhận. */
export const ANCHOR_LINE = `Ghi mốc sổ cái: ${ANCHOR_PENDING_TEXT.toLowerCase()} — mã hiển thị ở khối Ghi mốc sổ cái khi lớp sổ cái xác nhận.`;

export function SubmitError({ message }: { message: string | null }) {
  if (!message) return null;
  return (
    <p className="field__error a-modal__error" role="alert">
      {message}
    </p>
  );
}

/**
 * Từ chối hồ sơ: chỉ chọn một lý do theo mẫu chuẩn; căn cứ pháp lý hiển thị theo mẫu và do hệ thống
 * điền vào quyết định. Không có ô nhập lý do tự do (CLAUDE.md ràng buộc 7, BR-009, QT-AC10).
 */
export function RejectDialog({ target, onClose, onDone }: DialogBaseProps) {
  const [reasonCode, setReasonCode] = useState("");
  const [touched, setTouched] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const invalidate = useInvalidateCase();
  const reasonsQ = useQuery({
    queryKey: ["admin", "reject-reasons"],
    queryFn: async () => parseRejectReasons((await unwrap(api.transaction.GET("/admin/reject-reasons", { params: { query: { page_size: 100 } } }))).data),
  });
  const reasons = reasonsQ.data ?? [];
  const selected = reasons.find((r) => r.code === reasonCode);
  const validation = rejectError({ reasonCode }, reasons);

  const signing = useOfficerSigning();
  const onFailure = failureHandler(signing, setSubmitError);
  const mutation = useMutation({
    mutationFn: async () => {
      const body = await signOfficerAction(signing, {
        actionCode: "case.reject",
        targetType: "transaction_case",
        targetId: target.id,
        ifMatch: ifMatchOf(target),
        body: buildRejectBody({ reasonCode }, reasons),
        displayText: `Từ chối hồ sơ ${target.caseCode}`,
      });
      return unwrap(
        api.transaction.POST("/admin/cases/{id}/reject", { params: { path: { id: target.id }, header: headers(target) }, body }),
      );
    },
    onSuccess: (res) => {
      invalidate();
      const d = res.data;
      onDone({
        title: `Đã từ chối hồ sơ ${target.caseCode}`,
        lines: [
          `Lý do: ${d?.reject_reason?.name ?? selected?.name ?? reasonCode}`,
          `Căn cứ pháp lý: ${d?.reject_reason?.legal_basis ?? selected?.legalBasis ?? "—"}`,
          d?.appeal?.is_appealable === false
            ? "Quyết định này không thuộc diện khiếu nại theo mẫu lý do."
            : `Công dân có quyền khiếu nại trong ${d?.appeal?.appeal_days ?? selected?.appealDays ?? 30} ngày${d?.appeal?.appeal_deadline_at ? `, hạn ${formatDate(d.appeal.appeal_deadline_at)}` : ""}.`,
          ANCHOR_LINE,
        ],
      });
    },
    // Ký số hoặc gửi thất bại: không đóng hộp thoại, giữ lựa chọn của cán bộ (UI-11). Riêng 422
    // CASE_REJECT_REASON_REQUIRED (mẫu vừa ngừng dùng hoặc không có, QT-AC10a): tải lại danh mục và bỏ lựa chọn cũ.
    onError: (err: unknown) => {
      const reasonText = rejectReasonErrorText(err);
      if (reasonText) {
        signing.reset();
        setReasonCode("");
        setTouched(false);
        setSubmitError(reasonText);
        void reasonsQ.refetch();
        return;
      }
      onFailure(err);
    },
  });

  function submit(): void {
    setTouched(true);
    setSubmitError(null);
    if (validation) return;
    mutation.mutate();
  }

  let body;
  if (reasonsQ.isPending) body = <LoadingState label="Đang tải mẫu lý do từ chối" lines={2} />;
  else if (reasonsQ.isError) body = <ErrorState blockName="Mẫu lý do từ chối" message={errorMessage(reasonsQ.error)} onRetry={() => void reasonsQ.refetch()} />;
  else if (reasons.length === 0)
    body = <p className="state__text">Chưa có mẫu lý do từ chối nào đang dùng, nên chưa thể từ chối hồ sơ. Đề nghị quản trị hệ thống kiểm tra danh mục.</p>;
  else
    body = (
      <fieldset className="a-reasons" aria-describedby={touched && validation ? "reject-err" : undefined}>
        <legend className="field__label">
          Lý do theo mẫu chuẩn <span className="field__req">(bắt buộc)</span>
        </legend>
        {reasons.map((r) => (
          <label key={r.code} className={r.code === reasonCode ? "a-reason on" : "a-reason"}>
            <input type="radio" name="reject_reason" value={r.code} checked={r.code === reasonCode} onChange={() => setReasonCode(r.code)} />
            <span>
              <span className="a-reason__name">{r.name}</span>
              <span className="a-reason__basis">Căn cứ: {r.legalBasis}</span>
            </span>
          </label>
        ))}
        {touched && validation ? (
          <span id="reject-err" className="field__error" role="alert">
            {validation}
          </span>
        ) : null}
      </fieldset>
    );

  return (
    <Dialog
      title={`Từ chối hồ sơ ${target.caseCode}`}
      onClose={onClose}
      busy={mutation.isPending}
      footer={
        <>
          <SecondaryButton signing={signing} busy={mutation.isPending} onClose={onClose} />
          <Button size="sm" onClick={submit} disabled={mutation.isPending || reasons.length === 0}>
            {mutation.isPending ? pendingLabel(signing) : "Ký số và từ chối"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        Từ chối về nội dung. Công dân nhận quyết định kèm căn cứ pháp lý và có quyền khiếu nại trong thời hạn của mẫu lý do.
        Đây không phải “trả lại”: trả lại chỉ áp dụng khi quá hạn bổ sung.
      </p>
      {body}
      <SigningPanel state={signing.state} audience="officer" sending={mutation.isPending} />
      <SubmitError message={submitError} />
    </Dialog>
  );
}

const SUPPLEMENT_DOC_TYPES_FALLBACK: readonly { code: string; name: string }[] = [];

/** Yêu cầu bổ sung: chọn loại giấy tờ và nêu nội dung; hạn 15 ngày, dừng đếm thời hạn xử lý. */
export function SupplementDialog({ target, onClose, onDone }: DialogBaseProps) {
  const [docTypes, setDocTypes] = useState<string[]>([]);
  const [reason, setReason] = useState("");
  const [touched, setTouched] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const invalidate = useInvalidateCase();
  const typesQ = useQuery({
    queryKey: ["admin", "document-types"],
    queryFn: async () => {
      const res = await unwrap(api.document.GET("/admin/document-types", {}));
      // Danh mục document_type không có loại giấy tờ nhân thân (lấy từ VNeID, ràng buộc 8); bỏ loại đã ngừng dùng.
      return (res.data ?? [])
        .filter((t) => t.is_active !== false)
        .sort((a, b) => (a.sort_order ?? 0) - (b.sort_order ?? 0))
        .map((t) => ({ code: t.code, name: t.name }));
    },
  });
  const types = typesQ.data ?? SUPPLEMENT_DOC_TYPES_FALLBACK;
  const validation = supplementError(docTypes, reason);
  const mutation = useMutation({
    mutationFn: () =>
      unwrap(
        api.transaction.POST("/admin/cases/{id}/request-supplement", {
          params: { path: { id: target.id }, header: { "If-Match": String(target.version ?? "") } },
          body: { requested_document_types: docTypes, reason_text: reason.trim() },
        }),
      ),
    onSuccess: (res) => {
      invalidate();
      onDone({
        title: `Đã gửi yêu cầu bổ sung hồ sơ ${target.caseCode}`,
        lines: [
          `Hạn công dân phản hồi: ${formatDate(res.data?.due_at)}. Thời hạn xử lý tạm dừng đếm trong thời gian chờ.`,
          "Quá hạn không phản hồi thì hồ sơ bị trả lại (khác với từ chối).",
        ],
      });
    },
    onError: (err: unknown) => setSubmitError(errorMessage(err)),
  });

  function toggle(code: string): void {
    setDocTypes((cur) => (cur.includes(code) ? cur.filter((c) => c !== code) : [...cur, code]));
  }

  return (
    <Dialog
      title={`Yêu cầu bổ sung hồ sơ ${target.caseCode}`}
      onClose={onClose}
      busy={mutation.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={mutation.isPending}>
            Huỷ
          </Button>
          <Button
            size="sm"
            disabled={mutation.isPending}
            onClick={() => {
              setTouched(true);
              setSubmitError(null);
              if (!validation) mutation.mutate();
            }}
          >
            {mutation.isPending ? "Đang gửi…" : "Gửi yêu cầu bổ sung"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">Giấy tờ nhân thân lấy từ VNeID nên không yêu cầu công dân nộp bổ sung.</p>
      {typesQ.isPending ? <LoadingState label="Đang tải danh mục loại giấy tờ" lines={2} /> : null}
      {typesQ.isError ? <ErrorState blockName="Danh mục loại giấy tờ" message={errorMessage(typesQ.error)} onRetry={() => void typesQ.refetch()} /> : null}
      {typesQ.isSuccess ? (
        <fieldset className="a-reasons">
          <legend className="field__label">
            Giấy tờ cần bổ sung <span className="field__req">(bắt buộc)</span>
          </legend>
          {types.map((t) => (
            <label key={t.code} className={docTypes.includes(t.code) ? "a-reason on" : "a-reason"}>
              <input type="checkbox" checked={docTypes.includes(t.code)} onChange={() => toggle(t.code)} />
              <span className="a-reason__name">{t.name}</span>
            </label>
          ))}
        </fieldset>
      ) : null}
      <div className="field">
        <label className="field__label" htmlFor="supp-reason">
          Nội dung cần bổ sung gửi công dân <span className="field__req">(bắt buộc)</span>
        </label>
        <textarea id="supp-reason" className="field__control a-textarea" rows={3} value={reason} onChange={(e) => setReason(e.target.value)} />
      </div>
      {touched && validation ? (
        <p className="field__error" role="alert">
          {validation}
        </p>
      ) : null}
      <SubmitError message={submitError} />
    </Dialog>
  );
}

interface ApproveDialogProps extends DialogBaseProps {
  verification: VerificationDetail;
  requiresTwoLevel: boolean;
  /** Kết luận thủ công kiểm bổ sung thứ năm của cán bộ, gửi trong supplementary_check_results. */
  suppDraft?: ManualConclusion | null;
}

/** Duyệt hồ sơ: gửi kết quả đủ bốn khoản và kiểm bổ sung riêng, ký số cá nhân (QT-AC4, QT-AC7). */
export function ApproveDialog({ target, verification, requiresTwoLevel, suppDraft = null, onClose, onDone }: ApproveDialogProps) {
  const [submitError, setSubmitError] = useState<string | null>(null);
  const invalidate = useInvalidateCase();
  const gate = approveGate(verification, requiresTwoLevel, suppDraft);
  const signing = useOfficerSigning();
  const mutation = useMutation({
    mutationFn: async () => {
      const body = await signOfficerAction(signing, {
        actionCode: "case.approve",
        targetType: "transaction_case",
        targetId: target.id,
        ifMatch: ifMatchOf(target),
        body: buildApproveBody(verification, "", suppDraft),
        displayText: `Duyệt hồ sơ ${target.caseCode}`,
      });
      return unwrap(
        api.transaction.POST("/admin/cases/{id}/approve", { params: { path: { id: target.id }, header: headers(target) }, body }),
      );
    },
    onSuccess: (res) => {
      invalidate();
      const d = res.data;
      const lines =
        d?.state === "pending_leader_approval"
          ? [d.message ?? "Giá trị giao dịch vượt ngưỡng, hồ sơ chuyển chờ lãnh đạo đơn vị duyệt thêm."]
          : ["Hồ sơ đã chuyển sang bước tiếp theo."];
      const value = transactionValueLine(d);
      onDone({ title: `Đã duyệt hồ sơ ${target.caseCode}`, lines: [...lines, ...(value ? [value] : []), ANCHOR_LINE] });
    },
    onError: failureHandler(signing, setSubmitError),
  });
  return (
    <Dialog
      title={`${gate.label} ${target.caseCode}`}
      onClose={onClose}
      busy={mutation.isPending}
      footer={
        <>
          <SecondaryButton signing={signing} busy={mutation.isPending} onClose={onClose} />
          <Button
            size="sm"
            disabled={!gate.allowed || mutation.isPending}
            onClick={() => {
              setSubmitError(null);
              mutation.mutate();
            }}
          >
            {mutation.isPending ? pendingLabel(signing) : `Ký số và ${gate.label.toLowerCase()}`}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        Gửi kết quả chính thức của bốn khoản Điều 55 và kiểm bổ sung thứ năm (tách riêng). Hệ thống đọc lại trực tiếp VNPT iLIS và
        văn bản ngăn chặn trước khi ghi; phát sinh ngăn chặn mới thì hồ sơ tự chuyển tạm dừng.
      </p>
      {!gate.allowed ? <p className="field__error">{gate.reason}</p> : null}
      {suppDraft?.result === "fail" ? (
        <p className="a-text-w">
          Bạn kết luận kiểm bổ sung “Không bị hạn chế quyền” là không đạt. Kiểm này không thuộc Điều 55; việc chặn hay chỉ cảnh báo
          khi duyệt theo cấu hình của hệ thống (chưa chốt, CC-167), kết luận được ghi vào nhật ký kiểm toán.
        </p>
      ) : null}
      <SigningPanel state={signing.state} audience="officer" sending={mutation.isPending} />
      <SubmitError message={submitError} />
    </Dialog>
  );
}

/** Lãnh đạo đơn vị duyệt cấp hai cho hồ sơ vượt ngưỡng giá trị (BR-060, POST leader-approve). */
export function LeaderApproveDialog({ target, onClose, onDone }: DialogBaseProps) {
  const [submitError, setSubmitError] = useState<string | null>(null);
  const invalidate = useInvalidateCase();
  const signing = useOfficerSigning();
  const mutation = useMutation({
    mutationFn: async () => {
      const body = await signOfficerAction(signing, {
        actionCode: "case.leader_approve",
        targetType: "transaction_case",
        targetId: target.id,
        ifMatch: ifMatchOf(target),
        body: { decision: "approve" as const },
        displayText: `Lãnh đạo duyệt hồ sơ ${target.caseCode}`,
      });
      return unwrap(
        api.transaction.POST("/admin/cases/{id}/leader-approve", {
          params: { path: { id: target.id }, header: headers(target) },
          body,
        }),
      );
    },
    onSuccess: () => {
      invalidate();
      onDone({ title: `Lãnh đạo đã duyệt hồ sơ ${target.caseCode}`, lines: [ANCHOR_LINE] });
    },
    onError: failureHandler(signing, setSubmitError),
  });
  return (
    <Dialog
      title={`Lãnh đạo duyệt hồ sơ ${target.caseCode}`}
      onClose={onClose}
      busy={mutation.isPending}
      footer={
        <>
          <SecondaryButton signing={signing} busy={mutation.isPending} onClose={onClose} />
          <Button
            size="sm"
            disabled={mutation.isPending}
            onClick={() => {
              setSubmitError(null);
              mutation.mutate();
            }}
          >
            {mutation.isPending ? pendingLabel(signing) : "Ký số và duyệt cấp hai"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">Hồ sơ vượt ngưỡng giá trị duyệt hai cấp; cán bộ xác thực đã kết luận đủ bốn khoản Điều 55.</p>
      <SigningPanel state={signing.state} audience="officer" sending={mutation.isPending} />
      <SubmitError message={submitError} />
    </Dialog>
  );
}

/** Kết quả sau quyết định, hiển thị trong trang (không phải thông báo nổi tự tắt). */
export function OutcomeNote({ outcome, onDismiss }: { outcome: DecisionOutcome; onDismiss: () => void }) {
  return (
    <div className="cd a-outcome" role="status">
      <p className="a-outcome__title">{outcome.title}</p>
      <ul>
        {outcome.lines.map((l) => (
          <li key={l}>{l}</li>
        ))}
      </ul>
      <Button variant="secondary" size="sm" onClick={onDismiss}>
        Đóng thông báo
      </Button>
    </div>
  );
}
