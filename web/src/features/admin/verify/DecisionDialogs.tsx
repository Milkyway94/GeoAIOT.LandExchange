"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { Button, LoadingState, ErrorState } from "@/design";
import { formatDate } from "@/lib/format";
import {
  approveGate,
  buildApproveBody,
  buildRejectBody,
  newIdempotencyKey,
  parseRejectReasons,
  rejectError,
  supplementError,
  type VerificationDetail,
} from "../common/decisions";
import { ANCHOR_PENDING_TEXT } from "../common/anchor";
import { signDecision } from "../common/signing";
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

function headers(target: DecisionTarget) {
  return { "Idempotency-Key": newIdempotencyKey(), "If-Match": String(target.version ?? "") };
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
const ANCHOR_LINE = `Ghi mốc sổ cái: ${ANCHOR_PENDING_TEXT.toLowerCase()} — mã hiển thị ở khối Ghi mốc sổ cái khi lớp sổ cái xác nhận.`;

function SubmitError({ message }: { message: string | null }) {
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

  const mutation = useMutation({
    mutationFn: async () => {
      const body = buildRejectBody({ reasonCode }, reasons, await signDecision(`Từ chối hồ sơ ${target.caseCode}`));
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
    // Ký số hoặc gửi thất bại: không đóng hộp thoại, giữ lựa chọn của cán bộ (UI-11).
    onError: (err: unknown) => setSubmitError(err instanceof Error && err.name === "SigningError" ? err.message : errorMessage(err)),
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
          <Button variant="secondary" size="sm" onClick={onClose} disabled={mutation.isPending}>
            Huỷ
          </Button>
          <Button size="sm" onClick={submit} disabled={mutation.isPending || reasons.length === 0}>
            {mutation.isPending ? "Đang ký số và gửi…" : "Ký số và từ chối"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        Từ chối về nội dung. Công dân nhận quyết định kèm căn cứ pháp lý và có quyền khiếu nại trong thời hạn của mẫu lý do.
        Đây không phải “trả lại”: trả lại chỉ áp dụng khi quá hạn bổ sung.
      </p>
      {body}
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
      // CẦN CHỐT: T2.9-DOCTYPE-SCHEMA — phần tử danh mục loại giấy tờ chưa có lược đồ; đọc code, name.
      return ((res.data ?? []) as unknown[]).flatMap((raw) => {
        const r = raw as Record<string, unknown>;
        return typeof r.code === "string" && typeof r.name === "string" && r.is_identity_document !== true
          ? [{ code: r.code, name: r.name }]
          : [];
      });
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
}

/** Duyệt hồ sơ: gửi kết quả đủ bốn khoản và kiểm bổ sung riêng, ký số cá nhân (QT-AC4, QT-AC7). */
export function ApproveDialog({ target, verification, requiresTwoLevel, onClose, onDone }: ApproveDialogProps) {
  const [submitError, setSubmitError] = useState<string | null>(null);
  const invalidate = useInvalidateCase();
  const gate = approveGate(verification, requiresTwoLevel);
  const mutation = useMutation({
    mutationFn: async () => {
      const body = buildApproveBody(verification, await signDecision(`Duyệt hồ sơ ${target.caseCode}`), "");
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
      onDone({ title: `Đã duyệt hồ sơ ${target.caseCode}`, lines: [...lines, ANCHOR_LINE] });
    },
    onError: (err: unknown) => setSubmitError(err instanceof Error && err.name === "SigningError" ? err.message : errorMessage(err)),
  });
  return (
    <Dialog
      title={`${gate.label} ${target.caseCode}`}
      onClose={onClose}
      busy={mutation.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={mutation.isPending}>
            Huỷ
          </Button>
          <Button size="sm" disabled={!gate.allowed || mutation.isPending} onClick={() => mutation.mutate()}>
            {mutation.isPending ? "Đang ký số và gửi…" : `Ký số và ${gate.label.toLowerCase()}`}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        Gửi kết quả chính thức của bốn khoản Điều 55 và kiểm bổ sung thứ năm (tách riêng). Hệ thống đọc lại trực tiếp VNPT iLIS và
        văn bản ngăn chặn trước khi ghi; phát sinh ngăn chặn mới thì hồ sơ tự chuyển tạm dừng.
      </p>
      {!gate.allowed ? <p className="field__error">{gate.reason}</p> : null}
      <SubmitError message={submitError} />
    </Dialog>
  );
}

/** Lãnh đạo đơn vị duyệt cấp hai cho hồ sơ vượt ngưỡng giá trị (BR-060, POST leader-approve). */
export function LeaderApproveDialog({ target, onClose, onDone }: DialogBaseProps) {
  const [submitError, setSubmitError] = useState<string | null>(null);
  const invalidate = useInvalidateCase();
  const mutation = useMutation({
    mutationFn: async () => {
      const signature = await signDecision(`Lãnh đạo duyệt hồ sơ ${target.caseCode}`);
      return unwrap(
        api.transaction.POST("/admin/cases/{id}/leader-approve", {
          params: { path: { id: target.id }, header: headers(target) },
          body: { decision: "approve", signature },
        }),
      );
    },
    onSuccess: () => {
      invalidate();
      onDone({ title: `Lãnh đạo đã duyệt hồ sơ ${target.caseCode}`, lines: [ANCHOR_LINE] });
    },
    onError: (err: unknown) => setSubmitError(err instanceof Error && err.name === "SigningError" ? err.message : errorMessage(err)),
  });
  return (
    <Dialog
      title={`Lãnh đạo duyệt hồ sơ ${target.caseCode}`}
      onClose={onClose}
      busy={mutation.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={mutation.isPending}>
            Huỷ
          </Button>
          <Button size="sm" disabled={mutation.isPending} onClick={() => mutation.mutate()}>
            {mutation.isPending ? "Đang ký số và gửi…" : "Ký số và duyệt cấp hai"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">Hồ sơ vượt ngưỡng giá trị duyệt hai cấp; cán bộ xác thực đã kết luận đủ bốn khoản Điều 55.</p>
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
