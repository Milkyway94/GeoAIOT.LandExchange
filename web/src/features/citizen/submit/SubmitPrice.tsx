"use client";

import { useMutation, useQueryClient } from "@tanstack/react-query";
import { type FormEvent, useEffect, useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { ARTICLE55_LABELS, Badge, Button, TextField, article55ResultView } from "@/design";
import { formatPercent, formatPricePerM2, formatPriceShort } from "@/lib/format";
import { deviationOrNull, knownReference } from "@/lib/referencePrice";
import {
  NATIONAL_ID_PATTERN,
  counterpartLabel,
  counterpartRole,
  formatPriceInput,
  parsePriceInput,
  precheckGate,
  type SubmitCaseType,
} from "./submitView";

type Detail = components["schemas"]["CitizenCaseDetail"];
type PaymentMode = "through_platform" | "direct_transfer" | "other_agreement";

const PAYMENT_LABEL: Readonly<Record<PaymentMode, string>> = {
  through_platform: "Đặt cọc qua tài khoản tạm giữ tại Kho bạc",
  direct_transfer: "Hai bên tự thanh toán trực tiếp",
  other_agreement: "Thoả thuận khác",
};

const SUPPLEMENTARY_LABEL = "Không bị hạn chế quyền (kiểm bổ sung, không thuộc Điều 55)";

interface Props {
  detail: Detail;
  caseType: SubmitCaseType;
  onDirty: (dirty: boolean) => void;
  onNext: () => void;
}

export function Precheck({ summary }: { summary: components["schemas"]["VerificationSummary"] }) {
  const gate = precheckGate(summary);
  return (
    <section className="sb-precheck" aria-labelledby="sb-pre">
      <h3 id="sb-pre" className="cc-h4">
        Kiểm tra sơ bộ điều kiện Điều 55 Luật Kinh doanh bất động sản 2023 · đạt {gate.passed}/4
      </h3>
      <ul className="sb-checks">
        {(summary.conditions ?? []).map((c) => {
          const v = article55ResultView(c.result);
          return (
            <li key={c.condition_code} className="sb-check">
              <span>{c.condition_code ? ARTICLE55_LABELS[c.condition_code] : "—"}</span>
              <Badge tone={v.tone}>{v.label}</Badge>
            </li>
          );
        })}
        {(summary.supplementary_checks ?? []).map((c) => {
          const v = article55ResultView(c.result);
          return (
            <li key={c.check_code} className="sb-check sb-check--extra">
              <span>{SUPPLEMENTARY_LABEL}</span>
              <Badge tone={v.tone}>{v.label}</Badge>
            </li>
          );
        })}
      </ul>
      {gate.blocked ? (
        <p className="cd cd--alert-err sb-note" role="alert">
          Có điều kiện không đạt nên chưa gửi được hồ sơ. Liên hệ chi nhánh Văn phòng Đăng ký đất đai nơi có đất để được hướng
          dẫn.
        </p>
      ) : gate.undetermined > 0 ? (
        <p className="cd cd--alert-warn sb-note">
          Có {gate.undetermined} điều kiện chưa xác định được tự động; cán bộ sẽ kiểm tra thủ công sau khi bạn nộp. Kết quả sơ bộ
          này chưa phải kết luận.
        </p>
      ) : null}
      {summary.notice ? <p className="cc-sub">{summary.notice}</p> : null}
    </section>
  );
}

/** Bước 2: giá, cách thanh toán, bên nhận, công khai tin; lưu bằng PATCH kèm If-Match rồi kiểm sơ bộ. */
export function SubmitPrice({ detail, caseType, onDirty, onNext }: Props) {
  const client = useQueryClient();
  const caseId = detail.id ?? "";
  const existingCounterpart = detail.parties?.find((p) => p.role === counterpartRole(caseType));
  const [price, setPrice] = useState(formatPriceInput(detail.declared_price_vnd ?? null));
  const [payment, setPayment] = useState<PaymentMode>("direct_transfer");
  const [nationalId, setNationalId] = useState("");
  const [publish, setPublish] = useState(caseType === "transfer");
  const [publishPrice, setPublishPrice] = useState(false);
  const [showPhone, setShowPhone] = useState(false);
  const [errors, setErrors] = useState<{ price?: string; nationalId?: string }>({});
  const [dirty, setDirty] = useState(false);
  useEffect(() => onDirty(dirty), [dirty, onDirty]);

  const save = useMutation({
    mutationFn: (body: components["schemas"]["CasePatchRequest"]) =>
      unwrap(
        api.transaction.PATCH("/cases/{id}", {
          params: { path: { id: caseId }, header: { "If-Match": String(detail.version ?? "") } },
          body,
        }),
      ),
    onSuccess: () => {
      setDirty(false);
      void client.invalidateQueries({ queryKey: ["case", caseId] });
      precheck.mutate();
    },
  });
  const precheck = useMutation({
    mutationFn: () => unwrap(api.transaction.POST("/cases/{id}/precheck", { params: { path: { id: caseId } } })),
  });

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    const value = caseType === "transfer" ? parsePriceInput(price) : null;
    const found: typeof errors = {};
    if (caseType === "transfer" && (value === null || value <= 0)) found.price = "Nhập giá chuyển nhượng ghi trên hợp đồng, đơn vị đồng.";
    if (!existingCounterpart && !NATIONAL_ID_PATTERN.test(nationalId)) found.nationalId = "Số định danh cá nhân gồm 12 chữ số.";
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    save.mutate({
      ...(value !== null ? { declared_price_vnd: value } : {}),
      payment_mode: caseType === "transfer" ? payment : "other_agreement",
      publish_listing: caseType === "transfer" ? publish : false,
      allow_price_publication: publishPrice,
      show_phone_on_listing: showPhone,
      ...(existingCounterpart ? {} : { parties: [{ role: counterpartRole(caseType), party_kind: "citizen" as const, national_id: nationalId }] }),
    });
  }
  const assessment = save.data?.data;
  const gate = precheckGate(precheck.data?.data);
  const touch = <T,>(fn: (v: T) => void) => (v: T) => {
    fn(v);
    setDirty(true);
  };
  const ref = detail.parcel?.reference_price;
  // G-REFPRICE: giá tham chiếu lấy từ thửa đất, thiếu thì từ kết quả đánh giá giá; chưa có thì không hiện tỉ lệ lệch.
  const refTotal = knownReference(ref?.total_vnd, assessment?.reference_price_vnd);
  const deviation = deviationOrNull(refTotal, assessment?.price_deviation_pct);

  return (
    <form className="cd sb-sec" onSubmit={onSubmit} noValidate aria-labelledby="sb-price">
      <h2 id="sb-price" className="cc-h3">
        Giá và điều kiện
      </h2>
      {caseType === "transfer" ? (
        <div className="sb-price">
          <TextField
            id="sb-price-input"
            label="Giá chuyển nhượng theo hợp đồng (đồng)"
            required
            inputMode="numeric"
            value={price}
            onChange={(e) => touch(setPrice)(formatPriceInput(parsePriceInput(e.target.value)))}
            error={errors.price}
            hint="Ghi đúng giá trên hợp đồng. Giá khai thấp hơn thực tế là vi phạm và cơ quan thuế có quyền ấn định lại."
          />
          <div className="sb-ref">
            <span className="lb">Giá tham chiếu nhà nước</span>
            <span className="vl tn">{refTotal !== null ? formatPriceShort(refTotal) : "Chưa xác định"}</span>
            {ref?.price_per_m2 ? <span className="cc-muted tn">{formatPricePerM2(ref.price_per_m2)} × hệ số K {ref.k_coefficient ?? "—"}</span> : null}
          </div>
        </div>
      ) : (
        <p className="cc-sub">Tặng cho không khai giá giao dịch; nghĩa vụ tài chính tính theo bảng giá đất và quy định miễn giảm.</p>
      )}
      {assessment ? (
        <p className={assessment.price_assessment === "below_table" ? "cd cd--alert-warn sb-note" : "cd sb-note"} role="status">
          {assessment.price_message}
          {deviation !== null ? ` Chênh lệch so với giá tham chiếu: ${formatPercent(deviation)}.` : ""}
        </p>
      ) : null}
      {existingCounterpart ? (
        <p className="cc-sub">
          Bên nhận: <strong>{existingCounterpart.full_name}</strong> · <span className="mono">{existingCounterpart.national_id_masked}</span>
        </p>
      ) : (
        <TextField
          id="sb-nid"
          label={counterpartLabel(caseType)}
          required
          inputMode="numeric"
          autoComplete="off"
          value={nationalId}
          onChange={(e) => touch(setNationalId)(e.target.value.replace(/[^0-9]/g, "").slice(0, 12))}
          error={errors.nationalId}
          hint="Thông tin nhân thân của bên nhận lấy từ VNeID khi họ xác nhận tham gia; không cần tải ảnh căn cước."
        />
      )}
      {caseType === "transfer" ? (
        <>
          <fieldset className="ac-fs">
            <legend className="lb">Cách thanh toán</legend>
            {(Object.keys(PAYMENT_LABEL) as PaymentMode[]).map((m) => (
              <label key={m} className="cc-radio">
                <input type="radio" name="payment" checked={payment === m} onChange={() => touch(setPayment)(m)} />
                {PAYMENT_LABEL[m]}
              </label>
            ))}
            <span className="field__hint">Sàn không phải một bên của hợp đồng và không bảo lãnh thanh toán.</span>
          </fieldset>
          <fieldset className="ac-fs">
            <legend className="lb">Công khai tin trên sàn</legend>
            <label className="cc-check">
              <input type="checkbox" checked={publish} onChange={() => touch(setPublish)(!publish)} />
              Đăng tin rao bán sau khi hồ sơ được kiểm tra điều kiện
            </label>
            <label className="cc-check">
              <input type="checkbox" checked={publishPrice} onChange={() => touch(setPublishPrice)(!publishPrice)} />
              Cho phép công bố giá giao dịch (ẩn danh) vào dữ liệu giá thị trường
            </label>
            <label className="cc-check">
              <input type="checkbox" checked={showPhone} disabled={!publish} onChange={() => touch(setShowPhone)(!showPhone)} />
              Hiện số điện thoại trên tin
            </label>
          </fieldset>
        </>
      ) : null}
      {save.isError ? (
        <p className="field__error" role="alert">
          {errorMessage(save.error)}
        </p>
      ) : null}
      {precheck.isPending ? <p className="cc-sub" role="status">Đang kiểm tra sơ bộ điều kiện…</p> : null}
      {precheck.isError ? (
        <p className="field__error" role="alert">
          Chưa kiểm tra sơ bộ được: {errorMessage(precheck.error)}
        </p>
      ) : null}
      {precheck.data?.data ? <Precheck summary={precheck.data.data} /> : null}
      <div className="sb-actions">
        <Button type="submit" variant={precheck.isSuccess ? "secondary" : "primary"} disabled={save.isPending}>
          {save.isPending ? "Đang lưu…" : "Lưu và kiểm tra điều kiện"}
        </Button>
        {precheck.isSuccess ? (
          <Button type="button" onClick={onNext} disabled={gate.blocked || dirty}>
            Tiếp tục
          </Button>
        ) : null}
      </div>
    </form>
  );
}
