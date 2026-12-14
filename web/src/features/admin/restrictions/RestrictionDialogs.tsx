"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components as Lp } from "@/api/generated/land-parcel-service";
import { Button } from "@/design";
import { ARTICLE55_LABELS, ARTICLE55_ORDER, type ConditionCode } from "@/design/status/article55";
import { newIdempotencyKey, type ParcelRestriction } from "../common/decisions";
import {
  MANUAL_SOURCES,
  RESTRICTION_IMPACT_LABEL,
  RESTRICTION_SOURCE_LABEL,
  RESTRICTION_SOURCES,
  RESTRICTION_TYPE_LABEL,
  RESTRICTION_TYPES,
  type RestrictionImpact,
  type RestrictionSource,
  type RestrictionType,
} from "../common/labels";
import { signOfficerAction, useOfficerSigning } from "../common/signing";
import { isSigningError } from "@/features/signing/remoteSigning";
import { SigningPanel } from "@/features/signing/SigningPanel";
import { Dialog } from "../common/ui";

type CreateRequest = Lp["schemas"]["RestrictionCreateRequest"];
export type CreateResult = Lp["schemas"]["RestrictionCreateResult"];

export const RELEASE_MIN_NOTE = 10;

export interface RestrictionDraft {
  parcelCode: string;
  documentNo: string;
  type: RestrictionType;
  authority: string;
  issuedDate: string;
  effectiveFrom: string;
  effectiveTo: string;
  effectiveToNote: string;
  impact: RestrictionImpact;
  affects: ConditionCode[];
  source: RestrictionSource;
  hasScan: boolean;
}

/** Kiểm trước khi gửi (QT-R2, BR-036): nguồn nhập tay bắt buộc kèm bản scan văn bản giấy. */
export function restrictionDraftErrors(d: RestrictionDraft): string[] {
  const out: string[] = [];
  if (!d.parcelCode.trim()) out.push("Nhập mã thửa đất.");
  if (!d.documentNo.trim()) out.push("Nhập số văn bản.");
  if (!d.authority.trim()) out.push("Nhập cơ quan ban hành.");
  if (!d.effectiveFrom) out.push("Nhập ngày có hiệu lực.");
  if (!d.effectiveTo && !d.effectiveToNote.trim()) out.push("Nhập ngày hết hiệu lực hoặc ghi rõ thời hạn chưa xác định.");
  if (d.effectiveTo && d.effectiveFrom && d.effectiveTo < d.effectiveFrom) out.push("Ngày hết hiệu lực phải sau ngày có hiệu lực.");
  if (MANUAL_SOURCES.includes(d.source) && !d.hasScan) out.push("Nguồn nhập tay phải kèm bản scan văn bản giấy.");
  return out;
}

function toRequest(d: RestrictionDraft): CreateRequest {
  return {
    parcel_code: d.parcelCode.trim(),
    document_no: d.documentNo.trim(),
    restriction_type: d.type,
    issuing_authority: d.authority.trim(),
    ...(d.issuedDate ? { issued_date: d.issuedDate } : {}),
    effective_from: d.effectiveFrom,
    effective_to: d.effectiveTo || null,
    ...(d.effectiveToNote.trim() ? { effective_to_note: d.effectiveToNote.trim() } : {}),
    impact: d.impact,
    affects_condition: d.affects,
    source: d.source,
  };
}

function toFormData(req: CreateRequest, file: File): FormData {
  const fd = new FormData();
  for (const [k, v] of Object.entries(req)) {
    if (v === undefined || v === null) continue;
    if (Array.isArray(v)) v.forEach((x) => fd.append(k, String(x)));
    else fd.append(k, String(v));
  }
  fd.append("scanned_file", file);
  return fd;
}

interface CreateProps {
  initialSource: RestrictionSource;
  onClose: () => void;
  onDone: (r: CreateResult | undefined) => void;
}

/** Ghi nhận văn bản ngăn chặn (POST /admin/restrictions). Hệ thống tự đánh dấu thửa và tạm dừng hồ sơ liên quan. */
export function CreateRestrictionDialog({ initialSource, onClose, onDone }: CreateProps) {
  const [d, setD] = useState<RestrictionDraft>({
    parcelCode: "",
    documentNo: "",
    type: "seizure",
    authority: "",
    issuedDate: "",
    effectiveFrom: "",
    effectiveTo: "",
    effectiveToNote: "",
    impact: "block_all",
    affects: ["no_seizure"],
    source: initialSource,
    hasScan: false,
  });
  const [file, setFile] = useState<File | null>(null);
  const [errors, setErrors] = useState<string[]>([]);
  const qc = useQueryClient();
  const set = (patch: Partial<RestrictionDraft>) => setD((cur) => ({ ...cur, ...patch }));
  const manual = MANUAL_SOURCES.includes(d.source);

  const m = useMutation({
    mutationFn: () => {
      const req = toRequest(d);
      const header = { "Idempotency-Key": newIdempotencyKey() };
      if (manual && file) {
        return unwrap(
          api.landParcel.POST("/admin/restrictions", {
            params: { header },
            body: req,
            bodySerializer: () => toFormData(req, file),
          }),
        );
      }
      return unwrap(api.landParcel.POST("/admin/restrictions", { params: { header }, body: req }));
    },
    onSuccess: (res) => {
      void qc.invalidateQueries({ queryKey: ["admin", "restrictions"] });
      onDone(res.data);
    },
    onError: (e: unknown) => setErrors([errorMessage(e)]),
  });

  function submit(e: FormEvent): void {
    e.preventDefault();
    const errs = restrictionDraftErrors({ ...d, hasScan: file !== null });
    setErrors(errs);
    if (errs.length === 0) m.mutate();
  }

  function toggle(code: ConditionCode): void {
    set({ affects: d.affects.includes(code) ? d.affects.filter((c) => c !== code) : [...d.affects, code] });
  }

  return (
    <Dialog
      title="Ghi nhận văn bản ngăn chặn"
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
            Huỷ
          </Button>
          <Button size="sm" type="submit" form="restr-form" disabled={m.isPending}>
            {m.isPending ? "Đang ghi nhận…" : "Ghi nhận văn bản"}
          </Button>
        </>
      }
    >
      <form id="restr-form" className="a-form" onSubmit={submit} noValidate>
        <div className="a-form__grid">
          <Field id="r-parcel" label="Mã thửa đất" required>
            <input id="r-parcel" className="field__control" value={d.parcelCode} onChange={(e) => set({ parcelCode: e.target.value })} />
          </Field>
          <Field id="r-doc" label="Số văn bản" required>
            <input id="r-doc" className="field__control" value={d.documentNo} onChange={(e) => set({ documentNo: e.target.value })} />
          </Field>
          <Field id="r-type" label="Loại" required>
            <select id="r-type" className="field__control" value={d.type} onChange={(e) => set({ type: e.target.value as RestrictionType })}>
              {RESTRICTION_TYPES.map((t) => (
                <option key={t} value={t}>
                  {RESTRICTION_TYPE_LABEL[t]}
                </option>
              ))}
            </select>
          </Field>
          <Field id="r-auth" label="Cơ quan ban hành" required>
            <input id="r-auth" className="field__control" value={d.authority} onChange={(e) => set({ authority: e.target.value })} />
          </Field>
          <Field id="r-src" label="Nguồn tiếp nhận" required>
            <select id="r-src" className="field__control" value={d.source} onChange={(e) => set({ source: e.target.value as RestrictionSource })}>
              {RESTRICTION_SOURCES.map((s) => (
                <option key={s} value={s}>
                  {RESTRICTION_SOURCE_LABEL[s]}
                </option>
              ))}
            </select>
          </Field>
          <Field id="r-impact" label="Mức tác động" required>
            <select id="r-impact" className="field__control" value={d.impact} onChange={(e) => set({ impact: e.target.value as RestrictionImpact })}>
              {(Object.keys(RESTRICTION_IMPACT_LABEL) as RestrictionImpact[]).map((i) => (
                <option key={i} value={i}>
                  {RESTRICTION_IMPACT_LABEL[i]}
                </option>
              ))}
            </select>
          </Field>
          <Field id="r-issued" label="Ngày ban hành">
            <input id="r-issued" type="date" className="field__control" value={d.issuedDate} onChange={(e) => set({ issuedDate: e.target.value })} />
          </Field>
          <Field id="r-from" label="Có hiệu lực từ" required>
            <input id="r-from" type="date" className="field__control" value={d.effectiveFrom} onChange={(e) => set({ effectiveFrom: e.target.value })} />
          </Field>
          <Field id="r-to" label="Hết hiệu lực">
            <input id="r-to" type="date" className="field__control" value={d.effectiveTo} onChange={(e) => set({ effectiveTo: e.target.value })} />
          </Field>
          <Field id="r-to-note" label="Ghi chú thời hạn (khi chưa xác định)">
            <input id="r-to-note" className="field__control" value={d.effectiveToNote} onChange={(e) => set({ effectiveToNote: e.target.value })} />
          </Field>
        </div>
        <fieldset className="a-reasons">
          <legend className="field__label">Khoản Điều 55 bị ảnh hưởng</legend>
          {ARTICLE55_ORDER.map((c, i) => (
            <label key={c} className={d.affects.includes(c) ? "a-reason on" : "a-reason"}>
              <input type="checkbox" checked={d.affects.includes(c)} onChange={() => toggle(c)} />
              <span className="a-reason__name">
                Khoản {i + 1}: {ARTICLE55_LABELS[c]}
              </span>
            </label>
          ))}
        </fieldset>
        <Field id="r-scan" label={manual ? "Bản scan văn bản giấy (bắt buộc với nguồn nhập tay)" : "Bản scan văn bản giấy"} required={manual}>
          <input id="r-scan" type="file" accept="application/pdf,image/*" className="field__control" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
        </Field>
        {errors.length > 0 ? (
          <ul className="field__error a-modal__error" role="alert">
            {errors.map((x) => (
              <li key={x}>{x}</li>
            ))}
          </ul>
        ) : null}
      </form>
    </Dialog>
  );
}

function Field({ id, label, required, children }: { id: string; label: string; required?: boolean; children: React.ReactNode }) {
  return (
    <div className="field">
      <label className="field__label" htmlFor={id}>
        {label} {required ? <span className="field__req">(bắt buộc)</span> : null}
      </label>
      {children}
    </div>
  );
}

interface ReleaseProps {
  restriction: ParcelRestriction;
  onClose: () => void;
  onDone: (msg: string) => void;
}

/** Gỡ chặn: chỉ cán bộ có quyền restriction.release, ghi căn cứ và ký số; hết hiệu lực không tự gỡ (BR-033). */
export function ReleaseDialog({ restriction, onClose, onDone }: ReleaseProps) {
  const [note, setNote] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const qc = useQueryClient();
  const signing = useOfficerSigning();
  const ifMatch = String(restriction.version ?? "");
  const m = useMutation({
    mutationFn: async () => {
      const body = await signOfficerAction(signing, {
        actionCode: "restriction.release",
        targetType: "parcel_restriction",
        targetId: restriction.id,
        ifMatch,
        body: { release_note: note.trim() },
        displayText: `Gỡ chặn văn bản ${restriction.document_no}`,
      });
      return unwrap(
        api.landParcel.POST("/admin/restrictions/{id}/release", {
          params: { path: { id: restriction.id }, header: { "If-Match": ifMatch } },
          body,
        }),
      );
    },
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "restrictions"] });
      onDone(`Đã gỡ chặn văn bản ${restriction.document_no}. Ghi mốc sổ cái: đang chờ ghi mốc.`);
    },
    // Lỗi ký hiện ở khối ký; lỗi gỡ chặn hiện ở dòng lỗi, giữ nguyên căn cứ đã nhập (UI-11).
    onError: (e: unknown) => {
      if (isSigningError(e)) return;
      signing.reset();
      setErr(errorMessage(e));
    },
  });
  return (
    <Dialog
      title={`Gỡ chặn văn bản ${restriction.document_no}`}
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          {signing.state.phase === "pending" ? (
            <Button variant="secondary" size="sm" onClick={signing.cancel}>
              Dừng chờ ký
            </Button>
          ) : (
            <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
              Huỷ
            </Button>
          )}
          <Button
            size="sm"
            disabled={m.isPending}
            onClick={() => {
              setErr(null);
              if (note.trim().length < RELEASE_MIN_NOTE) setErr(`Ghi căn cứ gỡ chặn, tối thiểu ${RELEASE_MIN_NOTE} ký tự.`);
              else m.mutate();
            }}
          >
            {m.isPending ? (signing.state.phase === "signed" ? "Đang gửi…" : "Đang chờ ký số…") : "Ký số và gỡ chặn"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        Thửa {restriction.parcel?.parcel_code ?? "—"}. Gỡ chặn chỉ khi có văn bản của cơ quan ban hành; thao tác được ghi nhật ký kiểm toán và ghi mốc sổ cái.
      </p>
      <div className="field">
        <label className="field__label" htmlFor="rel-note">
          Căn cứ gỡ chặn <span className="field__req">(bắt buộc)</span>
        </label>
        <textarea id="rel-note" className="field__control a-textarea" rows={3} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
      <SigningPanel state={signing.state} audience="officer" sending={m.isPending} />
      {err ? (
        <p className="field__error" role="alert">
          {err}
        </p>
      ) : null}
    </Dialog>
  );
}
