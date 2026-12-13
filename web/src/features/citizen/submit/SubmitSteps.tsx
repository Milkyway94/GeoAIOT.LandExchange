"use client";

import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { Check, FileUp, PenLine } from "lucide-react";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Button, ButtonLink, ErrorState, LoadingState } from "@/design";
import { formatArea, formatPriceShort, formatVnd } from "@/lib/format";
import { CitizenBlock } from "../shared/CitizenBlock";
import { ALLOWED_MIME, uploadDocument, useDocumentTypes, validateFile } from "../shared/documents";
import { SUBMIT_CASE_TYPE_LABEL, documentRows, missingRequired, type SubmitCaseType } from "./submitView";

type Detail = components["schemas"]["CitizenCaseDetail"];

interface StepProps {
  detail: Detail;
  caseType: SubmitCaseType;
  onBack: () => void;
  onNext: () => void;
}

/** Bước 3: tải giấy tờ theo danh mục thành phần hồ sơ; lỗi định dạng, dung lượng báo ngay tại dòng. */
export function SubmitDocuments({ detail, caseType, onBack, onNext }: StepProps) {
  const client = useQueryClient();
  const caseId = detail.id ?? "";
  const [rowError, setRowError] = useState<Record<string, string>>({});
  const typesQ = useDocumentTypes(caseType);
  const rows = documentRows(caseType, detail.documents ?? [], typesQ.data ?? []);
  const missing = missingRequired(rows);
  const upload = useMutation({
    mutationFn: ({ code, file }: { code: string; file: File }) => uploadDocument(caseId, code, file),
    onSuccess: (_d, v) => {
      setRowError((e) => ({ ...e, [v.code]: "" }));
      void client.invalidateQueries({ queryKey: ["case", caseId] });
    },
    onError: (err, v) => setRowError((e) => ({ ...e, [v.code]: errorMessage(err) })),
  });
  function onPick(code: string, file: File | undefined) {
    if (!file) return;
    const problem = validateFile(file, rows.find((r) => r.code === code)?.type);
    if (problem) {
      setRowError((e) => ({ ...e, [code]: problem }));
      return;
    }
    upload.mutate({ code, file });
  }
  return (
    <section className="cd sb-sec" aria-labelledby="sb-docs">
      <h2 id="sb-docs" className="cc-h3">
        Giấy tờ
      </h2>
      <p className="cc-sub">
        Định dạng và dung lượng tối đa theo từng loại giấy tờ. Giấy tờ nhân thân các bên lấy tự động từ VNeID, không cần tải
        lên.
      </p>
      {typesQ.isPending ? <LoadingState label="Đang tải danh mục giấy tờ" lines={3} /> : null}
      {typesQ.isError ? (
        <ErrorState blockName="Danh mục giấy tờ" message={errorMessage(typesQ.error)} onRetry={() => void typesQ.refetch()} />
      ) : null}
      <ul className="sb-docs">
        {rows.map((r) => (
          <li key={r.code} className="sb-doc">
            <div className="sb-doc__name">
              <span>
                {r.name}
                {r.required ? <span className="field__req"> (bắt buộc)</span> : null}
                <span className="cc-muted"> · tối đa {r.type.max_file_size_mb} MB</span>
              </span>
              {r.uploaded ? (
                <span className="sb-doc__ok">
                  <Check size={13} aria-hidden="true" /> {r.uploaded.file_name}
                </span>
              ) : null}
              {rowError[r.code] ? (
                <span className="field__error" role="alert">
                  {rowError[r.code]}
                </span>
              ) : null}
            </div>
            <input
              id={`sb-file-${r.code}`}
              type="file"
              className="sr-only"
              accept={(r.type.allowed_mime_types.length ? r.type.allowed_mime_types : ALLOWED_MIME).join(",")}
              onChange={(e) => onPick(r.code, e.target.files?.[0])}
            />
            <label htmlFor={`sb-file-${r.code}`} className="btn btn--secondary btn--sm">
              <FileUp size={14} aria-hidden="true" /> {r.uploaded ? "Thay tệp" : "Tải lên"}
            </label>
          </li>
        ))}
        <li className="sb-doc sb-doc--auto">
          <span>Giấy tờ nhân thân các bên</span>
          <span className="sb-doc__ok">
            <Check size={13} aria-hidden="true" /> Lấy tự động từ VNeID
          </span>
        </li>
      </ul>
      {upload.isPending ? <p className="cc-sub" role="status">Đang tải tệp lên…</p> : null}
      {missing.length > 0 ? (
        <p className="cc-sub">Còn thiếu {missing.length} giấy tờ bắt buộc.</p>
      ) : null}
      <div className="sb-actions">
        <Button variant="secondary" onClick={onBack}>
          Quay lại
        </Button>
        <Button onClick={onNext} disabled={missing.length > 0 || !typesQ.isSuccess}>
          Tiếp tục
        </Button>
      </div>
    </section>
  );
}

function FeeTable({ fees }: { fees: components["schemas"]["CaseFees"] }) {
  return (
    <div className="table-wrap">
      <table className="table">
        <caption className="sr-only">Phí và thuế tạm tính</caption>
        <thead>
          <tr>
            <th scope="col">Khoản</th>
            <th scope="col">Bên nộp</th>
            <th scope="col" className="tr">
              Số tiền
            </th>
          </tr>
        </thead>
        <tbody>
          {(fees.items ?? []).map((i) => (
            <tr key={i.id ?? i.name}>
              <td>
                {i.name}
                {i.rate_desc ? <span className="cc-muted"> · {i.rate_desc}</span> : null}
              </td>
              <td>{i.payer_name ?? (i.payer_role === "transferor" ? "Bên chuyển" : "Bên nhận")}</td>
              <td className="tr tn">{formatVnd(i.amount_vnd)}</td>
            </tr>
          ))}
        </tbody>
        <tfoot>
          <tr>
            <th scope="row" colSpan={2}>
              Phần bạn phải nộp
            </th>
            <td className="tr tn">
              <strong>{formatVnd(fees.totals?.my_payable_vnd)}</strong>
            </td>
          </tr>
        </tfoot>
      </table>
    </div>
  );
}

/** Phí và thuế tạm tính (GET /cases/{id}/fee-estimate). Dùng ở bước 4 và cột phải. */
export function FeeEstimate({ caseId, compact }: { caseId: string; compact?: boolean }) {
  const q = useQuery({
    queryKey: ["fee-estimate", caseId],
    queryFn: () => unwrap(api.transaction.GET("/cases/{id}/fee-estimate", { params: { path: { id: caseId } } })),
  });
  return (
    <CitizenBlock
      query={q}
      blockName="Phí và thuế tạm tính"
      forbiddenWhat="xem phí của hồ sơ"
      isEmpty={(d) => (d.data?.items ?? []).length === 0}
      empty={{ title: "Chưa tính được phí", reason: "Phí và thuế tính sau khi khai giá và hình thức giao dịch." }}
    >
      {(d) =>
        d.data ? (
          compact ? (
            <dl className="sb-fees">
              {(d.data.items ?? []).map((i) => (
                <div key={i.id ?? i.name}>
                  <dt>{i.name}</dt>
                  <dd className="tn">{formatVnd(i.amount_vnd)}</dd>
                </div>
              ))}
              <div className="sb-fees__total">
                <dt>Phần bạn phải nộp</dt>
                <dd className="tn">{formatVnd(d.data.totals?.my_payable_vnd)}</dd>
              </div>
            </dl>
          ) : (
            <>
              <FeeTable fees={d.data} />
              {d.data.notice ? <p className="cc-sub">{d.data.notice}</p> : null}
            </>
          )
        ) : null
      }
    </CitizenBlock>
  );
}

/** Bước 4: xem lại thông tin đã khai và phí tạm tính. */
export function SubmitReview({ detail, caseType, onBack, onNext }: StepProps) {
  const typesQ = useDocumentTypes(caseType);
  const rows = documentRows(caseType, detail.documents ?? [], typesQ.data ?? []);
  return (
    <section className="cd sb-sec" aria-labelledby="sb-review">
      <h2 id="sb-review" className="cc-h3">
        Kiểm tra và phí
      </h2>
      <dl className="sb-review">
        <div>
          <dt className="lb">Mã hồ sơ</dt>
          <dd className="vl mono">{detail.case_code}</dd>
        </div>
        <div>
          <dt className="lb">Hình thức</dt>
          <dd className="vl">{SUBMIT_CASE_TYPE_LABEL[caseType]}</dd>
        </div>
        <div>
          <dt className="lb">Thửa đất</dt>
          <dd className="vl">
            <span className="mono">{detail.parcel_code}</span> · {formatArea(detail.parcel?.area_m2)}
          </dd>
        </div>
        <div>
          <dt className="lb">Địa chỉ</dt>
          <dd className="vl">{detail.address_display ?? "—"}</dd>
        </div>
        {caseType === "transfer" ? (
          <div>
            <dt className="lb">Giá khai</dt>
            <dd className="vl tn">{formatPriceShort(detail.declared_price_vnd)}</dd>
          </div>
        ) : null}
        <div>
          <dt className="lb">Giấy tờ đã tải</dt>
          <dd className="vl">
            {rows.filter((r) => r.uploaded).length}/{rows.length}
          </dd>
        </div>
      </dl>
      <h3 className="cc-h4">Phí và thuế tạm tính</h3>
      <FeeEstimate caseId={detail.id ?? ""} />
      <div className="sb-actions">
        <Button variant="secondary" onClick={onBack}>
          Quay lại
        </Button>
        <Button onClick={onNext}>Tiếp tục</Button>
      </div>
    </section>
  );
}

/**
 * Bước 5: ký số và gửi. Hợp đồng có POST /cases/{id}/submit nhưng chưa có endpoint để công dân tạo chữ ký số
 * (signature_id, certificate_serial). Không dựng nút gửi giả; hồ sơ nháp được giữ nguyên.
 */
export function SubmitSign({ detail, onBack }: Omit<StepProps, "onNext" | "caseType">) {
  return (
    <section className="cd sb-sec" aria-labelledby="sb-sign">
      <h2 id="sb-sign" className="cc-h3">
        Ký số và gửi
      </h2>
      <div className="cd cd--alert-warn sb-note" role="status">
        <p>
          <PenLine size={15} aria-hidden="true" /> <strong>Chức năng ký số hồ sơ trên sàn chưa mở.</strong>
        </p>
        <p>
          Hồ sơ nháp <span className="mono">{detail.case_code}</span> đã được lưu với thông tin và giấy tờ bạn khai. Khi chức
          năng ký số bằng chữ ký số cá nhân mở, bạn mở lại hồ sơ này để ký và gửi; không cần khai lại.
        </p>
      </div>
      <div className="sb-actions">
        <Button variant="secondary" onClick={onBack}>
          Quay lại
        </Button>
        <ButtonLink href={`/ho-so/${encodeURIComponent(detail.case_code ?? "")}`}>Xem hồ sơ nháp</ButtonLink>
      </div>
    </section>
  );
}
