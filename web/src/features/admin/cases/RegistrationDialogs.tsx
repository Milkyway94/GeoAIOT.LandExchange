"use client";

// Bước 7 trên A-03 (docs/01 bước 7, docs/04 QT-F14, QT-F15; đề xuất của tài liệu, task T3.C1). Quyền case.register.
// Bắt đầu: contract_signing → registering. Hoàn tất: registering → completed, bắt buộc ký số (quyết định hành chính,
// ghi nhật ký kiểm toán và ghi mốc tức thời, CLAUDE.md ràng buộc 6).
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useMemo, useState } from "react";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { Button } from "@/design";
import { SigningPanel } from "@/features/signing/SigningPanel";
import { newIdempotencyKey } from "../common/decisions";
import { signOfficerAction, useOfficerSigning } from "../common/signing";
import { Dialog } from "../common/ui";
import {
  ANCHOR_LINE,
  SecondaryButton,
  SubmitError,
  failureHandler,
  pendingLabel,
  type DecisionOutcome,
  type DecisionTarget,
} from "../verify/DecisionDialogs";
import { completeRegistrationBody, completeRegistrationError, issuesNewCertificate, registrationErrorText } from "./registration";
import type { OfficerCaseDetail } from "./queries";

interface Props {
  target: DecisionTarget;
  detail: OfficerCaseDetail;
  onClose: () => void;
  onDone: (o: DecisionOutcome) => void;
}

function useRefreshCase() {
  const qc = useQueryClient();
  return () => {
    void qc.invalidateQueries({ queryKey: ["admin", "case"] });
    void qc.invalidateQueries({ queryKey: ["admin", "cases"] });
  };
}

/** Bắt đầu đăng ký biến động. Thân { note? }, If-Match, Idempotency-Key; không ký số theo hợp đồng. */
export function StartRegistrationDialog({ target, onClose, onDone }: Props) {
  const [note, setNote] = useState("");
  const key = useMemo(() => newIdempotencyKey(), []);
  const refresh = useRefreshCase();
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.transaction.POST("/admin/cases/{id}/start-registration", {
          params: { path: { id: target.id }, header: { "If-Match": String(target.version ?? ""), "Idempotency-Key": key } },
          body: note.trim() ? { note: note.trim() } : {},
        }),
      ),
    onSuccess: () => {
      refresh();
      onDone({
        title: `Đã bắt đầu đăng ký biến động hồ sơ ${target.caseCode}`,
        lines: ["Hồ sơ chuyển sang bước đăng ký biến động (bước 7). Công dân được thông báo các khoản phải nộp và hạn nộp.", ANCHOR_LINE],
      });
    },
    onError: (e: unknown) => {
      if (e instanceof ApiError && e.code === "CONFLICT_STALE_VERSION") refresh();
    },
  });
  return (
    <Dialog
      title={`Bắt đầu đăng ký biến động hồ sơ ${target.caseCode}`}
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
            Huỷ
          </Button>
          <Button size="sm" onClick={() => m.mutate()} disabled={m.isPending}>
            {m.isPending ? "Đang chuyển bước…" : "Bắt đầu đăng ký biến động"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        Điều kiện: đã có kết quả công chứng; với chuyển nhượng, tặng cho, thừa kế đã có thông báo nghĩa vụ tài chính của cơ quan thuế. Hai
        kết quả này do hệ thống nhận từ tổ chức công chứng và cơ quan thuế, không nhập tay tại đây.
      </p>
      <div className="field">
        <label className="field__label" htmlFor="reg-start-note">
          Ghi chú (không bắt buộc)
        </label>
        <textarea id="reg-start-note" className="field__control a-textarea" rows={3} maxLength={2000} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
      <SubmitError message={m.isError ? registrationErrorText(m.error) : null} />
    </Dialog>
  );
}

/** Hoàn tất đăng ký biến động (UI-11, ký số case.complete_registration). */
export function CompleteRegistrationDialog({ target, detail, onClose, onDone }: Props) {
  const caseType = detail.case_type;
  const needsCert = issuesNewCertificate(caseType);
  const [certId, setCertId] = useState("");
  const [note, setNote] = useState("");
  const [touched, setTouched] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const key = useMemo(() => newIdempotencyKey(), []);
  const refresh = useRefreshCase();
  const signing = useOfficerSigning();
  const onFailure = failureHandler(signing, setSubmitError);
  const validation = completeRegistrationError(caseType, certId);
  const ifMatch = String(target.version ?? "");
  const m = useMutation({
    mutationFn: async () => {
      const body = await signOfficerAction(signing, {
        actionCode: "case.complete_registration",
        targetType: "transaction_case",
        targetId: target.id,
        ifMatch,
        body: completeRegistrationBody(caseType, certId, note),
        displayText: `Hoàn tất đăng ký biến động hồ sơ ${target.caseCode}`,
      });
      return unwrap(
        api.transaction.POST("/admin/cases/{id}/complete-registration", {
          params: { path: { id: target.id }, header: { "If-Match": ifMatch, "Idempotency-Key": key } },
          body,
        }),
      );
    },
    onSuccess: () => {
      refresh();
      onDone({
        title: `Đã hoàn tất đăng ký biến động hồ sơ ${target.caseCode}`,
        lines: [
          needsCert ? "Hồ sơ hoàn tất, Giấy chứng nhận mới đã gắn với hồ sơ." : "Hồ sơ hoàn tất; thế chấp, cho thuê không cấp Giấy chứng nhận mới.",
          ANCHOR_LINE,
        ],
      });
    },
    onError: (e: unknown) => {
      if (e instanceof ApiError && !(e.code === "AUTH_SIGNATURE_INVALID")) {
        signing.reset();
        setSubmitError(registrationErrorText(e));
        return;
      }
      onFailure(e);
    },
  });
  function submit(): void {
    setTouched(true);
    setSubmitError(null);
    if (validation) return;
    m.mutate();
  }
  return (
    <Dialog
      title={`Hoàn tất đăng ký biến động hồ sơ ${target.caseCode}`}
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <SecondaryButton signing={signing} busy={m.isPending} onClose={onClose} />
          <Button size="sm" onClick={submit} disabled={m.isPending}>
            {m.isPending ? pendingLabel(signing) : "Ký số và hoàn tất"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        Đây là quyết định hành chính: ghi nhật ký kiểm toán kèm người quyết định và ghi mốc sổ cái. Điều kiện: mọi khoản thu của hồ sơ đã nộp,
        được miễn hoặc đã huỷ; iLIS đã xác nhận cập nhật biến động.
      </p>
      {needsCert ? (
        <div className="field">
          <label className="field__label" htmlFor="reg-cert">
            Mã định danh Giấy chứng nhận mới <span className="field__req">(bắt buộc)</span>
          </label>
          {/* CẦN CHỐT: T3.3b-NEW-CERT-LOOKUP — hợp đồng chưa có đường tra Giấy chứng nhận mới do iLIS cấp; cán bộ nhập mã định danh. */}
          <input id="reg-cert" className="field__control mono" value={certId} onChange={(e) => setCertId(e.target.value)} />
          <span className="field__hint">Mã định danh (UUID) của Giấy chứng nhận mới đã đồng bộ từ VNPT iLIS.</span>
        </div>
      ) : (
        <p className="a-hint">Thế chấp, cho thuê chỉ đăng ký biến động trên Giấy chứng nhận đang có, không cấp Giấy chứng nhận mới.</p>
      )}
      <div className="field">
        <label className="field__label" htmlFor="reg-done-note">
          Ghi chú (không bắt buộc)
        </label>
        <textarea id="reg-done-note" className="field__control a-textarea" rows={3} maxLength={2000} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
      {touched && validation ? (
        <p className="field__error" role="alert">
          {validation}
        </p>
      ) : null}
      <SigningPanel state={signing.state} audience="officer" sending={m.isPending && signing.state.phase === "signed"} />
      <SubmitError message={submitError} />
    </Dialog>
  );
}
