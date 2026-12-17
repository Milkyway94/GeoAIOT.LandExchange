import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import * as Crypto from "expo-crypto";
import { useLocalSearchParams } from "expo-router";
import * as WebBrowser from "expo-web-browser";
import { useState } from "react";
import { api } from "@/api/client";
import { ApiError, errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { Chip } from "@/design/components/Chip";
import { ChoiceCard } from "@/design/components/Choice";
import { KeyValueGrid } from "@/design/components/KeyValue";
import { MockNote } from "@/design/components/MockNote";
import { QueryBlock } from "@/design/components/States";
import { Card, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useCaseDetail } from "@/features/caseDetail/useCaseByCode";
import { useSession } from "@/features/session/SessionProvider";
import { RequireLogin } from "@/layout/RequireLogin";
import { Screen } from "@/layout/Screen";
import { isOrderId, paymentReturnUrl } from "@/lib/deepLink";
import { isApiMocking } from "@/lib/env";
import { formatDate, formatDateTime, formatVnd } from "@/lib/format";
import { FeeList, OtherParty } from "./PaymentFees";
import { Receipts } from "./Receipts";
import { ONLINE_CHANNELS, ORDER_STATUS_VIEW, PAYMENT_METHODS, PAYMENT_METHOD_LABEL, canPay, defaultSelection, dueText, hasPayableItems, isGatewayFailure, selectedTotal } from "./paymentView";

type PaymentMethod = components["schemas"]["PaymentMethod"];
type Channel = (typeof ONLINE_CHANNELS)[number]["value"];
type PaymentOrder = components["schemas"]["PaymentOrder"];

const METHOD_TEXT: Readonly<Record<PaymentMethod, string>> = {
  online_gateway: "Qua Cổng thanh toán Dịch vụ công quốc gia. Biên lai có ngay, hồ sơ tự chuyển bước.",
  bank_transfer: "Đối soát trong 1–2 ngày làm việc.",
  counter: "Trung tâm Phục vụ hành chính công phường, xã, mang theo mã hồ sơ.",
};

function OrderInfo({ order }: { order: PaymentOrder }) {
  const st = order.status ? ORDER_STATUS_VIEW[order.status] : null;
  return (
    <Card edge="i" testID="payment-order">
      <Stack gap={8}>
        <Row gap={8} style={{ flexWrap: "wrap" }}>
          <Txt v="field">Đơn nộp</Txt>
          <Txt v="field" mono>
            {order.order_code ?? "—"}
          </Txt>
          {st ? <Badge tone={st.tone} label={st.label} /> : null}
        </Row>
        <KeyValueGrid
          items={[
            { label: "Đơn vị thụ hưởng", value: order.beneficiary_name ?? "—" },
            { label: "Số tài khoản", value: order.beneficiary_account ?? "—", mono: true },
            { label: "Số tiền", value: `${formatVnd(order.total_amount_vnd)} đ`, tn: true },
            ...(order.expires_at ? [{ label: "Hết hạn lúc", value: formatDateTime(order.expires_at), tn: true }] : []),
          ]}
        />
        {order.transfer_memo ? (
          <Stack gap={2}>
            <Txt v="lb">Nội dung chuyển khoản — ghi đúng để tự đối soát</Txt>
            <Txt v="vl" mono selectable>
              {order.transfer_memo}
            </Txt>
          </Stack>
        ) : null}
      </Stack>
    </Card>
  );
}

/** M-10 Nộp nghĩa vụ tài chính (C-11). Tiền vào thẳng tài khoản Kho bạc Nhà nước, sàn không giữ tiền. */
export function PaymentScreen() {
  const { signedIn } = useSession();
  const { case_code = "", don: donParam } = useLocalSearchParams<{ case_code: string; don?: string }>();
  const don = isOrderId(donParam) ? donParam : null;
  const qc = useQueryClient();
  const detail = useCaseDetail(case_code, signedIn);
  const caseId = detail.data?.data?.id;
  const fees = useQuery({
    queryKey: ["case-fees", caseId],
    queryFn: () => unwrap(api.transaction.GET("/cases/{id}/fees", { params: { path: { id: caseId ?? "" } } })),
    enabled: Boolean(caseId),
  });
  // null = chưa chạm: dùng lựa chọn mặc định theo khoản của mình chưa nộp.
  const [picked, setPicked] = useState<string[] | null>(null);
  const [method, setMethod] = useState<PaymentMethod>("online_gateway");
  const [channel, setChannel] = useState<Channel | null>(null);
  const [order, setOrder] = useState<PaymentOrder | null>(null);
  // Mã đơn nộp: vừa tạo trong phiên, hoặc từ địa chỉ quay về sau Cổng thanh toán (?don=, đã lọc ở +native-intent).
  const orderId = order?.id ?? don ?? null;
  const orderStatus = useQuery({
    queryKey: ["payment-order", orderId],
    queryFn: () => unwrap(api.transaction.GET("/payment-orders/{id}", { params: { path: { id: orderId ?? "" } } })),
    enabled: Boolean(orderId),
  });
  const shownOrder = orderStatus.data?.data ?? order;
  /** Quay về từ Cổng thanh toán: kết quả chỉ đọc lại từ máy chủ, không đọc từ địa chỉ quay về (QT-F28). */
  const refreshAfterGateway = () => {
    void qc.invalidateQueries({ queryKey: ["payment-order"] });
    void qc.invalidateQueries({ queryKey: ["case-fees"] });
    void qc.invalidateQueries({ queryKey: ["receipts"] });
  };
  const [gatewayDown, setGatewayDown] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);

  const selected = picked ?? defaultSelection(fees.data?.data?.items ?? []);

  const pay = useMutation({
    mutationFn: async () => {
      setFormError(null);
      if (method === "online_gateway" && channel === null) throw new Error("Chọn một kênh thanh toán trực tuyến.");
      const created = (
        await unwrap(
          api.transaction.POST("/payment-orders", {
            params: { header: { "Idempotency-Key": Crypto.randomUUID() } },
            body: { case_id: caseId ?? "", fee_item_ids: selected, method },
          }),
        )
      ).data;
      if (!created) return;
      setOrder(created);
      qc.setQueryData(["payment-order", created.id], { data: created });
      if (method !== "online_gateway" || channel === null || !created.id) return;
      try {
        const txn = (
          await unwrap(
            api.transaction.POST("/payment-orders/{id}/transactions", {
              params: { path: { id: created.id }, header: { "Idempotency-Key": Crypto.randomUUID() } },
              // CẦN CHỐT: CC-229 — Cổng thanh toán có nhận lược đồ riêng <APP_SCHEME>://ho-so/ không (QT-F28).
              body: { channel_name: channel, return_url: paymentReturnUrl(case_code, created.id) },
            }),
          )
        ).data;
        const url = txn?.gateway_redirect_url ?? created.gateway_redirect_url;
        if (url && /^https:\/\//.test(url) && !isApiMocking()) {
          // Phiên trình duyệt tự đóng khi Cổng thanh toán chuyển về return_url; dù thành công hay người dùng đóng,
          // đều hỏi lại trạng thái đơn nộp.
          await WebBrowser.openAuthSessionAsync(url, paymentReturnUrl(case_code, created.id));
        }
        refreshAfterGateway();
      } catch (e) {
        // Cổng thanh toán lỗi: giữ nguyên đơn nộp, hướng sang chuyển khoản hoặc nộp tại quầy (docs/07 C-11).
        if (e instanceof ApiError && !isGatewayFailure(e.status)) throw e;
        setGatewayDown(true);
      }
    },
    onError: (e) => setFormError(e instanceof ApiError ? errorMessage(e) : e instanceof Error ? e.message : errorMessage(e)),
  });

  const f = fees.data?.data;
  const due = f ? dueText(f.due_at, new Date(), formatDate) : null;
  const payable = canPay(f) && hasPayableItems(f?.items ?? []);
  const total = selectedTotal(f?.items ?? [], selected);
  return (
    <Screen
      title="Nộp nghĩa vụ tài chính"
      subtitle={case_code}
      back
      tab="cases"
      testID="screen-payment"
      footer={
        f && payable ? (
          <Button
            label={pay.isPending ? "Đang tạo đơn nộp…" : `Nộp ${formatVnd(total)} đ`}
            disabled={selected.length === 0}
            loading={pay.isPending}
            onPress={() => pay.mutate()}
            testID="payment-submit"
          />
        ) : undefined
      }
    >
      <RequireLogin>
        <QueryBlock query={caseId ? fees : detail} blockName="Khoản phải nộp">
          {() =>
            f ? (
              <Stack gap={16}>
                <Row gap={8}>
                  <MockNote />
                </Row>
                {due ? (
                  <Card tint={due.overdue ? "e" : "w"}>
                    <Txt v="field" c={due.overdue ? "err" : "warn"} tn>
                      {due.title}
                    </Txt>
                    <Txt v="body" c="tx">
                      Cơ quan chỉ cấp Giấy chứng nhận mới sau khi hai bên hoàn thành. Quá hạn bị tính tiền chậm nộp.
                    </Txt>
                  </Card>
                ) : null}
                <FeeList fees={f} selected={selected} payable={payable} onToggle={(id) => setPicked(selected.includes(id) ? selected.filter((x) => x !== id) : [...selected, id])} />
                {payable ? (
                  <Card>
                    <Stack gap={10}>
                      <Txt v="sec">Chọn cách nộp</Txt>
                      <Txt v="cap">Tiền vào thẳng tài khoản Kho bạc Nhà nước, sàn không giữ tiền.</Txt>
                      {gatewayDown ? (
                        <Card edge="w">
                          <Txt v="field">Cổng thanh toán đang không phản hồi</Txt>
                          <Txt v="body">Đơn nộp của bạn vẫn được giữ. Bạn có thể chọn chuyển khoản theo mã hồ sơ hoặc nộp tại quầy.</Txt>
                        </Card>
                      ) : null}
                      {PAYMENT_METHODS.map((m) => (
                        <ChoiceCard key={m} title={PAYMENT_METHOD_LABEL[m]} sub={METHOD_TEXT[m]} on={method === m} onPress={() => setMethod(m)} testID={`method-${m}`}>
                          {method === m && m === "online_gateway" ? (
                            <Row gap={0} style={{ flexWrap: "wrap", marginTop: 6 }}>
                              {ONLINE_CHANNELS.map((ch) => (
                                <Chip key={ch.value} label={ch.label} on={channel === ch.value} onPress={() => setChannel(ch.value)} testID={`channel-${ch.value}`} />
                              ))}
                            </Row>
                          ) : null}
                        </ChoiceCard>
                      ))}
                      {formError ? (
                        <Txt v="body" c="err" accessibilityRole="alert">
                          {formError}
                        </Txt>
                      ) : null}
                    </Stack>
                  </Card>
                ) : (
                  <Card>
                    <Txt v="body">{canPay(f) ? "Bạn đã nộp đủ các khoản của mình." : "Chưa đến hạn nộp: số tiền đang là tạm tính. Hệ thống sẽ thông báo khi cơ quan thuế xác định."}</Txt>
                  </Card>
                )}
                {don && !order ? (
                  <Card tint="i" testID="payment-returned">
                    <Txt v="body" c="tx">
                      Bạn vừa quay về từ Cổng thanh toán. Trạng thái dưới đây lấy từ hệ thống, không lấy từ trang thanh toán; khoản đã nộp chỉ hiện “Đã nộp” khi Kho bạc
                      xác nhận.
                    </Txt>
                    {orderStatus.isError ? <Txt v="cap" c="err">Chưa đọc được trạng thái đơn nộp. Mở lại màn này sau ít phút hoặc xem biên lai bên dưới.</Txt> : null}
                  </Card>
                ) : null}
                {shownOrder ? <OrderInfo order={shownOrder} /> : null}
                <Receipts caseCode={case_code} />
                <OtherParty fees={f} />
              </Stack>
            ) : null
          }
        </QueryBlock>
      </RequireLogin>
    </Screen>
  );
}
