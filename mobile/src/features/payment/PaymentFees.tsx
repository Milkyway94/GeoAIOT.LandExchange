import { CircleCheck } from "lucide-react-native";
import { View } from "react-native";
import type { components } from "@/api/generated/transaction-service";
import { Badge } from "@/design/components/Badge";
import { CheckBox } from "@/design/components/Field";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { formatDate, formatVnd } from "@/lib/format";
import { FEE_STATUS_VIEW, feeSubline, isMine, isSelectable, otherPartyItems, otherPartyTitle, selectedTotal } from "./paymentView";

type CaseFees = components["schemas"]["CaseFees"];

/** "Các khoản phải nộp" (M-10): khoản của bạn chọn được; khoản bên kia chỉ để xem ở khối riêng. */
export function FeeList({ fees, selected, payable, onToggle }: { fees: CaseFees; selected: readonly string[]; payable: boolean; onToggle: (id: string) => void }) {
  const { c } = useTheme();
  const items = (fees.items ?? []).filter((i) => isMine(i) !== false);
  const total = selectedTotal(fees.items ?? [], selected);
  return (
    <Card testID="payment-fees">
      <Stack gap={8}>
        <Txt v="sec">Các khoản phải nộp</Txt>
        {fees.tax_notice?.determined_at ? (
          <Txt v="cap" tn>
            Chi cục Thuế xác định ngày {formatDate(fees.tax_notice.determined_at)}
          </Txt>
        ) : (
          <Txt v="cap">Số tiền tạm tính, chưa có thông báo của cơ quan thuế.</Txt>
        )}
        {items.map((i, idx) => {
          const sub = feeSubline(i, formatDate, fees.tax_notice?.tax_notice_no);
          // Chưa nộp được (tạm tính) thì không cho chọn khoản, chỉ để xem.
          const selectable = payable && isSelectable(i);
          return (
            <View key={i.id}>
              {idx > 0 ? <Divider /> : null}
              <Row gap={10} style={{ alignItems: "flex-start", paddingVertical: 8 }}>
                <View style={{ flex: 1, gap: 2 }}>
                  {selectable ? (
                    <CheckBox label={i.name ?? ""} checked={selected.includes(i.id ?? "")} onChange={() => onToggle(i.id ?? "")} testID={`fee-${i.fee_type}`} />
                  ) : (
                    <Row gap={8}>
                      {i.status === "paid" ? <CircleCheck size={18} color={c.ok} /> : null}
                      <Txt v="body" c="tx">
                        {i.name}
                      </Txt>
                    </Row>
                  )}
                  {sub ? <Txt v="cap">{sub}</Txt> : null}
                </View>
                {i.status === "paid" || i.status === "waived" ? (
                  <Badge tone={i.status ? FEE_STATUS_VIEW[i.status].tone : "n"} label={i.status ? FEE_STATUS_VIEW[i.status].label : ""} />
                ) : (
                  <Txt v="vl" tn>
                    {formatVnd(i.amount_vnd)}
                  </Txt>
                )}
              </Row>
            </View>
          );
        })}
        <Divider />
        <Row style={{ justifyContent: "space-between" }}>
          <Txt v="field">{payable ? "Bạn nộp lần này" : "Tạm tính phần của bạn"}</Txt>
          <Txt v="sec" c="pri" tn testID="payment-total">
            {formatVnd(total)}
          </Txt>
        </Row>
        {payable ? (
          <Txt v="cap" tn>
            {selected.length} khoản
          </Txt>
        ) : null}
      </Stack>
    </Card>
  );
}

/** Tình trạng nộp của bên kia: hồ sơ chỉ chuyển bước khi cả hai bên hoàn thành. */
export function OtherParty({ fees }: { fees: CaseFees }) {
  const others = otherPartyItems(fees.items ?? []);
  if (others.length === 0) return null;
  return (
    <Card>
      <Stack gap={8}>
        <Txt v="sec">{otherPartyTitle(others)}</Txt>
        {others.map((i) => (
          <Row key={i.id} gap={8} style={{ justifyContent: "space-between" }}>
            <Txt v="body" c="tx" style={{ flex: 1 }}>
              {i.payer_name ?? ""} — {i.name}
            </Txt>
            <Badge tone={i.status ? FEE_STATUS_VIEW[i.status].tone : "n"} label={i.status ? FEE_STATUS_VIEW[i.status].label : "—"} />
          </Row>
        ))}
        <Txt v="cap">Hồ sơ chỉ chuyển bước khi cả hai bên hoàn thành.</Txt>
      </Stack>
    </Card>
  );
}
