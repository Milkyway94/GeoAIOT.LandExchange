import { useQuery } from "@tanstack/react-query";
import { Pressable, StyleSheet, View } from "react-native";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Badge } from "@/design/components/Badge";
import { AmountRow } from "@/design/components/KeyValue";
import { QueryBlock } from "@/design/components/States";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { RADIUS } from "@/design/tokens";
import { isMine } from "@/features/payment/paymentView";
import { formatPriceShort, formatVnd } from "@/lib/format";
import { SUBMIT_STEPS, type SubmitStep } from "./submitView";

type Assessment = components["schemas"]["CasePriceAssessment"];

/** "Bước 2/5 · Thông tin giao dịch" kèm thanh tiến độ .pb (luôn kèm tỷ lệ dạng chữ, 8.5). */
export function StepHeader({ step }: { step: SubmitStep }) {
  const { c } = useTheme();
  return (
    <View style={[styles.head, { backgroundColor: c.sf, borderBottomColor: c.bd }]}>
      <Txt v="cap" w={600} c="tx2" tn>
        Bước {step}/5 · {SUBMIT_STEPS[step - 1]}
      </Txt>
      <View style={[styles.track, { backgroundColor: c.bd }]} accessibilityLabel={`Bước ${step} trên 5`}>
        <View style={[styles.fill, { backgroundColor: c.pri, width: `${(step / 5) * 100}%` }]} />
      </View>
      <Txt v="cap">Hồ sơ được lưu nháp trên máy chủ sau mỗi lần lưu.</Txt>
    </View>
  );
}

/** Đối chiếu giá khai với bảng giá × K (kết quả PATCH /cases/{id}, CasePriceAssessment). */
export function PriceCheck({ a }: { a: Assessment }) {
  const below = a.price_assessment === "below_table";
  const pct = a.price_deviation_pct;
  return (
    <Card tint={below ? "e" : "ok"} testID="price-check">
      <Stack gap={8}>
        <Txt v="field" c={below ? "err" : "ok"}>
          {below ? "Giá khai thấp hơn bảng giá đất" : "Giá hợp lệ so với bảng giá đất"}
        </Txt>
        <Row style={{ justifyContent: "space-between" }}>
          <Stack gap={2}>
            <Txt v="lb">Bạn khai</Txt>
            <Txt v="vl" tn>
              {formatPriceShort(a.declared_price_vnd)}
            </Txt>
          </Stack>
          <Stack gap={2}>
            <Txt v="lb">Bảng giá × K</Txt>
            <Txt v="vl" tn>
              {formatPriceShort(a.reference_price_vnd)}
            </Txt>
          </Stack>
          <Stack gap={2}>
            <Txt v="lb">Chênh</Txt>
            <Txt v="vl" tn>
              {typeof pct === "number" ? `${pct >= 0 ? "+" : "−"}${Math.abs(pct).toLocaleString("vi-VN", { maximumFractionDigits: 1 })}%` : "—"}
            </Txt>
          </Stack>
        </Row>
        <Txt v="cap" c="tx2">
          {a.price_message ?? "Khai thấp hơn bảng giá sẽ bị cơ quan thuế ấn định lại và hồ sơ có thể bị trả."}
        </Txt>
      </Stack>
    </Card>
  );
}

/** Phí và thuế tạm tính (GET /cases/{id}/fee-estimate): phần bạn nộp; khoản của bên kia ghi một dòng. */
export function FeeEstimate({ caseId }: { caseId: string }) {
  const q = useQuery({
    queryKey: ["fee-estimate", caseId],
    queryFn: () => unwrap(api.transaction.GET("/cases/{id}/fee-estimate", { params: { path: { id: caseId } } })),
  });
  return (
    <QueryBlock
      query={q}
      blockName="Phí và thuế tạm tính"
      isEmpty={(d) => (d.data?.items ?? []).length === 0}
      empty={{ title: "Chưa có biểu phí tạm tính cho hình thức này", reason: "Cơ quan thuế xác định nghĩa vụ tài chính ở bước 7." }}
    >
      {(d) => {
        const items = d.data?.items ?? [];
        const mine = items.filter((i) => isMine(i) !== false);
        const others = items.filter((i) => isMine(i) === false);
        return (
          <Card testID="fee-estimate">
            <Stack gap={4}>
              <Txt v="sec">Phí và thuế tạm tính</Txt>
              {mine.map((i) => (
                <AmountRow key={i.id} label={i.name ?? ""} value={formatVnd(i.amount_vnd)} />
              ))}
              <Divider />
              <AmountRow label="Phần bạn nộp" value={formatVnd(d.data?.totals?.my_payable_vnd)} strong />
              {others.map((i) => (
                <Txt key={i.id} v="cap" tn>
                  {i.name} {formatVnd(i.amount_vnd)} đ do {i.payer_role === "transferee" ? "bên mua" : "bên kia"} nộp.
                </Txt>
              ))}
            </Stack>
          </Card>
        );
      }}
    </QueryBlock>
  );
}

/** Một lựa chọn hình thức giao dịch; không mở được thì ghi lý do nguyên văn từ máy chủ. */
export function TypeOption({ title, sub, on, allowed, reason, onPress }: { title: string; sub: string; on: boolean; allowed: boolean; reason?: string | null; onPress: () => void }) {
  const { c } = useTheme();
  return (
    <Pressable
      accessibilityRole="radio"
      accessibilityState={{ selected: on, disabled: !allowed }}
      disabled={!allowed}
      onPress={onPress}
      style={[styles.type, { borderColor: on ? c.pri : c.bd, backgroundColor: on ? c.pril : allowed ? c.sf : c.bg }]}
      testID={`type-${title}`}
    >
      <Txt v="field" c={allowed ? (on ? "pri" : "tx") : "tx3"}>
        {title}
      </Txt>
      <Txt v="cap">{sub}</Txt>
      {!allowed ? <Badge tone="n" label="Chưa mở được" /> : null}
      {!allowed && reason ? <Txt v="cap">{reason}</Txt> : null}
    </Pressable>
  );
}

const styles = StyleSheet.create({
  head: { paddingHorizontal: 16, paddingVertical: 10, borderBottomWidth: 1, gap: 6 },
  track: { height: 6, borderRadius: RADIUS.tiny, overflow: "hidden" },
  fill: { height: 6, borderRadius: RADIUS.tiny },
  type: { width: "48%", borderWidth: 1.5, borderRadius: RADIUS.card, padding: 12, gap: 4, minHeight: 72 },
});
