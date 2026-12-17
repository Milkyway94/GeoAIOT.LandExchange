import { useQuery } from "@tanstack/react-query";
import { useRouter } from "expo-router";
import { Minus, Plus } from "lucide-react-native";
import { useState } from "react";
import { Pressable, StyleSheet, View, type LayoutChangeEvent } from "react-native";
import Svg, { Line, Rect } from "react-native-svg";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/land-parcel-service";
import { MockNote } from "@/design/components/MockNote";
import { ErrorState, LoadingState } from "@/design/components/States";
import { Row } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { RADIUS, SPACE, TOUCH_MIN } from "@/design/tokens";
import { FilterStrip } from "@/features/search/SearchScreen";
import { EMPTY_FILTER, PRICE_BANDS, type ListingFilter } from "@/features/search/filters";
import { Screen } from "@/layout/Screen";
import { formatInt, formatPriceShort } from "@/lib/format";
import { DEFAULT_BBOX, bboxParam, centerOn, project, zoomBbox, zoomOf, type Bbox } from "./mapView";
import { PinSheet } from "./PinSheet";

type MapCluster = components["schemas"]["MapCluster"];

/** Màu ghim theo trạng thái pháp lý của tin; luôn kèm chữ ở chú giải (8.8). */
function pinTone(c: MapCluster): "ok" | "w" | "e" | "i" {
  if (c.status === "published") return "ok";
  if (c.status === "pending_verification") return "w";
  if (c.status === "restricted") return "e";
  return "i";
}

function Legend() {
  const { c } = useTheme();
  const items = [
    { color: c.ok, label: "Đã xác thực pháp lý" },
    { color: c.warn, label: "Đang chờ xác thực" },
    { color: c.err, label: "Bị hạn chế quyền" },
    { color: c.info, label: "Cụm nhiều thửa" },
  ];
  return (
    <View style={[styles.legend, { backgroundColor: c.sf, borderColor: c.bd }]}>
      <Txt v="cap" w={600} c="tx2">
        Chú giải trạng thái pháp lý
      </Txt>
      <View style={styles.legendGrid}>
        {items.map((i) => (
          <Row key={i.label} gap={6} style={{ width: "50%" }}>
            <View style={{ width: 10, height: 10, borderRadius: 2, backgroundColor: i.color }} />
            <Txt v="cap">{i.label}</Txt>
          </Row>
        ))}
      </View>
    </View>
  );
}

export function MapScreen() {
  const { c } = useTheme();
  const router = useRouter();
  const [bbox, setBbox] = useState<Bbox>(DEFAULT_BBOX);
  const [size, setSize] = useState({ w: 0, h: 0 });
  const [filter, setFilter] = useState<ListingFilter>(EMPTY_FILTER);
  const [picked, setPicked] = useState<MapCluster | null>(null);
  const price = PRICE_BANDS.find((b) => b.value === filter.price);
  const clusters = useQuery({
    queryKey: ["map-clusters", bboxParam(bbox), filter.landType, filter.price],
    queryFn: () =>
      unwrap(
        api.landParcel.GET("/map/clusters", {
          params: {
            query: {
              bbox: bboxParam(bbox),
              zoom: zoomOf(bbox),
              ...(filter.landType ? { land_type_code: [filter.landType] } : {}),
              ...(price?.min !== undefined ? { price_min: price.min } : {}),
              ...(price?.max !== undefined ? { price_max: price.max } : {}),
            },
          },
        }),
      ),
  });
  const onLayout = (e: LayoutChangeEvent) => setSize({ w: e.nativeEvent.layout.width, h: e.nativeEvent.layout.height });
  const total = clusters.data?.meta?.total_in_viewport;

  return (
    <Screen
      title="Bản đồ đất đai"
      back
      tab="search"
      scroll={false}
      testID="screen-map"
      header={
        <View style={{ backgroundColor: c.sf, borderBottomColor: c.bd, borderBottomWidth: 1, paddingTop: SPACE.s8 }}>
          <FilterStrip filter={filter} onChange={setFilter} />
        </View>
      }
    >
      <View style={styles.canvas} onLayout={onLayout} testID="map-canvas">
        <Svg width={size.w} height={size.h} style={StyleSheet.absoluteFill}>
          <Rect x={0} y={0} width={size.w} height={size.h} fill={c.bg2} />
          {Array.from({ length: 8 }).map((_, i) => (
            <Line key={`v${i}`} x1={(size.w / 8) * i} y1={0} x2={(size.w / 8) * i} y2={size.h} stroke={c.bd2} strokeWidth={1} />
          ))}
          {Array.from({ length: 10 }).map((_, i) => (
            <Line key={`h${i}`} x1={0} y1={(size.h / 10) * i} x2={size.w} y2={(size.h / 10) * i} stroke={c.bd2} strokeWidth={1} />
          ))}
        </Svg>
        {(clusters.data?.data ?? []).map((cl, i) => {
          if (cl.lon === undefined || cl.lat === undefined || size.w === 0) return null;
          const pt = project(bbox, cl.lon, cl.lat, size.w, size.h);
          if (!pt) return null;
          const multi = (cl.parcel_count ?? 0) > 1;
          const tone = multi ? "i" : pinTone(cl);
          const color = tone === "ok" ? c.ok : tone === "w" ? c.warn : tone === "e" ? c.err : c.info;
          const label = multi ? `${formatInt(cl.parcel_count)} thửa` : formatPriceShort(cl.price_min_vnd);
          return (
            <Pressable
              key={`${cl.lon}-${cl.lat}-${i}`}
              accessibilityRole="button"
              accessibilityLabel={multi ? `Cụm ${label}, phóng to để xem` : `Thửa giá ${label}`}
              onPress={() => (multi ? setBbox(zoomBbox(centerOn(bbox, cl.lon ?? 0, cl.lat ?? 0), 0.4)) : setPicked(cl))}
              style={[styles.pin, { left: pt.x - PIN_MIN_WIDTH / 2, top: pt.y - TOUCH_MIN / 2, backgroundColor: c.sf, borderColor: color }]}
              testID={multi ? "map-cluster" : "map-pin"}
            >
              <View style={[styles.pinDot, { backgroundColor: color }]} />
              <Txt v="cap" w={700} tn numberOfLines={1} style={{ color: c.tx }}>
                {label}
              </Txt>
            </Pressable>
          );
        })}
        <View style={[styles.count, { backgroundColor: c.sf, borderColor: c.bd }]}>
          <Txt v="cap" w={600} c="tx" tn>
            {total !== undefined ? `${formatInt(total)} thửa trong khung nhìn` : "Đang tải khung nhìn"}
          </Txt>
          <MockNote />
        </View>
        <View style={styles.zoom}>
          <Pressable accessibilityRole="button" accessibilityLabel="Phóng to" onPress={() => setBbox(zoomBbox(bbox, 0.5))} style={[styles.zbtn, { backgroundColor: c.sf, borderColor: c.bd }]}>
            <Plus size={20} color={c.tx} />
          </Pressable>
          <Pressable accessibilityRole="button" accessibilityLabel="Thu nhỏ" onPress={() => setBbox(zoomBbox(bbox, 2))} style={[styles.zbtn, { backgroundColor: c.sf, borderColor: c.bd }]}>
            <Minus size={20} color={c.tx} />
          </Pressable>
        </View>
        {clusters.isPending ? (
          <View style={styles.overlay}>
            <LoadingState label="Đang tải bản đồ" />
          </View>
        ) : clusters.isError ? (
          <View style={styles.overlay}>
            <ErrorState blockName="Bản đồ" message={errorMessage(clusters.error)} onRetry={() => void clusters.refetch()} />
          </View>
        ) : null}
      </View>
      {picked ? <PinSheet cluster={picked} onClose={() => setPicked(null)} onOpen={(href) => router.push(href)} /> : <Legend />}
      <Txt v="cap" style={{ paddingHorizontal: SPACE.s16, paddingBottom: SPACE.s8 }}>
        Vị trí ghim theo toạ độ thửa do hệ thống địa chính cung cấp. Nền bản đồ chưa hiển thị trên ứng dụng.
      </Txt>
    </Screen>
  );
}

/** Vùng chạm ghim/cụm trên bản đồ: rộng tối thiểu 72px, cao tối thiểu 44px (8.8). */
const PIN_MIN_WIDTH = 72;

const styles = StyleSheet.create({
  canvas: { flex: 1, overflow: "hidden" },
  pin: {
    position: "absolute",
    minWidth: PIN_MIN_WIDTH,
    height: TOUCH_MIN,
    paddingHorizontal: 8,
    borderRadius: 6,
    borderWidth: 1.5,
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "center",
    gap: 4,
  },
  pinDot: { width: 7, height: 7, borderRadius: 4 },
  count: { position: "absolute", top: SPACE.s12, left: SPACE.s12, borderWidth: 1, borderRadius: RADIUS.badge, paddingHorizontal: 10, paddingVertical: 6, gap: 4 },
  zoom: { position: "absolute", right: SPACE.s12, top: SPACE.s12, gap: SPACE.s8 },
  zbtn: { width: TOUCH_MIN, height: TOUCH_MIN, borderRadius: RADIUS.card, borderWidth: 1, alignItems: "center", justifyContent: "center" },
  overlay: { position: "absolute", left: SPACE.s16, right: SPACE.s16, top: 80 },
  legend: { margin: SPACE.s12, borderWidth: 1, borderRadius: RADIUS.card, padding: SPACE.s12, gap: SPACE.s8 },
  legendGrid: { flexDirection: "row", flexWrap: "wrap", rowGap: 6 },
});
