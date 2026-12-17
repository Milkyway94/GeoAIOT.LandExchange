import { useRouter } from "expo-router";
import { Pressable, StyleSheet, View } from "react-native";
import type { components } from "@/api/generated/transaction-service";
import { Badge } from "@/design/components/Badge";
import { Row } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { listingStatusView } from "@/design/status";
import { useTheme } from "@/design/theme";
import { SPACE } from "@/design/tokens";
import { ROUTES } from "@/layout/routes";
import { formatArea, formatPricePerM2, formatPriceShort, unitName } from "@/lib/format";

type ListingSummary = components["schemas"]["ListingSummary"];

/** Một dòng tin rao bán trong danh sách (không phải một thẻ riêng — 8.5 quy tắc bảng). */
export function ListingRow({ item, from, compact }: { item: ListingSummary; from?: "tra-cuu" | "ban-do"; compact?: boolean }) {
  const { c } = useTheme();
  const router = useRouter();
  const status = item.status ? listingStatusView(item.status) : null;
  const href = `${ROUTES.listing(item.id ?? "")}${from ? `?nguon=${from}` : ""}`;
  return (
    <Pressable
      accessibilityRole="link"
      accessibilityLabel={`${item.title ?? "Tin rao bán"}, ${formatPriceShort(item.price_vnd)}`}
      onPress={() => router.push(href)}
      style={({ pressed }) => [styles.row, { backgroundColor: pressed ? c.pril : "transparent" }]}
      testID={`listing-${item.id}`}
    >
      <View style={{ flex: 1, gap: 4 }}>
        {!compact && status ? <Badge tone={status.tone} label={status.label} /> : null}
        <Txt v="cap" mono>
          {item.case_code ?? ""}
        </Txt>
        <Txt v="field" numberOfLines={2}>
          {item.title ?? ""}
        </Txt>
        <Txt v="cap">
          {unitName(item.admin_unit)}
          {compact ? ` · ${formatArea(item.area_m2)}` : ""}
        </Txt>
        {!compact ? (
          <Row gap={4}>
            <Txt v="lb">Diện tích</Txt>
            <Txt v="vl" tn>
              {formatArea(item.area_m2)}
            </Txt>
          </Row>
        ) : null}
      </View>
      <View style={{ alignItems: "flex-end", gap: 2 }}>
        <Txt v="field" w={700} c="pri" tn>
          {formatPriceShort(item.price_vnd)}
        </Txt>
        {!compact ? (
          <Txt v="cap" tn>
            {formatPricePerM2(item.price_per_m2)}
          </Txt>
        ) : null}
      </View>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  row: { flexDirection: "row", gap: SPACE.s12, paddingVertical: SPACE.s12, paddingHorizontal: SPACE.s16 },
});
