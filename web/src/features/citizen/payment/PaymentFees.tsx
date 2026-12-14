"use client";

import { AlertCircle, Check, FileText } from "lucide-react";
import { Badge } from "@/design";
import { CASE_TYPE_LABEL } from "@/features/cases/caseListView";
import { formatArea, formatDate, formatPriceShort, formatVnd } from "@/lib/format";
import type { components } from "@/api/generated/transaction-service";
import {
  FEE_STATUS_VIEW,
  canPay,
  dueText,
  feeSubline,
  isMine,
  isSelectable,
  selectedTotal,
  type CaseFees,
  type FeeItem,
  type FeePayerRole,
} from "./paymentView";

type CaseDetail = components["schemas"]["CitizenCaseDetail"];

const fmtDate = (iso: string) => formatDate(iso);

/** Dải hạn nộp (Payment.dc.html, DEADLINE BANNER). Chưa có thông báo thuế thì nói rõ là tạm tính. */
export function DeadlineBanner({ fees, now }: { fees: CaseFees; now: Date }) {
  if (!canPay(fees)) {
    return (
      <div className="cd cc-alert py-banner" role="status">
        <p className="cc-alert__title">Chưa đến hạn, số tiền đang là tạm tính</p>
        <p className="cc-alert__text">
          Cơ quan thuế chưa gửi thông báo nghĩa vụ tài chính cho hồ sơ này. Khi có thông báo, hệ thống báo cho bạn và mở chức năng nộp
          tiền. Số tiền chính thức do cơ quan thuế xác định; sàn không tự tính lại.
        </p>
      </div>
    );
  }
  const due = dueText(fees.due_at, now, fmtDate);
  return (
    <div className={due?.overdue ? "cd cc-alert cc-alert--err py-banner" : "cd cc-alert cc-alert--warn py-banner"} role="status">
      <span className="py-banner__icon" aria-hidden="true">
        <AlertCircle size={18} />
      </span>
      <div>
        <p className="cc-alert__title">{due?.title ?? "Đã có thông báo nghĩa vụ tài chính"}</p>
        <p className="cc-alert__text">
          Cơ quan chỉ cấp Giấy chứng nhận mới sau khi hai bên hoàn thành nghĩa vụ tài chính. Quá hạn sẽ bị tính tiền chậm nộp theo quy
          định về quản lý thuế.
        </p>
      </div>
    </div>
  );
}

export function CaseRecap({ c }: { c: CaseDetail }) {
  const p = c.parcel;
  const parts = [
    c.case_type ? CASE_TYPE_LABEL[c.case_type] : null,
    `Thửa ${c.parcel_code ?? "—"}${c.address_display ? `, ${c.address_display}` : ""}`,
    p?.area_m2 ? formatArea(p.area_m2) : null,
    c.declared_price_vnd ? `Giá ${formatPriceShort(c.declared_price_vnd)}` : null,
  ].filter(Boolean);
  return (
    <section className="cd py-recap" aria-label="Hồ sơ đang nộp">
      <span className="py-recap__icon" aria-hidden="true">
        <FileText size={18} />
      </span>
      <div>
        <p className="py-recap__row">
          <span className="mono py-recap__code">{c.case_code}</span>
          {c.step_no ? <Badge tone="i">{`Bước ${c.step_no}${c.step_label ? ` · ${c.step_label}` : ""}`}</Badge> : null}
        </p>
        <p className="cc-sub">{parts.join(" · ")}</p>
      </div>
    </section>
  );
}

function PayerBadge({ item, role }: { item: FeeItem; role: FeePayerRole | null }) {
  const mine = isMine(item, role);
  if (mine === true) return <Badge tone="i">Bạn</Badge>;
  return <Badge tone="m">{item.payer_name || (item.payer_role === "transferee" ? "Bên nhận" : "Bên chuyển")}</Badge>;
}

function RowMark({ item, role, checked, onToggle }: { item: FeeItem; role: FeePayerRole | null; checked: boolean; onToggle: () => void }) {
  if (item.status === "paid") {
    return (
      <span className="py-mark py-mark--ok" aria-label="Đã nộp">
        <Check size={15} />
      </span>
    );
  }
  if (!isSelectable(item, role)) return <span className="py-mark" aria-hidden="true" />;
  return (
    <input
      type="checkbox"
      className="py-check"
      checked={checked}
      onChange={onToggle}
      aria-label={`Chọn nộp ${item.name ?? "khoản này"}`}
    />
  );
}

interface FeeTableProps {
  fees: CaseFees;
  role: FeePayerRole | null;
  selected: readonly string[];
  onToggle: (id: string) => void;
}

/** Bảng "Các khoản phải nộp": chọn khoản của bạn còn chưa nộp; khoản của bên kia chỉ để xem. */
export function FeeTable({ fees, role, selected, onToggle }: FeeTableProps) {
  const items = fees.items ?? [];
  const notice = fees.tax_notice;
  const total = selectedTotal(items, selected);
  return (
    <section className="cd cc-block" aria-labelledby="py-fees">
      <div className="py-head">
        <h2 id="py-fees" className="cc-h2">
          Các khoản phải nộp
        </h2>
        <p className="cc-sub">
          {notice
            ? `Thông báo nghĩa vụ tài chính ${notice.determined_by === "tax_office" ? "do cơ quan thuế xác định" : "được xác định"} ngày ${formatDate(notice.determined_at)}${notice.tax_notice_no ? ` · số ${notice.tax_notice_no}` : ""}`
            : "Chưa đến hạn, tạm tính — chưa có thông báo nghĩa vụ tài chính của cơ quan thuế"}
        </p>
      </div>
      {items.length === 0 ? (
        <p className="cc-sub">Chưa có khoản phải nộp nào được xác định cho hồ sơ này.</p>
      ) : (
        <div className="table-wrap">
          <table className="table py-table">
            <caption className="sr-only">Các khoản phải nộp</caption>
            <thead>
              <tr>
                <th scope="col" className="py-table__mark">
                  <span className="sr-only">Chọn</span>
                </th>
                <th scope="col">Khoản nộp</th>
                <th scope="col">Người nộp</th>
                <th scope="col" className="num">
                  Số tiền (đồng)
                </th>
              </tr>
            </thead>
            <tbody>
              {items.map((i) => {
                const st = i.status ? FEE_STATUS_VIEW[i.status] : null;
                return (
                  <tr key={i.id ?? i.name} className={isMine(i, role) === false ? "py-row--other" : undefined}>
                    <td className="py-table__mark">
                      <RowMark item={i} role={role} checked={Boolean(i.id && selected.includes(i.id))} onToggle={() => i.id && onToggle(i.id)} />
                    </td>
                    <td>
                      <span className="py-item">{i.name ?? "—"}</span>
                      <span className="py-item__sub">
                        {feeSubline(i, fmtDate) || (isMine(i, role) === false ? "Bên kia nộp riêng, không tính vào đơn của bạn" : "")}
                      </span>
                      {st && i.status !== "unpaid" && i.status !== "paid" ? <Badge tone={st.tone}>{st.label}</Badge> : null}
                    </td>
                    <td>
                      <PayerBadge item={i} role={role} />
                    </td>
                    <td className="num tn">{formatVnd(i.amount_vnd)}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
      <div className="py-total">
        <div>
          <p className="py-total__label">Tổng tiền bạn nộp lần này</p>
          <p className="cc-muted">{selected.length} khoản đã chọn</p>
        </div>
        <p className="tn py-total__value">{formatVnd(total)} đ</p>
      </div>
      {fees.notice ? <p className="cc-sub">{fees.notice}</p> : null}
    </section>
  );
}
