"use client";

// Ghi nhận tranh chấp tiền cọc trên A-07 (QT-F16, QT-F17; BR-044, BR-045). Đề xuất của tài liệu, task T3.C1.
// Sàn chỉ GHI NHẬN: không phán quyết tranh chấp, không ra lệnh giải ngân hay hoàn trả khoản đang tranh chấp
// (CLAUDE.md ràng buộc 5). Tiền giữ nguyên tại Kho bạc đến khi có thoả thuận của hai bên có công chứng hoặc
// bản án, quyết định của toà án; giải ngân hay hoàn trả theo căn cứ đó là lệnh riêng.
import { useMutation } from "@tanstack/react-query";
import { useId, useMemo, useState } from "react";
import { errorMessage } from "@/api/errors";
import { Button } from "@/design";
import { SigningPanel } from "@/features/signing/SigningPanel";
import { formatVnd } from "@/lib/format";
import { sha256Hex } from "@/lib/sha256";
import { signOfficerAction, useOfficerSigning } from "../common/signing";
import { newIdempotencyKey } from "../common/decisions";
import { Dialog } from "../common/ui";
import { ANCHOR_LINE, SecondaryButton, SubmitError, failureHandler, pendingLabel } from "../verify/DecisionDialogs";
import {
  DISPUTE_KINDS,
  DISPUTE_KIND_LABEL,
  disputeCloseBody,
  disputeCloseErrors,
  disputeOpenError,
  todayVn,
  type DisputeCloseDraft,
  type EscrowDeposit,
} from "./financeView";
import { useCloseDispute, useOpenDispute } from "./queries";

interface Props {
  deposit: EscrowDeposit;
  onClose: () => void;
  onDone: (message: string) => void;
}

function DepositLead({ deposit }: { deposit: EscrowDeposit }) {
  return (
    <p className="a-modal__lead">
      Khoản cọc của hồ sơ <span className="mono">{deposit.case_code ?? "—"}</span> · {formatVnd(deposit.amount_vnd)} đ đang giữ tại Kho bạc
      Nhà nước.
    </p>
  );
}

/** Ghi nhận hai bên không thống nhất về tiền cọc: holding hoặc overdue sang disputed. */
export function DisputeOpenDialog({ deposit, onClose, onDone }: Props) {
  const [note, setNote] = useState("");
  const [touched, setTouched] = useState(false);
  const open = useOpenDispute();
  const err = disputeOpenError(note);
  function submit(): void {
    setTouched(true);
    if (err) return;
    open.mutate({ deposit, note }, { onSuccess: () => onDone(`Đã ghi nhận tranh chấp tiền cọc của hồ sơ ${deposit.case_code ?? ""}. Tiền giữ nguyên tại Kho bạc.`) });
  }
  return (
    <Dialog
      title="Ghi nhận tranh chấp tiền cọc"
      onClose={onClose}
      busy={open.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={open.isPending}>
            Huỷ
          </Button>
          <Button size="sm" onClick={submit} disabled={open.isPending}>
            {open.isPending ? "Đang ghi nhận…" : "Ghi nhận tranh chấp"}
          </Button>
        </>
      }
    >
      <DepositLead deposit={deposit} />
      <p className="a-hint">
        Cán bộ ghi nhận việc hai bên không thống nhất về tiền cọc. Sàn không phán quyết tranh chấp: tiền giữ nguyên tại Kho bạc cho đến khi có
        văn bản thoả thuận của hai bên có công chứng hoặc bản án, quyết định của toà án. Khi đang tranh chấp không có lệnh giải ngân hay hoàn
        trả.
      </p>
      <div className="field">
        <label className="field__label" htmlFor="dsp-note">
          Nội dung hai bên không thống nhất <span className="field__req">(bắt buộc)</span>
        </label>
        <textarea id="dsp-note" className="field__control a-textarea" rows={4} value={note} onChange={(e) => setNote(e.target.value)} />
        <span className="field__hint">Ghi theo trình bày của các bên, không phải nhận định của sàn. Nội dung vào nhật ký kiểm toán.</span>
      </div>
      <SubmitError message={touched && err ? err : open.isError ? errorMessage(open.error) : null} />
    </Dialog>
  );
}

const EMPTY_CLOSE: DisputeCloseDraft = { kind: "", basis: "", documentNo: "", documentDate: "", sha256: "" };

function FileDigest({ value, onChange }: { value: string; onChange: (hex: string, name: string) => void }) {
  const id = useId();
  const [name, setName] = useState("");
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  async function pick(file: File | undefined): Promise<void> {
    if (!file) return;
    setBusy(true);
    setErr(null);
    try {
      const hex = await sha256Hex(file);
      setName(file.name);
      onChange(hex, file.name);
    } catch (e) {
      setErr(e instanceof Error ? e.message : "Không tính được mã băm của tệp.");
      onChange("", "");
    } finally {
      setBusy(false);
    }
  }
  return (
    <div className="field">
      <label className="field__label" htmlFor={id}>
        Tệp văn bản <span className="field__req">(bắt buộc)</span>
      </label>
      <input id={id} type="file" className="field__control" accept=".pdf,application/pdf" onChange={(e) => void pick(e.target.files?.[0])} />
      <span className="field__hint">
        {/* CẦN CHỐT: CC-202 — cách đưa tệp văn bản lên sàn; hiện chỉ gửi mã băm SHA-256 tính tại trình duyệt. */}
        Mã băm SHA-256 tính ngay trên máy của bạn; tệp không gửi lên ở bước này (cách lưu tệp đang chờ chốt).
      </span>
      {busy ? <span className="field__hint">Đang tính mã băm…</span> : null}
      {value && !busy ? (
        <span className="field__hint">
          {name ? `${name} · ` : ""}SHA-256 <span className="mono dsp-hash">{value}</span>
        </span>
      ) : null}
      {err ? (
        <span className="field__error" role="alert">
          {err}
        </span>
      ) : null}
    </div>
  );
}

/** Ghi nhận căn cứ đóng tranh chấp (UI-11, ký số): disputed về holding. */
export function DisputeCloseDialog({ deposit, onClose, onDone }: Props) {
  const [d, setD] = useState<DisputeCloseDraft>(EMPTY_CLOSE);
  const [touched, setTouched] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const today = useMemo(() => todayVn(new Date()), []);
  const errs = disputeCloseErrors(d, today);
  const key = useMemo(() => newIdempotencyKey(), []);
  const close = useCloseDispute(key);
  const signing = useOfficerSigning();
  const onFailure = failureHandler(signing, setSubmitError);
  const ifMatch = String(deposit.version ?? "");
  const mutation = useMutation({
    mutationFn: async () => {
      const body = await signOfficerAction(signing, {
        actionCode: "escrow.dispute_close",
        targetType: "escrow_deposit",
        targetId: deposit.id ?? "",
        ifMatch,
        body: disputeCloseBody(d),
        displayText: `Ghi nhận căn cứ đóng tranh chấp tiền cọc hồ sơ ${deposit.case_code ?? ""}`,
      });
      return close.mutateAsync({ deposit, ifMatch, body });
    },
    onSuccess: () =>
      onDone(
        `Đã ghi nhận căn cứ đóng tranh chấp của hồ sơ ${deposit.case_code ?? ""}. Khoản cọc về trạng thái đang giữ; giải ngân hay hoàn trả theo căn cứ là lệnh riêng. ${ANCHOR_LINE}`,
      ),
    onError: onFailure,
  });
  function submit(): void {
    setTouched(true);
    setSubmitError(null);
    if (errs.length) return;
    mutation.mutate();
  }
  return (
    <Dialog
      title="Ghi nhận căn cứ đóng tranh chấp tiền cọc"
      onClose={onClose}
      busy={mutation.isPending}
      footer={
        <>
          <SecondaryButton signing={signing} busy={mutation.isPending} onClose={onClose} />
          <Button size="sm" onClick={submit} disabled={mutation.isPending}>
            {mutation.isPending ? pendingLabel(signing) : "Ký số và ghi nhận"}
          </Button>
        </>
      }
    >
      <DepositLead deposit={deposit} />
      <p className="a-hint">
        Chỉ ghi nhận căn cứ do bên khác lập: văn bản thoả thuận của hai bên có công chứng, hoặc bản án, quyết định của toà án. Sàn không phán
        quyết tranh chấp. Sau khi ghi nhận, khoản cọc về trạng thái đang giữ; giải ngân hay hoàn trả theo căn cứ là lệnh riêng do Kho bạc thực
        hiện.
      </p>
      <fieldset className="a-form">
        <legend className="field__label">
          Loại căn cứ <span className="field__req">(bắt buộc)</span>
        </legend>
        {DISPUTE_KINDS.map((k) => (
          <label key={k} className="a-check">
            <input type="radio" name="dsp-kind" checked={d.kind === k} onChange={() => setD({ ...d, kind: k })} />
            {DISPUTE_KIND_LABEL[k]}
          </label>
        ))}
      </fieldset>
      <div className="dsp-row">
        <div className="field">
          <label className="field__label" htmlFor="dsp-no">
            Số văn bản <span className="field__req">(bắt buộc)</span>
          </label>
          <input id="dsp-no" className="field__control mono" value={d.documentNo} onChange={(e) => setD({ ...d, documentNo: e.target.value })} />
        </div>
        <div className="field">
          <label className="field__label" htmlFor="dsp-date">
            Ngày văn bản <span className="field__req">(bắt buộc)</span>
          </label>
          <input id="dsp-date" type="date" max={today} className="field__control" value={d.documentDate} onChange={(e) => setD({ ...d, documentDate: e.target.value })} />
        </div>
      </div>
      <div className="field">
        <label className="field__label" htmlFor="dsp-basis">
          Tóm tắt nội dung văn bản <span className="field__req">(bắt buộc)</span>
        </label>
        <textarea id="dsp-basis" className="field__control a-textarea" rows={3} value={d.basis} onChange={(e) => setD({ ...d, basis: e.target.value })} />
      </div>
      <FileDigest value={d.sha256} onChange={(hex) => setD((cur) => ({ ...cur, sha256: hex }))} />
      {touched && errs.length ? (
        <ul className="a-modal__error" role="alert">
          {errs.map((e) => (
            <li key={e}>{e}</li>
          ))}
        </ul>
      ) : null}
      <SigningPanel state={signing.state} audience="officer" sending={mutation.isPending && signing.state.phase === "signed"} />
      <SubmitError message={submitError} />
    </Dialog>
  );
}
