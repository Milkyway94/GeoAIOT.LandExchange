import { AlertCircle, Check } from "lucide-react";
import type { components } from "@/api/generated/transaction-service";
import { Badge, ButtonLink } from "@/design";
import { CASE_TYPE_LABEL } from "@/features/cases/caseListView";
import { formatArea, formatDate, formatDateTime, formatPriceShort, formatVnd } from "@/lib/format";
import { documentTypeName, useDocumentTypes } from "../shared/documents";
import { TIMELINE_TITLE, documentRowView, visibleTimeline } from "./caseDetailView";

type CitizenCaseDetail = components["schemas"]["CitizenCaseDetail"];
type CaseParty = components["schemas"]["CaseParty"];

const COUNTERPART_ROLE: Partial<Record<NonNullable<CaseParty["role"]>, string>> = {
  transferee: "Bên nhận chuyển nhượng",
  donee: "Bên nhận tặng cho",
  mortgagee: "Bên nhận thế chấp",
  lessee: "Bên thuê",
  heir: "Người nhận thừa kế",
};

function Field({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div>
      <dt className="lb">{label}</dt>
      <dd className="vl">{children}</dd>
    </div>
  );
}

export function CaseInfo({ c }: { c: CitizenCaseDetail }) {
  const p = c.parcel;
  const counterpart = (c.parties ?? []).find((x) => x.role && COUNTERPART_ROLE[x.role]);
  const pa = c.price_assessment;
  return (
    <section className="cd cc-block" aria-labelledby="cc-info">
      <h2 id="cc-info" className="cc-h2">
        Thông tin giao dịch
      </h2>
      <dl className="cc-grid3">
        <Field label="Thửa đất">
          <span className="mono">{c.parcel_code ?? "—"}</span>
        </Field>
        <Field label="Số tờ bản đồ">{p?.map_sheet_no ?? "—"}</Field>
        <Field label="Diện tích">
          <span className="tn">{formatArea(p?.area_m2)}</span>
        </Field>
        <Field label="Địa chỉ">{p?.address_text ?? c.address_display ?? "—"}</Field>
        <Field label="Loại đất">{p?.land_type?.name ?? p?.land_type?.code ?? "—"}</Field>
        <Field label="Số GCN">
          <span className="mono">{p?.certificate?.certificate_no ?? "—"}</span>
        </Field>
        <Field label="Hình thức">{c.case_type ? CASE_TYPE_LABEL[c.case_type] : "—"}</Field>
        <Field label="Giá thoả thuận">
          <strong className="tn">{c.declared_price_vnd ? `${formatPriceShort(c.declared_price_vnd)} đồng` : "—"}</strong>
        </Field>
        <Field label={counterpart?.role ? (COUNTERPART_ROLE[counterpart.role] ?? "Bên còn lại") : "Bên còn lại"}>
          {counterpart?.full_name ?? "Chưa xác định"}
        </Field>
      </dl>
      {pa?.price_message ? (
        <p className={pa.price_assessment === "below_table" ? "cc-note cc-note--warn" : "cc-note cc-note--ok"}>{pa.price_message}</p>
      ) : null}
    </section>
  );
}

export function CaseFees({ c }: { c: CitizenCaseDetail }) {
  const f = c.fees;
  const items = f?.items ?? [];
  return (
    <section className="cd cc-block" aria-labelledby="cc-fees">
      <div className="cc-block__head">
        <h2 id="cc-fees" className="cc-h2">
          Các khoản bạn sẽ phải nộp
        </h2>
        {f?.tax_notice ? <Badge tone="i">Đã có thông báo thuế</Badge> : <Badge tone="i">Chưa đến hạn</Badge>}
      </div>
      {f?.notice ? <p className="cc-sub">{f.notice}</p> : null}
      {items.length === 0 ? (
        <p className="cc-sub">Chưa có khoản phải nộp nào được xác định cho hồ sơ này.</p>
      ) : (
        <table className="table cc-fees">
          <caption className="sr-only">Các khoản phải nộp</caption>
          <thead>
            <tr>
              <th scope="col">Khoản</th>
              <th scope="col" className="num">
                Số tiền (đồng)
              </th>
            </tr>
          </thead>
          <tbody>
            {items.map((i) => (
              <tr key={i.id ?? i.name}>
                <td>
                  {i.name}
                  {i.rate_desc ? <span className="cc-muted"> ({i.rate_desc})</span> : null}
                </td>
                <td className="num tn">
                  {i.status === "paid" ? <Badge tone="ok">{`Đã nộp ${formatDate(i.paid_at)}`}</Badge> : formatVnd(i.amount_vnd)}
                </td>
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <th scope="row">Phần bạn phải nộp</th>
              <td className="num tn cc-total">{formatVnd((f?.totals?.my_payable_vnd ?? 0) - (f?.totals?.my_paid_vnd ?? 0))} đ</td>
            </tr>
          </tfoot>
        </table>
      )}
      <p className="cc-sub">
        Khi đến hạn, hệ thống thông báo cho bạn. Số thuế chính thức do cơ quan thuế xác định; sàn không tự tính lại.
      </p>
      {f?.tax_notice && c.case_code ? (
        <ButtonLink size="sm" href={`/ho-so/${encodeURIComponent(c.case_code)}/thanh-toan`}>
          Nộp nghĩa vụ tài chính
        </ButtonLink>
      ) : null}
    </section>
  );
}

export function CaseDocuments({ c }: { c: CitizenCaseDetail }) {
  const docs = c.documents ?? [];
  // G-DOC-LABEL (V2 lần 5): transaction-service có thể chỉ trả mã loại giấy tờ; tên tiếng Việt tra từ GET /document-types.
  const types = useDocumentTypes(c.case_type ?? undefined);
  return (
    <section className="cd cc-block" aria-labelledby="cc-docs">
      <h2 id="cc-docs" className="cc-h2">
        Hồ sơ bạn đã nộp <span className="cc-muted tn">({docs.length})</span>
      </h2>
      {docs.length === 0 ? (
        <p className="cc-sub">Chưa có giấy tờ nào được tải lên.</p>
      ) : (
        <ul className="cc-doclist">
          {docs.map((d) => {
            const v = documentRowView(d.review_status);
            return (
              <li key={d.id} className={v.needsResubmit ? "cc-doc cc-doc--err" : "cc-doc"}>
                <span className="cc-doc__icon" aria-hidden="true">
                  {v.needsResubmit ? <AlertCircle size={15} /> : <Check size={15} />}
                </span>
                <span className="cc-doc__name">
                  {documentLabel(d.document_type, types.data)}
                  {d.review_note ? <span className="cc-doc__note">{d.review_note}</span> : null}
                </span>
                <Badge tone={v.tone}>{v.label}</Badge>
              </li>
            );
          })}
          <li className="cc-doc">
            <span className="cc-doc__icon" aria-hidden="true">
              <Check size={15} />
            </span>
            <span className="cc-doc__name">
              Giấy tờ nhân thân các bên <span className="cc-muted">— lấy tự động từ VNeID, bạn không phải nộp</span>
            </span>
          </li>
        </ul>
      )}
    </section>
  );
}

/** Tên loại giấy tờ: tên trong bản ghi, rồi tên trong danh mục; không có thì nhãn chung, không hiện mã thô. */
export function documentLabel(
  t: { code?: string | null; name?: string | null } | null | undefined,
  catalog: Parameters<typeof documentTypeName>[1],
): string {
  if (t?.name) return t.name;
  if (!t?.code) return "Giấy tờ";
  const name = documentTypeName(t.code, catalog);
  return name === t.code ? "Giấy tờ khác" : name;
}

export function CaseTimeline({ c }: { c: CitizenCaseDetail }) {
  const entries = visibleTimeline(c.timeline ?? []);
  return (
    <section className="cd cc-block" aria-labelledby="cc-tl">
      <h2 id="cc-tl" className="cc-h2">
        Diễn biến xử lý
      </h2>
      {entries.length === 0 ? (
        <p className="cc-sub">Chưa có diễn biến nào ngoài bước lập hồ sơ.</p>
      ) : (
        <ol className="cc-tl">
          {entries.map((e) => (
            <li key={e.id} className={`cc-tl__item cc-tl__item--${e.to_state ?? "x"}`}>
              <p className="cc-tl__title">
                <strong>{e.to_state ? TIMELINE_TITLE[e.to_state] : e.action_code}</strong>{" "}
                <span className="cc-muted tn">{formatDateTime(e.occurred_at)}</span>
              </p>
              {e.reject_reason ? (
                <p className="cc-tl__text">
                  Lý do: {e.reject_reason.name}. Căn cứ: {e.reject_reason.legal_basis}.
                </p>
              ) : e.reason_text ? (
                <p className="cc-tl__text">{e.reason_text}</p>
              ) : null}
              <p className="cc-tl__actor">{e.actor_label}</p>
            </li>
          ))}
        </ol>
      )}
    </section>
  );
}
