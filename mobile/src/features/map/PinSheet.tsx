import { useQuery } from "@tanstack/react-query";
import { X } from "lucide-react-native";
import { Pressable, StyleSheet, View } from "react-native";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/land-parcel-service";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { KeyValueGrid } from "@/design/components/KeyValue";
import { QueryBlock } from "@/design/components/States";
import { Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { listingStatusView } from "@/design/status";
import { useTheme } from "@/design/theme";
import { RADIUS, SPACE, TOUCH_MIN } from "@/design/tokens";
import { TERM_LABEL, legalSummary, restrictionCheck } from "@/features/listing/listingView";
import { ROUTES } from "@/layout/routes";
import { formatArea, formatPricePerM2, formatPriceShort } from "@/lib/format";
import { pinBbox } from "./mapView";

type MapCluster = components["schemas"]["MapCluster"];

/** Tấm trượt dưới khi chọn một ghim: tin của thửa tại toạ độ đó (GET /listings?bbox=) và chi tiết pháp lý (GET /listings/{id}). */
export function PinSheet({ cluster, onClose, onOpen }: { cluster: MapCluster; onClose: () => void; onOpen: (href: string) => void }) {
  const { c } = useTheme();
  const bbox = pinBbox(cluster.lon ?? 0, cluster.lat ?? 0);
  const listing = useQuery({
    queryKey: ["listings", "pin", bbox],
    queryFn: async () => {
      const page = await unwrap(api.transaction.GET("/listings", { params: { query: { bbox, page_size: 1 } } }));
      const first = page.data?.[0];
      if (!first?.id) return null;
      return (await unwrap(api.transaction.GET("/listings/{id}", { params: { path: { id: first.id } } }))).data ?? null;
    },
  });
  return (
    <View style={[styles.sheet, { backgroundColor: c.sf, borderColor: c.bd }]} testID="pin-sheet">
      <View style={[styles.grip, { backgroundColor: c.bd }]} />
      <Pressable accessibilityRole="button" accessibilityLabel="Đóng" onPress={onClose} style={styles.close}>
        <X size={20} color={c.tx2} />
      </Pressable>
      <QueryBlock
        query={listing}
        blockName="Thông tin thửa"
        isEmpty={(d) => d === null}
        empty={{ title: "Không có tin rao bán tại vị trí này", reason: "Thửa đất có thể đã gỡ tin hoặc đang chờ xác thực." }}
      >
        {(d) => {
          if (!d) return null;
          const st = d.status ? listingStatusView(d.status) : null;
          const extra = restrictionCheck(d.supplementary_checks);
          return (
            <Stack gap={10}>
              <Row gap={8} style={{ paddingRight: TOUCH_MIN }}>
                {st ? <Badge tone={st.tone} label={st.label} /> : null}
                <Txt v="cap" mono>
                  {d.case_code ?? ""}
                </Txt>
              </Row>
              <Txt v="sec">{d.title}</Txt>
              <Txt v="cap">{d.address_display ?? ""}</Txt>
              <Row gap={8}>
                <Txt v="title" c="pri" tn>
                  {formatPriceShort(d.price_vnd)}
                </Txt>
                <Txt v="cap" tn>
                  {formatPricePerM2(d.price_per_m2)}
                </Txt>
              </Row>
              <KeyValueGrid
                items={[
                  { label: "Diện tích", value: formatArea(d.area_m2), tn: true },
                  { label: "Tờ bản đồ", value: d.map_sheet_no ?? "—", tn: true },
                  { label: "Thời hạn", value: d.term_type ? TERM_LABEL[d.term_type] : "—" },
                ]}
              />
              <Txt v="body">{legalSummary(d.article55_passed_count ?? 0, extra)}</Txt>
              <Button label="Xem chi tiết thửa đất" onPress={() => onOpen(`${ROUTES.listing(d.id ?? "")}?nguon=ban-do`)} />
            </Stack>
          );
        }}
      </QueryBlock>
    </View>
  );
}

const styles = StyleSheet.create({
  sheet: { borderTopLeftRadius: 12, borderTopRightRadius: 12, borderWidth: 1, padding: SPACE.s16, paddingTop: SPACE.s8, gap: SPACE.s8 },
  grip: { alignSelf: "center", width: 40, height: 4, borderRadius: RADIUS.tiny, marginBottom: SPACE.s8 },
  close: { position: "absolute", right: SPACE.s8, top: SPACE.s8, width: TOUCH_MIN, height: TOUCH_MIN, alignItems: "center", justifyContent: "center", zIndex: 2 },
});
