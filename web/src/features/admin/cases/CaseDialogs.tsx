"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { Button } from "@/design";
import { Dialog } from "../common/ui";
import type { DecisionOutcome, DecisionTarget } from "../verify/DecisionDialogs";

type SuspendReason = "dispute" | "restriction" | "data_mismatch" | "court_order" | "other";

const SUSPEND_REASONS: readonly { code: SuspendReason; label: string }[] = [
  { code: "dispute", label: "Có tranh chấp" },
  { code: "restriction", label: "Có văn bản ngăn chặn" },
  { code: "data_mismatch", label: "Lệch dữ liệu với VNPT iLIS" },
  { code: "court_order", label: "Có quyết định của Toà án" },
  { code: "other", label: "Lý do khác" },
];

const MIN_TEXT = 10;

interface Props {
  target: DecisionTarget;
  onClose: () => void;
  onDone: (o: DecisionOutcome) => void;
}

/**
 * Tạm dừng hồ sơ (POST suspend): dừng đếm thời hạn. Sàn không phán quyết tranh chấp dân sự;
 * tiền cọc nếu có giữ nguyên tại Kho bạc (QD-COC-01).
 */
export function SuspendDialog({ target, onClose, onDone }: Props) {
  const [reason, setReason] = useState<SuspendReason>("dispute");
  const [text, setText] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const qc = useQueryClient();
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.transaction.POST("/admin/cases/{id}/suspend", {
          params: { path: { id: target.id }, header: { "If-Match": String(target.version ?? "") } },
          body: { reason_code: reason, reason_text: text.trim() },
        }),
      ),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "case"] });
      onDone({
        title: `Đã tạm dừng hồ sơ ${target.caseCode}`,
        lines: ["Thời hạn xử lý dừng đếm. Tiền cọc (nếu có) giữ nguyên tại Kho bạc; sàn không phán quyết tranh chấp."],
      });
    },
    onError: (e: unknown) => setErr(errorMessage(e)),
  });
  return (
    <Dialog
      title={`Tạm dừng hồ sơ ${target.caseCode}`}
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
              setErr(null);
              if (text.trim().length < MIN_TEXT) setErr(`Nêu căn cứ tạm dừng, tối thiểu ${MIN_TEXT} ký tự.`);
              else m.mutate();
            }}
          >
            Tạm dừng hồ sơ
          </Button>
        </>
      }
    >
      <div className="field">
        <label className="field__label" htmlFor="sus-reason">
          Lý do tạm dừng <span className="field__req">(bắt buộc)</span>
        </label>
        <select id="sus-reason" className="field__control" value={reason} onChange={(e) => setReason(e.target.value as SuspendReason)}>
          {SUSPEND_REASONS.map((r) => (
            <option key={r.code} value={r.code}>
              {r.label}
            </option>
          ))}
        </select>
      </div>
      <div className="field">
        <label className="field__label" htmlFor="sus-text">
          Căn cứ tạm dừng <span className="field__req">(bắt buộc)</span>
        </label>
        <textarea id="sus-text" className="field__control a-textarea" rows={3} value={text} onChange={(e) => setText(e.target.value)} />
      </div>
      {err ? (
        <p className="field__error" role="alert">
          {err}
        </p>
      ) : null}
    </Dialog>
  );
}

interface ConfirmUnitProps {
  parcelId: string;
  parcelCode: string;
  candidates: readonly { code: string; name: string }[];
  onClose: () => void;
  onDone: (o: DecisionOutcome) => void;
}

/** Xác nhận đơn vị hành chính hiện hành cho địa chỉ cũ trên GCN (BR-019, POST confirm-admin-unit). */
export function ConfirmUnitDialog({ parcelId, parcelCode, candidates, onClose, onDone }: ConfirmUnitProps) {
  const [code, setCode] = useState(candidates[0]?.code ?? "");
  const [note, setNote] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const qc = useQueryClient();
  const m = useMutation({
    mutationFn: () =>
      unwrap(api.landParcel.POST("/admin/parcels/{id}/confirm-admin-unit", { params: { path: { id: parcelId } }, body: { admin_unit_code: code, note: note.trim() } })),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "case"] });
      onDone({ title: `Đã xác nhận đơn vị hành chính cho thửa ${parcelCode}`, lines: ["Hồ sơ được chuyển bước đăng bộ khi đủ điều kiện khác."] });
    },
    onError: (e: unknown) => setErr(errorMessage(e)),
  });
  return (
    <Dialog
      title={`Xác nhận đơn vị hành chính — thửa ${parcelCode}`}
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
            Huỷ
          </Button>
          <Button
            size="sm"
            disabled={m.isPending || !code}
            onClick={() => {
              setErr(null);
              if (note.trim().length === 0) setErr("Ghi căn cứ xác nhận.");
              else m.mutate();
            }}
          >
            Xác nhận đơn vị
          </Button>
        </>
      }
    >
      <div className="field">
        <label className="field__label" htmlFor="cu-unit">
          Đơn vị hành chính hiện hành <span className="field__req">(bắt buộc)</span>
        </label>
        <select id="cu-unit" className="field__control" value={code} onChange={(e) => setCode(e.target.value)}>
          {candidates.map((c) => (
            <option key={c.code} value={c.code}>
              {c.name}
            </option>
          ))}
        </select>
      </div>
      <div className="field">
        <label className="field__label" htmlFor="cu-note">
          Căn cứ xác nhận <span className="field__req">(bắt buộc)</span>
        </label>
        <textarea id="cu-note" className="field__control a-textarea" rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
      {err ? (
        <p className="field__error" role="alert">
          {err}
        </p>
      ) : null}
    </Dialog>
  );
}
