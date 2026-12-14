"use client";

// Bước 7 trên A-03 (docs/01 bước 7, docs/04 QT-F14, QT-F15; đề xuất của tài liệu, task T3.C1). Quyền case.register.
// Bắt đầu: contract_signing → registering. Hoàn tất: registering → completed, bắt buộc ký số (quyết định hành chính,
// ghi nhật ký kiểm toán và ghi mốc tức thời, CLAUDE.md ràng buộc 6).
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useMemo, useState } from "react";
import { api } from "@/api/client";
import { ApiError, errorMessage, unwrap } from "@/api/errors";
import { Button, ErrorState, LoadingState } from "@/design";
import { formatDate } from "@/lib/format";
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
import { useCan } from "../common/useCan";
import {
  REGISTRATION_NO_MAX,
  completeRegistrationBody,
  completeRegistrationError,
  issuesNewCertificate,
  needsRegistrationNo,
  registrationErrorText,
  selectableCertificates,
} from "./registration";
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

interface CertPickerProps {
  parcelId: string;
  value: string;
  onChange: (id: string) => void;
}

/**
 * Chọn Giấy chứng nhận mới trong certificates của GET /admin/parcels/{id} (QT-F15a). Giấy chứng nhận mới do VNPT iLIS cấp,
 * vào sàn qua đồng bộ; chưa thấy thì đồng bộ lại thửa. Sàn không tự tạo Giấy chứng nhận (ràng buộc 3).
 */
function CertificatePicker({ parcelId, value, onChange }: CertPickerProps) {
  const can = useCan();
  const q = useQuery({
    queryKey: ["admin", "parcel", parcelId],
    queryFn: async () => (await unwrap(api.landParcel.GET("/admin/parcels/{id}", { params: { path: { id: parcelId } } }))).data,
    enabled: parcelId !== "",
  });
  const resync = useMutation({
    mutationFn: () => unwrap(api.landParcel.POST("/admin/parcels/{id}/resync", { params: { path: { id: parcelId } }, body: {} })),
    onSuccess: () => void q.refetch(),
  });
  if (q.isPending) return <LoadingState label="Đang tải Giấy chứng nhận của thửa" lines={2} />;
  if (q.isError) return <ErrorState blockName="Giấy chứng nhận của thửa" message={errorMessage(q.error)} onRetry={() => void q.refetch()} />;
  const certs = selectableCertificates(q.data?.certificates);
  return (
    <fieldset className="a-form">
      <legend className="field__label">
        Giấy chứng nhận mới <span className="field__req">(bắt buộc)</span>
      </legend>
      {/* CẦN CHỐT: CC-212 — thứ tự cấp Giấy chứng nhận trên iLIS và hoàn tất trên sàn. */}
      {certs.length === 0 ? (
        <p className="a-hint">Thửa chưa có Giấy chứng nhận đã cấp nào trên sàn. Đồng bộ lại thửa từ VNPT iLIS sau khi iLIS cấp Giấy chứng nhận mới.</p>
      ) : (
        certs.map((c) => (
          <label key={c.id} className={c.id === value ? "a-reason on" : "a-reason"}>
            <input type="radio" name="reg-cert" value={c.id} checked={c.id === value} onChange={() => onChange(c.id ?? "")} />
            <span>
              <span className="a-reason__name mono">{c.certificate_no ?? "—"}</span>
              <span className="a-reason__basis">
                Cấp ngày {formatDate(c.issued_date)}
                {c.issued_by ? ` · ${c.issued_by}` : ""}
              </span>
            </span>
          </label>
        ))
      )}
      <span className="field__hint">Chọn Giấy chứng nhận mới do VNPT iLIS cấp, khác Giấy chứng nhận đang có lúc lập hồ sơ.</span>
      {can("parcel.sync.trigger") ? (
        <div>
          <Button variant="secondary" size="sm" onClick={() => resync.mutate()} disabled={resync.isPending}>
            {resync.isPending ? "Đang đồng bộ…" : "Đồng bộ lại thửa từ VNPT iLIS"}
          </Button>
          {resync.isError ? (
            <span className="field__error" role="alert">
              {errorMessage(resync.error)}
            </span>
          ) : null}
        </div>
      ) : null}
    </fieldset>
  );
}

/** Hoàn tất đăng ký biến động (UI-11, ký số case.complete_registration). */
export function CompleteRegistrationDialog({ target, detail, onClose, onDone }: Props) {
  const caseType = detail.case_type;
  const needsCert = issuesNewCertificate(caseType);
  const needsRegNo = needsRegistrationNo(caseType);
  const [certId, setCertId] = useState("");
  const [registrationNo, setRegistrationNo] = useState("");
  const [note, setNote] = useState("");
  const [touched, setTouched] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const key = useMemo(() => newIdempotencyKey(), []);
  const refresh = useRefreshCase();
  const signing = useOfficerSigning();
  const onFailure = failureHandler(signing, setSubmitError);
  const validation = completeRegistrationError(caseType, { certId, registrationNo });
  const ifMatch = String(target.version ?? "");
  const m = useMutation({
    mutationFn: async () => {
      const body = await signOfficerAction(signing, {
        actionCode: "case.complete_registration",
        targetType: "transaction_case",
        targetId: target.id,
        ifMatch,
        body: completeRegistrationBody(caseType, { certId, registrationNo, note }),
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
        <CertificatePicker parcelId={detail.parcel_detail?.id ?? ""} value={certId} onChange={setCertId} />
      ) : (
        <p className="a-hint">Thế chấp, cho thuê chỉ đăng ký biến động trên Giấy chứng nhận đang có, không cấp Giấy chứng nhận mới.</p>
      )}
      {needsRegNo ? (
        <div className="field">
          <label className="field__label" htmlFor="reg-no">
            Số đăng ký thế chấp <span className="field__req">(bắt buộc)</span>
          </label>
          <input
            id="reg-no"
            className="field__control mono"
            maxLength={REGISTRATION_NO_MAX}
            value={registrationNo}
            onChange={(e) => setRegistrationNo(e.target.value)}
            aria-describedby="reg-no-hint"
          />
          <span id="reg-no-hint" className="field__hint">
            Số do cơ quan đăng ký đất đai cấp khi đăng ký biện pháp bảo đảm; hệ thống ghi ngày đăng ký cùng lúc.
          </span>
        </div>
      ) : null}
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
