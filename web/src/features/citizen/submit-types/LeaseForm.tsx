"use client";

import { type FormEvent, useEffect, useState } from "react";
import type { components } from "@/api/generated/transaction-service";
import { SelectField, TextField } from "@/design";
import { formatDate, formatVnd } from "@/lib/format";
import { formatPriceInput, parsePriceInput } from "../submit/submitView";
import { useAllowedCaseTypes } from "./queries";
import { ParcelParts } from "./ParcelParts";
import { SaveBar } from "./SaveBar";
import { ScopeFields } from "./ScopeFields";
import { counterPartyId, counterPartyPlan, type PartyInput } from "./parties";
import {
  AREA_DECIMALS,
  NATIONAL_ID_PATTERN,
  RENT_CYCLE_LABEL,
  TAX_CODE_PATTERN,
  fromApiNumber,
  leaseTermProblem,
  monthsBetween,
  partiesOf,
  sameScope,
  scopeFromDetail,
  validateScope,
} from "./typeView";
import { useDraftSave } from "./useDraftSave";

type Detail = components["schemas"]["CitizenCaseDetail"];
type RentCycle = components["schemas"]["LeaseRentCycle"];
type PartyKind = "organization" | "citizen";

interface FormProps {
  detail: Detail;
  onDirty: (dirty: boolean) => void;
  onNext: () => void;
}

interface Errors {
  lesseeId?: string;
  orgName?: string;
  term?: string;
  rent?: string;
  area?: string;
  description?: string;
}

/** C-20 bước 2 — Thông tin cho thuê: bên thuê, phần đất, thời hạn, giá thuê, kỳ trả (SubmitLease.dc.html). */
export function LeaseForm({ detail, onDirty, onNext }: FormProps) {
  const ld = detail.lease_detail ?? null;
  const lessee = partiesOf(detail.parties, "lessee")[0] ?? null;
  const allowedQ = useAllowedCaseTypes(detail.parcel_code ?? null);
  const allowed = allowedQ.data?.data;
  const ownPartial = detail.is_partial ? (fromApiNumber(detail.partial_area_m2, AREA_DECIMALS) ?? 0) : 0;
  const remaining = fromApiNumber(allowed?.remaining_partial_area_m2, AREA_DECIMALS);
  const maxUnits = remaining !== null ? remaining + ownPartial : null;
  const committed = fromApiNumber(allowed?.committed_partial_area_m2, AREA_DECIMALS) ?? 0;
  const hasMortgage = (allowed?.open_cases ?? []).some((c) => c.case_type === "mortgage");
  const wholeDisabled = committed > 0 ? "Không chọn được vì thửa đang có phần đã thế chấp hoặc đã cho thuê" : null;
  const parcel = detail.parcel;
  const [kind, setKind] = useState<PartyKind>(lessee?.party_kind ?? "organization");
  const savedOrg = lessee?.party_kind === "organization" ? lessee : null;
  // Tổ chức: mã số doanh nghiệp đọc lại được (CaseParty.tax_code); cá nhân: số định danh chỉ nhập khi thêm hoặc đổi người.
  const [lesseeId, setLesseeId] = useState(savedOrg?.tax_code ?? "");
  const [orgName, setOrgName] = useState(savedOrg?.full_name ?? "");
  const [repName, setRepName] = useState(savedOrg?.representative_name ?? "");
  const [hqAddress, setHqAddress] = useState(savedOrg?.head_office_address ?? "");
  const [landUse, setLandUse] = useState(ld?.land_use_purpose ?? "");
  const initialScope = scopeFromDetail(detail);
  const [scope, setScope] = useState(initialScope);
  const [from, setFrom] = useState(ld?.lease_from ?? "");
  const [to, setTo] = useState(ld?.lease_to ?? "");
  const [rent, setRent] = useState(formatPriceInput(ld?.rent_amount_vnd ?? null));
  const [cycle, setCycle] = useState<RentCycle>(ld?.rent_cycle ?? "yearly");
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
  const months = monthsBetween(from, to);
  // Thửa đang có phần bị ràng buộc thì chỉ cho thuê được một phần (đọc sau khi allowed-case-types về).
  const effScope = wholeDisabled && !scope.isPartial ? { ...scope, isPartial: true } : scope;

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    const found: Errors = {};
    const rentVnd = parsePriceInput(rent);
    const keepCitizen = kind === "citizen" && lessee?.party_kind === "citizen" && lesseeId === "";
    const idOk = kind === "organization" ? TAX_CODE_PATTERN.test(lesseeId) : keepCitizen || NATIONAL_ID_PATTERN.test(lesseeId);
    if (!idOk) found.lesseeId = kind === "organization" ? "Mã số doanh nghiệp gồm 10 chữ số (chi nhánh thêm 3 chữ số)." : "Số định danh cá nhân gồm 12 chữ số.";
    if (kind === "organization" && !orgName.trim()) found.orgName = "Nhập tên tổ chức thuê như trên Giấy chứng nhận đăng ký doanh nghiệp.";
    const term = leaseTermProblem(from, to, parcel?.term_type, parcel?.term_end_date);
    if (term) found.term = term;
    if (rentVnd === null || rentVnd <= 0) found.rent = "Nhập giá thuê, đơn vị đồng.";
    const sc = validateScope(effScope, maxUnits);
    Object.assign(found, sc.errors);
    setErrors(found);
    if (Object.keys(found).length > 0 || rentVnd === null) return;
    const scopeChanged = !sameScope(effScope, initialScope);
    const next: PartyInput =
      kind === "organization"
        ? {
            role: "lessee",
            party_kind: "organization",
            full_name: orgName.trim(),
            tax_code: lesseeId,
            representative_name: repName.trim() || undefined,
            head_office_address: hqAddress.trim() || undefined,
          }
        : { role: "lessee", party_kind: "citizen", national_id: lesseeId };
    // Cùng tổ chức sửa tại chỗ bằng id; giữ cá nhân đã khai thì sửa tại chỗ; đổi người hoặc đổi loại bên thì thêm dòng mới
    // rồi bỏ dòng cũ sau khi lease-detail trỏ sang dòng mới (QT-C9f).
    const inPlace = lessee?.party_kind === kind && (kind === "organization" || keepCitizen);
    const plan = counterPartyPlan(detail.parties, "lessee", next, lessee, inPlace);
    save.mutate(
      {
        patch: { ...(scopeChanged ? sc.fields : {}), parties: plan.parties },
        pruneId: plan.pruneId,
        detail: {
          kind: "lease",
          build: (fresh) => ({
            lessee_party_id: counterPartyId(fresh.parties, "lessee", plan.pruneId),
            lease_from: from,
            lease_to: to,
            rent_amount_vnd: rentVnd,
            rent_cycle: cycle,
            // Artboard không có ô cho thuê lại; giữ giá trị đã lưu, mặc định false theo OpenAPI.
            sublease_allowed: ld?.sublease_allowed ?? false,
            land_use_purpose: landUse.trim() || null,
          }),
        },
      },
      { onSuccess: () => setDirty(false) },
    );
  }

  return (
    <form className="cd sb-sec" onSubmit={onSubmit} noValidate aria-labelledby="st-lease">
      <h2 id="st-lease" className="cc-h3">
        Thông tin cho thuê
      </h2>
      <section aria-labelledby="st-parts-h">
        <h3 id="st-parts-h" className="cc-h4">
          Tình trạng hiện tại của thửa đất
        </h3>
        <p className="cc-sub">Phần đất còn trống để cho thuê được tính sau khi trừ phần đã thế chấp và phần đã cho thuê.</p>
        <ParcelParts parcelCode={detail.parcel_code ?? ""} caseType="lease" ownCaseCode={detail.case_code} />
        {hasMortgage ? (
          <p className="cd cd--alert-warn sb-note">
            Nếu cho thuê cả phần đang thế chấp, hợp đồng thuê phải có văn bản đồng ý của bên nhận thế chấp; nộp văn bản này ở bước 3.
          </p>
        ) : null}
      </section>
      <p className="cd st-info sb-note">
        Bạn không phải nộp giấy tờ nhân thân. Nếu bên thuê là cá nhân đã có VNeID mức 2, hệ thống đối chiếu thông tin tự động và cả
        hai bên đều không phải nộp giấy tờ nhân thân.
      </p>
      <fieldset className="ac-fs">
        <legend className="cc-h4">Bên thuê</legend>
        <div className="st-scope__opts">
          <label className="st-opt">
            <input type="radio" name="st-lessee-kind" checked={kind === "organization"} onChange={() => {
                touch(setKind)("organization");
                setLesseeId(savedOrg?.tax_code ?? "");
              }} />
            <span>
              <strong>Tổ chức</strong>
              <span className="cc-sub">Doanh nghiệp, hợp tác xã, đơn vị sự nghiệp</span>
            </span>
          </label>
          <label className="st-opt">
            <input type="radio" name="st-lessee-kind" checked={kind === "citizen"} onChange={() => {
                touch(setKind)("citizen");
                setLesseeId("");
              }} />
            <span>
              <strong>Cá nhân</strong>
              <span className="cc-sub">Đối chiếu qua số định danh cá nhân</span>
            </span>
          </label>
        </div>
        {kind === "organization" ? (
          <>
            <div className="st-grid2">
              <TextField id="st-org-name" label="Tên tổ chức thuê" required value={orgName} onChange={(e) => touch(setOrgName)(e.target.value)} error={errors.orgName} />
              <TextField
                id="st-lessee-id"
                label="Mã số doanh nghiệp"
                required
                inputMode="numeric"
                autoComplete="off"
                value={lesseeId}
                onChange={(e) => touch(setLesseeId)(e.target.value.replace(/[^0-9-]/g, "").slice(0, 14))}
                error={errors.lesseeId}
                hint="Đối chiếu với Cơ sở dữ liệu quốc gia về đăng ký doanh nghiệp khi có đầu nối; tới đó cán bộ kiểm khi tiếp nhận."
              />
              <TextField id="st-org-rep" label="Người đại diện theo pháp luật" value={repName} onChange={(e) => touch(setRepName)(e.target.value)} />
              <TextField id="st-org-hq" label="Địa chỉ trụ sở" value={hqAddress} onChange={(e) => touch(setHqAddress)(e.target.value)} />
            </div>
          </>
        ) : (
          <>
            {lessee?.party_kind === "citizen" ? (
              <p className="cc-sub">
                Bên thuê đã khai: <strong>{lessee.full_name}</strong>
                {lessee.national_id_masked ? <> · <span className="mono">{lessee.national_id_masked}</span></> : null}. Chỉ nhập số định danh bên dưới khi
                đổi người thuê.
              </p>
            ) : null}
            <TextField
              id="st-lessee-id"
              label="Số định danh cá nhân của bên thuê"
              required={lessee?.party_kind !== "citizen"}
              inputMode="numeric"
              autoComplete="off"
              value={lesseeId}
              onChange={(e) => touch(setLesseeId)(e.target.value.replace(/[^0-9]/g, "").slice(0, 12))}
              error={errors.lesseeId}
              hint="Thông tin nhân thân của bên thuê lấy từ VNeID khi họ xác nhận tham gia."
            />
          </>
        )}
      </fieldset>
      <ScopeFields
        idPrefix="st-ls"
        noun="cho thuê"
        value={effScope}
        onChange={touch(setScope)}
        parcelAreaM2={parcel?.area_m2 ?? 0}
        maxUnits={maxUnits}
        wholeDisabledReason={wholeDisabled}
        errors={errors}
      />
      <fieldset className="ac-fs">
        <legend className="cc-h4">Thời hạn và giá thuê</legend>
        <p className="cc-sub">Thời hạn thuê không được vượt quá thời hạn sử dụng đất còn lại của thửa.</p>
        <div className="st-grid2">
          <TextField id="st-lease-from" type="date" label="Thuê từ ngày" required value={from} onChange={(e) => touch(setFrom)(e.target.value)} />
          <TextField
            id="st-lease-to"
            type="date"
            label="Đến ngày"
            required
            value={to}
            onChange={(e) => touch(setTo)(e.target.value)}
            hint={
              [
                months !== null ? `${months} tháng` : null,
                parcel?.term_type === "fixed_term" && parcel.term_end_date ? `thời hạn sử dụng đất đến ${formatDate(parcel.term_end_date)}` : "thời hạn sử dụng đất lâu dài",
              ]
                .filter(Boolean)
                .join(" · ") || undefined
            }
          />
        </div>
        {errors.term ? (
          <p className="field__error" role="alert">
            {errors.term}
          </p>
        ) : null}
        <div className="st-grid2">
          <TextField
            id="st-rent"
            label="Giá thuê (đồng)"
            required
            inputMode="numeric"
            value={rent}
            onChange={(e) => touch(setRent)(formatPriceInput(parsePriceInput(e.target.value)))}
            error={errors.rent}
            hint={
              parsePriceInput(rent)
                ? `${formatVnd(parsePriceInput(rent))} mỗi kỳ${cycle === "lump_sum" ? " (tổng cả thời hạn)" : ""}`
                : "Số nguyên, đơn vị đồng. Trả một lần thì ghi tổng tiền thuê cả thời hạn."
            }
          />
          <SelectField
            id="st-cycle"
            label="Kỳ trả tiền thuê"
            required
            value={cycle}
            onChange={(e) => touch(setCycle)(e.target.value as RentCycle)}
            options={(Object.keys(RENT_CYCLE_LABEL) as RentCycle[]).map((c) => ({ value: c, label: RENT_CYCLE_LABEL[c] }))}
          />
        </div>
        <div className="field">
          <label className="field__label" htmlFor="st-land-use">
            Mục đích sử dụng đất trong thời gian thuê
          </label>
          <textarea
            id="st-land-use"
            className="field__control"
            rows={3}
            maxLength={500}
            value={landUse}
            onChange={(e) => touch(setLandUse)(e.target.value)}
            aria-describedby="st-land-use-hint"
          />
          <span id="st-land-use-hint" className="field__hint">
            Bên thuê không được thay đổi mục đích sử dụng đất. Vi phạm thì hợp đồng thuê bị xử lý theo pháp luật về đất đai.
          </span>
        </div>
      </fieldset>
      <section className="st-impact" aria-labelledby="st-no-steps">
        <h3 id="st-no-steps" className="cc-h4">
          Hồ sơ này không có hai bước nào
        </h3>
        <ul className="st-plain">
          <li>
            Không có bước đặt cọc qua sàn. Tiền thuê do hai bên tự thoả thuận và trả trực tiếp cho nhau. Sàn không giữ tiền, không bảo
            lãnh và không phải một bên trong hợp đồng thuê.
          </li>
          <li>Không có bước công bố tin rao bán. Thông tin về bên thuê và giá thuê không công khai trên sàn.</li>
        </ul>
      </section>
      <SaveBar save={save} precheck={precheck} dirty={dirty} onNext={onNext} />
    </form>
  );
}
