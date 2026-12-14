"use client";

import { CreditCard } from "lucide-react";
import { useState } from "react";
import { ApiError, errorMessage } from "@/api/errors";
import { Badge, Button } from "@/design";
import { formatDateTime, formatVnd } from "@/lib/format";
import {
  ONLINE_CHANNELS,
  ORDER_STATUS_VIEW,
  PAYMENT_METHODS,
  PAYMENT_METHOD_LABEL,
  isGatewayFailure,
  type PaymentMethod,
  type PaymentOrder,
} from "./paymentView";
import { useCreatePaymentOrder, usePaymentOrder, useStartTransaction } from "./queries";

type Channel = (typeof ONLINE_CHANNELS)[number]["value"];

const METHOD_TEXT: Readonly<Record<PaymentMethod, string>> = {
  online_gateway:
    "Qua Cổng thanh toán Dịch vụ công quốc gia. Biên lai điện tử có sau khi khoản nộp được xác nhận, hồ sơ tự động chuyển bước.",
  bank_transfer: "Tự chuyển khoản tại ngân hàng. Hệ thống đối soát trong 1 đến 2 ngày làm việc.",
  counter: "Tại Trung tâm Phục vụ hành chính công phường, xã nơi bạn thường trú, hoặc điểm thu của Kho bạc. Mang theo mã hồ sơ.",
};

const SUBMIT_NOTE: Readonly<Record<PaymentMethod, string>> = {
  online_gateway: "Bạn sẽ được chuyển sang Cổng thanh toán Dịch vụ công quốc gia",
  bank_transfer: "Hệ thống tạo đơn nộp kèm nội dung chuyển khoản chuẩn",
  counter: "Hệ thống tạo đơn nộp để bạn mang mã đến quầy",
};

function OrderDetails({ order }: { order: PaymentOrder }) {
  const st = order.status ? ORDER_STATUS_VIEW[order.status] : null;
  return (
    <div className="py-order" role="status">
      <p className="py-order__head">
        Đơn nộp <span className="mono">{order.order_code ?? "—"}</span>
        {st ? <Badge tone={st.tone}>{st.label}</Badge> : null}
      </p>
      <dl className="py-kv">
        <div>
          <dt className="lb">Đơn vị thụ hưởng</dt>
          <dd>{order.beneficiary_name ?? "—"}</dd>
        </div>
        <div>
          <dt className="lb">Số tài khoản</dt>
          <dd className="mono tn">{order.beneficiary_account ?? "—"}</dd>
        </div>
        <div>
          <dt className="lb">Số tiền</dt>
          <dd className="tn">{formatVnd(order.total_amount_vnd)} đ</dd>
        </div>
        {order.transfer_memo ? (
          <div className="py-kv__wide">
            <dt className="lb">Nội dung chuyển khoản — ghi đúng để tự đối soát</dt>
            <dd className="mono tn py-memo">{order.transfer_memo}</dd>
          </div>
        ) : null}
        {order.expires_at ? (
          <div>
            <dt className="lb">Đơn hết hạn lúc</dt>
            <dd className="tn">{formatDateTime(order.expires_at)}</dd>
          </div>
        ) : null}
      </dl>
      {order.method === "bank_transfer" ? (
        <p className="cc-muted">Chuyển khoản sai nội dung thì việc đối soát sẽ chậm 1 đến 2 ngày làm việc vì cán bộ phải gán thủ công.</p>
      ) : null}
      {order.method === "counter" ? (
        <p className="cc-muted">
          {/* CẦN CHỐT: C-11-COUNTER-LIST — danh sách điểm nộp tại quầy chưa có endpoint công khai (docs/07 mục 2). */}
          Danh sách điểm nộp tại quầy chưa có trên sàn. Bạn mang mã đơn nộp đến Trung tâm Phục vụ hành chính công nơi thường trú.
        </p>
      ) : null}
    </div>
  );
}

interface PaymentMethodsProps {
  caseId: string;
  caseCode: string;
  selected: readonly string[];
  total: number;
  payable: boolean;
}

/** "Chọn cách nộp" (Payment.dc.html): ba cách, đều nộp vào tài khoản Kho bạc Nhà nước. */
export function PaymentMethods({ caseId, caseCode, selected, total, payable }: PaymentMethodsProps) {
  const [method, setMethod] = useState<PaymentMethod>("online_gateway");
  const [channel, setChannel] = useState<Channel | null>(null);
  const [orderKey, setOrderKey] = useState(() => crypto.randomUUID());
  const [txnKey] = useState(() => crypto.randomUUID());
  const [orderId, setOrderId] = useState<string | null>(null);
  const [gatewayDown, setGatewayDown] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const create = useCreatePaymentOrder();
  const start = useStartTransaction();
  const order = usePaymentOrder(orderId);
  const busy = create.isPending || start.isPending;
  const disabled = !payable || selected.length === 0 || busy;

  async function submit(): Promise<void> {
    setFormError(null);
    if (method === "online_gateway" && channel === null) {
      setFormError("Chọn một kênh thanh toán trực tuyến.");
      return;
    }
    let created: PaymentOrder | undefined;
    try {
      created = (await create.mutateAsync({ caseId, feeItemIds: selected, method, idempotencyKey: orderKey })).data;
    } catch (e) {
      setFormError(errorMessage(e));
      return;
    }
    if (!created?.id) return;
    setOrderId(created.id);
    setOrderKey(crypto.randomUUID());
    if (method !== "online_gateway" || channel === null) return;
    try {
      const txn = (
        await start.mutateAsync({
          orderId: created.id,
          channel,
          returnUrl: `${window.location.origin}/ho-so/${encodeURIComponent(caseCode)}/thanh-toan`,
          idempotencyKey: txnKey,
        })
      ).data;
      const url = txn?.gateway_redirect_url ?? created.gateway_redirect_url;
      if (url && /^https?:\/\//.test(url)) window.location.assign(url);
    } catch (e) {
      // Cổng thanh toán lỗi: giữ nguyên đơn nộp, hướng sang chuyển khoản hoặc nộp tại quầy (docs/07 C-11).
      if (e instanceof ApiError && !isGatewayFailure(e.status)) setFormError(errorMessage(e));
      else setGatewayDown(true);
    }
  }

  return (
    <section className="cd cc-block" aria-labelledby="py-method">
      <h2 id="py-method" className="cc-h2">
        Chọn cách nộp
      </h2>
      <p className="cc-sub">Mọi hình thức đều nộp trực tiếp vào tài khoản Kho bạc Nhà nước, sàn không giữ tiền.</p>
      {gatewayDown ? (
        <div className="cd cc-alert cc-alert--warn" role="alert">
          <p className="cc-alert__title">Cổng thanh toán đang không phản hồi</p>
          <p className="cc-alert__text">
            Đơn nộp của bạn vẫn được giữ. Bạn có thể chọn chuyển khoản theo mã hồ sơ hoặc nộp tại quầy; không cần tạo lại hồ sơ.
          </p>
        </div>
      ) : null}
      <fieldset className="py-methods" disabled={!payable}>
        <legend className="sr-only">Cách nộp</legend>
        {PAYMENT_METHODS.map((m) => (
          <label key={m} className={method === m ? "py-method on" : "py-method"}>
            <input type="radio" name="py-method" value={m} checked={method === m} onChange={() => setMethod(m)} />
            <span className="py-method__body">
              <span className="py-method__title">
                {PAYMENT_METHOD_LABEL[m]}
                {m === "online_gateway" ? <Badge tone="ok">Nhanh nhất</Badge> : null}
              </span>
              <span className="py-method__text">{METHOD_TEXT[m]}</span>
              {m === "online_gateway" && method === m ? (
                <span className="py-chips" role="radiogroup" aria-label="Kênh thanh toán">
                  {ONLINE_CHANNELS.map((c) => (
                    <button
                      key={c.value}
                      type="button"
                      role="radio"
                      aria-checked={channel === c.value}
                      className={channel === c.value ? "py-chip on" : "py-chip"}
                      onClick={() => setChannel(c.value)}
                    >
                      {c.label}
                    </button>
                  ))}
                </span>
              ) : null}
            </span>
          </label>
        ))}
      </fieldset>
      {formError ? (
        <p className="field__error" role="alert">
          {formError}
        </p>
      ) : null}
      <div className="py-submit">
        <Button onClick={() => void submit()} disabled={disabled} aria-describedby="py-submit-note">
          <CreditCard size={16} aria-hidden="true" />
          {busy ? "Đang tạo đơn nộp…" : `Nộp ${formatVnd(total)} đ`}
        </Button>
        <span id="py-submit-note" className="cc-muted">
          {payable ? SUBMIT_NOTE[method] : "Chưa đến hạn nộp: số tiền đang là tạm tính"}
        </span>
      </div>
      {order.data?.data ? <OrderDetails order={order.data.data} /> : null}
      {order.isError ? <p className="field__error">{errorMessage(order.error)}</p> : null}
    </section>
  );
}
