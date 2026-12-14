"use client";

import { type FormEvent, useEffect, useState } from "react";
import type { components } from "@/api/generated/transaction-service";
import { TextField } from "@/design";
import { formatVnd } from "@/lib/format";
import { formatPriceInput, parsePriceInput } from "../submit/submitView";
import { useAllowedCaseTypes } from "./queries";
import { ParcelParts } from "./ParcelParts";
import { SaveBar } from "./SaveBar";
import { ScopeFields } from "./ScopeFields";
import { counterPartyId, counterPartyPlan } from "./parties";
import {
  AREA_DECIMALS,
  LOAN_PURPOSE_LABEL,
  TAX_CODE_PATTERN,
  fromApiNumber,
  mortgageTermProblem,
  partiesOf,
  sameScope,
  scopeFromDetail,
  validateScope,
} from "./typeView";
import { useDraftSave } from "./useDraftSave";

type Detail = components["schemas"]["CitizenCaseDetail"];
type LoanPurpose = keyof typeof LOAN_PURPOSE_LABEL;

interface FormProps {
  detail: Detail;
  onDirty: (dirty: boolean) => void;
  onNext: () => void;
}

interface Errors {
  name?: string;
  taxCode?: string;
  amount?: string;
  term?: string;
  area?: string;
  description?: string;
}

/** C-18 bước 2 — Thông tin thế chấp: bên nhận thế chấp, số tiền được bảo đảm, thời hạn, phạm vi (SubmitMortgage.dc.html). */
export function MortgageForm({ detail, onDirty, onNext }: FormProps) {
  const md = detail.mortgage_detail ?? null;
  const mortgagee = partiesOf(detail.parties, "mortgagee")[0] ?? null;
  const allowed = useAllowedCaseTypes(detail.parcel_code ?? null);
  const remaining = fromApiNumber(allowed.data?.data?.remaining_partial_area_m2, AREA_DECIMALS);
  const ownPartial = detail.is_partial ? fromApiNumber(detail.partial_area_m2, AREA_DECIMALS) ?? 0 : 0;
  // Phần còn trống tính cả phần của chính hồ sơ này (đã nằm trong committed nếu hồ sơ là một phần).
  const maxUnits = remaining !== null ? remaining + ownPartial : null;
  const [name, setName] = useState(md?.credit_institution_name ?? "");
  const [branch, setBranch] = useState(md?.credit_institution_branch ?? "");
  const [purpose, setPurpose] = useState<LoanPurpose | null>(md?.loan_purpose ?? null);
  const [taxCode, setTaxCode] = useState(mortgagee?.tax_code ?? "");
  const [amount, setAmount] = useState(formatPriceInput(md?.secured_amount_vnd ?? null));
  const [from, setFrom] = useState(md?.term_from ?? "");
  const [to, setTo] = useState(md?.term_to ?? "");
  const [byObligation, setByObligation] = useState(Boolean(md && !md.term_to));
  const [note, setNote] = useState(md?.term_note ?? "");
  const initialScope = scopeFromDetail(detail);
  const [scope, setScope] = useState(initialScope);
  const [errors, setErrors] = useState<Errors>({});
  const [dirty, setDirty] = useState(false);
  const { save, precheck } = useDraftSave(detail);
  useEffect(() => onDirty(dirty), [dirty, onDirty]);
  const touch =
    <T,>(fn: (v: T) => void) =>
    (v: T) => {
      fn(v);
      setDirty(true);
    };

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    const found: Errors = {};
    const secured = parsePriceInput(amount);
    if (!name.trim()) found.name = "Nhập tên tổ chức tín dụng nhận thế chấp đúng như trên hợp đồng.";
    if (!TAX_CODE_PATTERN.test(taxCode)) found.taxCode = "Mã số doanh nghiệp gồm 10 chữ số (chi nhánh thêm 3 chữ số).";
    if (secured === null || secured <= 0) found.amount = "Nhập số tiền được bảo đảm, đơn vị đồng.";
    const term = mortgageTermProblem(from, to, byObligation, note);
    if (term) found.term = term;
    const sc = validateScope(scope, maxUnits);
    Object.assign(found, sc.errors);
    setErrors(found);
    if (Object.keys(found).length > 0 || secured === null) return;
    const scopeChanged = !sameScope(scope, initialScope);
    // Bên nhận thế chấp là tổ chức: sửa tại chỗ bằng id (tên, mã số doanh nghiệp), không thay dòng (QT-C9f).
    const plan = counterPartyPlan(
      detail.parties,
      "mortgagee",
      { role: "mortgagee", party_kind: "organization", full_name: name.trim(), tax_code: taxCode },
      mortgagee,
      mortgagee?.party_kind === "organization",
    );
    save.mutate(
      {
        patch: { ...(scopeChanged ? sc.fields : {}), parties: plan.parties },
        pruneId: plan.pruneId,
        detail: {
          kind: "mortgage",
          build: (fresh) => ({
            mortgagee_party_id: counterPartyId(fresh.parties, "mortgagee", plan.pruneId),
            credit_institution_name: name.trim(),
            // QT-MD7: chưa có danh mục tổ chức tín dụng (CC-85), mã để trống.
            credit_institution_code: null,
            credit_institution_branch: branch.trim() || null,
            loan_purpose: purpose,
            secured_amount_vnd: secured,
            term_from: from,
            term_to: byObligation ? null : to,
            term_note: byObligation ? note.trim() : null,
          }),
        },
      },
      { onSuccess: () => setDirty(false) },
    );
  }

  return (
    <form className="cd sb-sec" onSubmit={onSubmit} noValidate aria-labelledby="st-mortgage">
      <h2 id="st-mortgage" className="cc-h3">
        Thông tin thế chấp
      </h2>
      <p className="cd st-info sb-note">
        Bạn không phải nộp giấy tờ nhân thân. Họ tên, số định danh cá nhân, ngày sinh và nơi thường trú được hệ thống lấy trực tiếp
        từ VNeID mức 2.
      </p>
      <fieldset className="ac-fs">
        <legend className="cc-h4">Bên nhận thế chấp</legend>
        {/* CẦN CHỐT: CC-85 — chưa có danh mục và endpoint tổ chức tín dụng; QT-MD7 cho nhập tên tự do, mã để trống. */}
        <p className="cc-sub">
          Danh mục tổ chức tín dụng đã kết nối với sàn đang chờ Văn phòng Đăng ký đất đai thành phố công bố. Trong thời gian chờ,
          nhập đúng tên và mã số doanh nghiệp của tổ chức tín dụng như trên hợp đồng thế chấp; cán bộ đối chiếu khi tiếp nhận.
        </p>
        <div className="st-grid2">
          <TextField id="st-ci-name" label="Tổ chức tín dụng" required value={name} onChange={(e) => touch(setName)(e.target.value)} error={errors.name} />
          <TextField
            id="st-ci-branch"
            label="Chi nhánh, phòng giao dịch"
            maxLength={200}
            value={branch}
            onChange={(e) => touch(setBranch)(e.target.value)}
            hint="Nơi ký hợp đồng thế chấp"
          />
        </div>
        <TextField
          id="st-ci-tax"
          label="Mã số doanh nghiệp của bên nhận thế chấp"
          required
          inputMode="numeric"
          value={taxCode}
          onChange={(e) => touch(setTaxCode)(e.target.value.replace(/[^0-9-]/g, "").slice(0, 14))}
          error={errors.taxCode}
        />
      </fieldset>
      <fieldset className="ac-fs">
        <legend className="cc-h4">Khoản được bảo đảm</legend>
        <TextField
          id="st-amount"
          label="Số tiền vay được bảo đảm (đồng)"
          required
          inputMode="numeric"
          value={amount}
          onChange={(e) => touch(setAmount)(formatPriceInput(parsePriceInput(e.target.value)))}
          error={errors.amount}
          hint={parsePriceInput(amount) ? formatVnd(parsePriceInput(amount)) : "Số nguyên, đơn vị đồng."}
        />
        <div className="st-grid2">
          <TextField id="st-from" type="date" label="Thời hạn thế chấp từ ngày" required value={from} onChange={(e) => touch(setFrom)(e.target.value)} />
          <TextField id="st-to" type="date" label="Đến ngày" required={!byObligation} disabled={byObligation} value={byObligation ? "" : to} onChange={(e) => touch(setTo)(e.target.value)} />
        </div>
        <label className="cc-check">
          <input type="checkbox" checked={byObligation} onChange={() => touch(setByObligation)(!byObligation)} />
          Thời hạn theo nghĩa vụ được bảo đảm (hợp đồng không ghi ngày kết thúc)
        </label>
        {byObligation ? (
          <TextField id="st-term-note" label="Ghi rõ thời hạn theo hợp đồng" required value={note} onChange={(e) => touch(setNote)(e.target.value)} />
        ) : null}
        {errors.term ? (
          <p className="field__error" role="alert">
            {errors.term}
          </p>
        ) : null}
        <fieldset className="st-mode" aria-describedby="st-purpose-hint">
          <legend className="lb">Mục đích vay</legend>
          {(Object.keys(LOAN_PURPOSE_LABEL) as LoanPurpose[]).map((k) => (
            <label key={k} className="cc-radio">
              <input type="radio" name="st-purpose" checked={purpose === k} onChange={() => touch(setPurpose)(k)} />
              {LOAN_PURPOSE_LABEL[k]}
            </label>
          ))}
          <span id="st-purpose-hint" className="cc-sub">
            Thông tin thống kê, không ảnh hưởng điều kiện
          </span>
        </fieldset>
      </fieldset>
      <ScopeFields
        idPrefix="st-mg"
        noun="thế chấp"
        value={scope}
        onChange={touch(setScope)}
        parcelAreaM2={detail.parcel?.area_m2 ?? 0}
        maxUnits={maxUnits}
        errors={errors}
      />
      <section aria-labelledby="st-impact" className="st-impact">
        <h3 id="st-impact" className="cc-h4">
          Ảnh hưởng tới các hồ sơ khác trên thửa này
        </h3>
        <ParcelParts parcelCode={detail.parcel_code ?? ""} caseType="mortgage" ownCaseCode={detail.case_code} />
        <p className="cc-sub">
          Chuyển nhượng và thế chấp không mở cùng lúc: hồ sơ chuyển nhượng đang ở dạng nháp trên thửa này sẽ không gửi được cho tới
          khi giải chấp, và bản nháp đó được giữ nguyên.
        </p>
      </section>
      <SaveBar save={save} precheck={precheck} dirty={dirty} onNext={onNext} />
    </form>
  );
}
