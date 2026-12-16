"use client";

import Link from "next/link";
import { useState } from "react";
import { errorMessage } from "@/api/errors";
import { Badge, ButtonLink } from "@/design";
import { CitizenBlock } from "../shared/CitizenBlock";
import { formatDate, formatVnd } from "@/lib/format";
import { localityText } from "@/lib/locality";
import {
  ESCROW_STATUS_VIEW,
  FEE_STATUS_VIEW,
  FEE_TYPE_SHORT,
  otherPartyItems,
  otherPartyTitle,
  receiptFeeLabel,
  type EscrowDeposit,
  type FeeItem,
} from "./paymentView";
import { receiptDownloadUrl, useCaseEscrow, useReceipts } from "./queries";

/** "Tóm tắt đơn nộp": các khoản đang chọn và tổng cộng. */
export function OrderSummary({ items, selected, total }: { items: readonly FeeItem[]; selected: readonly string[]; total: number }) {
  const picked = items.filter((i) => i.id && selected.includes(i.id));
  return (
    <section className="cd py-side" aria-labelledby="py-sum">
      <h2 id="py-sum" className="cc-h3">
        Tóm tắt đơn nộp
      </h2>
      {picked.length === 0 ? (
        <p className="cc-sub">Chưa chọn khoản nào.</p>
      ) : (
        <table className="py-sumtable">
          <caption className="sr-only">Tóm tắt đơn nộp</caption>
          <tbody>
            {picked.map((i) => (
              <tr key={i.id}>
                <th scope="row">{i.fee_type ? FEE_TYPE_SHORT[i.fee_type] : (i.name ?? "Khoản nộp")}</th>
                <td className="tn num">{formatVnd(i.amount_vnd)}</td>
              </tr>
            ))}
            <tr className="py-sumtable__total">
              <th scope="row">Tổng cộng</th>
              <td className="tn num">{formatVnd(total)}</td>
            </tr>
          </tbody>
        </table>
      )}
    </section>
  );
}

export function NextSteps() {
  return (
    <section className="cd py-side" aria-labelledby="py-next">
      <h2 id="py-next" className="cc-h3">
        Sau khi nộp xong
      </h2>
      <ol className="py-steps">
        <li>Biên lai điện tử được phát hành khi khoản nộp được xác nhận và gửi vào tài khoản của bạn.</li>
        <li>Hồ sơ tự động chuyển sang bước đăng bộ, sang tên Giấy chứng nhận.</li>
        <li>Bên nhận chuyển nhượng được cấp Giấy chứng nhận mới. Bạn nhận thông báo khi hoàn tất.</li>
      </ol>
      <p className="py-side__note">
        Lưu ý: bên nhận cũng phải nộp lệ phí trước bạ. Hồ sơ chỉ chuyển bước khi <strong>cả hai bên</strong> hoàn thành.
      </p>
    </section>
  );
}

/** "Tình trạng bên nhận": khoản của bên kia, chỉ để xem. Không xác định được bạn là bên nào thì không hiện. */
export function OtherParty({ items }: { items: readonly FeeItem[] }) {
  const others = otherPartyItems(items);
  if (others.length === 0) return null;
  const name = others[0]?.payer_name;
  return (
    <section className="cd py-side" aria-labelledby="py-other">
      <h2 id="py-other" className="lb">
        {otherPartyTitle(others)}
      </h2>
      {name ? <p className="py-other__name">{name}</p> : null}
      <ul className="py-other">
        {others.map((i) => {
          const st = i.status ? FEE_STATUS_VIEW[i.status] : null;
          return (
            <li key={i.id ?? i.name}>
              <span>{i.name}</span>
              {st ? <Badge tone={st.tone}>{st.label}</Badge> : null}
            </li>
          );
        })}
      </ul>
    </section>
  );
}

function EscrowBody({ e }: { e: EscrowDeposit }) {
  const st = e.status ? ESCROW_STATUS_VIEW[e.status] : null;
  return (
    <>
      <p className="py-escrow__row">
        <span className="tn py-escrow__amount">{formatVnd(e.amount_vnd)} đ</span>
        {st ? <Badge tone={st.tone}>{st.label}</Badge> : null}
      </p>
      <dl className="py-kv py-kv--stack">
        <div>
          <dt className="lb">Bên đặt cọc</dt>
          <dd>{e.depositor_name ?? "—"}</dd>
        </div>
        <div>
          <dt className="lb">Ngày nộp</dt>
          <dd className="tn">{formatDate(e.deposited_at)}</dd>
        </div>
        <div>
          <dt className="lb">Kho bạc giữ đến</dt>
          <dd className="tn">{formatDate(e.hold_until)}</dd>
        </div>
        <div>
          <dt className="lb">Tài khoản tạm giữ</dt>
          <dd className="mono tn">{e.treasury_account_masked ?? "—"}</dd>
        </div>
      </dl>
      {e.status === "disputed" ? (
        <p className="py-side__note">
          Sàn không phán quyết tranh chấp về tiền cọc. Tiền giữ nguyên tại Kho bạc Nhà nước cho đến khi hai bên thoả thuận hoặc có phán
          quyết của toà.
        </p>
      ) : null}
    </>
  );
}

/** Tiền đặt cọc (docs/07 C-11, escrow.read của chính mình). Hồ sơ chưa có khoản cọc thì không hiện khối. */
export function EscrowStatusBlock({ caseId }: { caseId: string }) {
  const q = useCaseEscrow(caseId);
  if (q.isSuccess && q.data === null) return null;
  return (
    <section className="cd py-side" aria-labelledby="py-escrow">
      <h2 id="py-escrow" className="cc-h3">
        Tiền đặt cọc
      </h2>
      <CitizenBlock query={q} blockName="Tiền đặt cọc" forbiddenWhat="xem tiền đặt cọc của hồ sơ này">
        {(e) => (e ? <EscrowBody e={e} /> : null)}
      </CitizenBlock>
      <p className="py-side__note">
        Tiền đặt cọc nằm tại tài khoản tạm giữ của Kho bạc Nhà nước. Sàn không giữ tiền, không có quyền rút và không bảo lãnh giao dịch.
      </p>
    </section>
  );
}

function SupportHotline() {
  const { hotline } = localityText();
  if (!hotline) return null;
  return (
    <p className="cc-sub">
      Tổng đài: <span className="tn">{hotline}</span>
    </p>
  );
}

export function AmountHelp({ caseCode }: { caseCode: string }) {
  return (
    <section className="cd py-side" aria-labelledby="py-help">
      <h2 id="py-help" className="cc-h3">
        Thắc mắc về số tiền?
      </h2>
      <p className="cc-sub">
        Số tiền do cơ quan thuế xác định. Nếu bạn cho rằng có sai sót, có thể gửi kiến nghị trước khi nộp; thời hạn trả lời 15 ngày.
      </p>
      {/* Tổng đài là cấu hình lúc chạy SUPPORT_HOTLINE (task T4.27); chưa đặt thì không hiển thị. CẦN CHỐT: CC-111. */}
      <SupportHotline />
      <ButtonLink variant="secondary" size="sm" href={`/phan-anh?ho_so=${encodeURIComponent(caseCode)}`}>
        Gửi kiến nghị về số tiền
      </ButtonLink>
    </section>
  );
}

function DownloadReceipt({ id, hasDocument }: { id: string; hasDocument: boolean | undefined }) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  if (hasDocument === false) return <span className="cc-muted">Chưa có tệp</span>;
  async function go(): Promise<void> {
    setBusy(true);
    setError(null);
    try {
      const url = await receiptDownloadUrl(id);
      window.open(url, "_blank", "noopener,noreferrer");
    } catch (e) {
      setError(errorMessage(e));
    } finally {
      setBusy(false);
    }
  }
  return (
    <>
      <button type="button" className="cc-link" onClick={() => void go()} disabled={busy}>
        {busy ? "Đang tải…" : "Tải PDF"}
      </button>
      {error ? (
        <span className="field__error" role="alert">
          {error}
        </span>
      ) : null}
    </>
  );
}

/** "Biên lai điện tử" (GET /me/receipts): mọi biên lai của công dân, ghi mã hồ sơ khi khác hồ sơ đang xem. */
export function Receipts({ caseCode }: { caseCode: string }) {
  const q = useReceipts();
  return (
    <section className="cd cc-block" aria-labelledby="py-receipts">
      <div className="cc-block__head">
        <h2 id="py-receipts" className="cc-h2">
          Biên lai điện tử
        </h2>
        <Link href="/ho-so" className="cc-link">
          Xem tất cả hồ sơ
        </Link>
      </div>
      <CitizenBlock
        query={q}
        blockName="Biên lai điện tử"
        forbiddenWhat="xem biên lai"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{ title: "Chưa có biên lai", reason: "Biên lai điện tử xuất hiện ở đây sau khi khoản nộp được xác nhận." }}
      >
        {(d) => (
          <div className="table-wrap">
            <table className="table">
              <caption className="sr-only">Biên lai điện tử</caption>
              <thead>
                <tr>
                  <th scope="col">Số biên lai</th>
                  <th scope="col">Khoản nộp</th>
                  <th scope="col">Ngày nộp</th>
                  <th scope="col" className="num">
                    Số tiền (đồng)
                  </th>
                  <th scope="col">
                    <span className="sr-only">Tải</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {(d.data ?? []).map((r) => (
                  <tr key={r.id}>
                    <td className="mono tn">{r.receipt_no}</td>
                    <td>
                      {receiptFeeLabel(r)}
                      {r.case_code && r.case_code !== caseCode ? <span className="cc-muted"> — hồ sơ {r.case_code}</span> : null}
                    </td>
                    <td className="tn">{formatDate(r.settled_at)}</td>
                    <td className="tn num">{formatVnd(r.amount_vnd)}</td>
                    <td>
                      <DownloadReceipt id={r.id} hasDocument={r.has_document} />
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </CitizenBlock>
      <p className="cc-sub">
        Biên lai điện tử có giá trị như biên lai giấy, dùng được để quyết toán thuế. Bản điện tử được lưu vĩnh viễn trong tài khoản của bạn.
      </p>
    </section>
  );
}
