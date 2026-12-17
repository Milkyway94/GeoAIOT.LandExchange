import { useQuery } from "@tanstack/react-query";
import { useLocalSearchParams, useRouter } from "expo-router";
import { Map, Search } from "lucide-react-native";
import { useState } from "react";
import { Pressable, ScrollView, StyleSheet, TextInput, View } from "react-native";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { FilterChip } from "@/design/components/Chip";
import { MockNote } from "@/design/components/MockNote";
import { QueryBlock } from "@/design/components/States";
import { Card, Divider, Row } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { FONT_FAMILY, RADIUS, SPACE, TOUCH_MIN } from "@/design/tokens";
import { ListingRow } from "@/features/shared/ListingRow";
import { ROUTES } from "@/layout/routes";
import { Screen } from "@/layout/Screen";
import { formatInt } from "@/lib/format";
import { AREA_BANDS, EMPTY_FILTER, PRICE_BANDS, toListingQuery, type ListingFilter } from "./filters";
import { useAdminUnits, useLandTypes } from "./useCatalog";

/** Dải chip lọc dùng chung cho tra cứu và bản đồ. Danh mục lấy từ API. */
export function FilterStrip({ filter, onChange }: { filter: ListingFilter; onChange: (f: ListingFilter) => void }) {
  const units = useAdminUnits();
  const types = useLandTypes();
  const unitOptions = [{ value: "", label: "Mọi phường, xã" }, ...(units.data ?? []).map((u) => ({ value: u.code, label: u.name ?? u.code }))];
  const typeOptions = [{ value: "", label: "Mọi loại đất" }, ...(types.data ?? []).map((t) => ({ value: t.code, label: t.name }))];
  return (
    <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.strip}>
      <FilterChip title="Phường, xã" value={filter.unit} options={unitOptions} onChange={(unit) => onChange({ ...filter, unit })} testID="filter-unit" />
      <FilterChip title="Loại đất" value={filter.landType} options={typeOptions} onChange={(landType) => onChange({ ...filter, landType })} testID="filter-type" />
      <FilterChip title="Mức giá" value={filter.price} options={PRICE_BANDS} onChange={(price) => onChange({ ...filter, price })} testID="filter-price" />
      <FilterChip title="Diện tích" value={filter.area} options={AREA_BANDS} onChange={(area) => onChange({ ...filter, area })} testID="filter-area" />
    </ScrollView>
  );
}

export function SearchScreen() {
  const { c } = useTheme();
  const router = useRouter();
  const params = useLocalSearchParams<{ q?: string }>();
  const [text, setText] = useState(params.q ?? "");
  const [filter, setFilter] = useState<ListingFilter>({ ...EMPTY_FILTER, q: params.q ?? "" });
  const query = useQuery({
    queryKey: ["listings", "search", filter],
    queryFn: () => unwrap(api.transaction.GET("/listings", { params: { query: toListingQuery(filter) } })),
  });

  return (
    <Screen
      title="Tra cứu đất đai"
      tab="search"
      testID="screen-search"
      header={
        <View style={[styles.head, { backgroundColor: c.sf, borderBottomColor: c.bd }]}>
          <View style={[styles.search, { borderColor: c.bd, backgroundColor: c.sf }]}>
            <Search size={18} color={c.tx3} />
            <TextInput
              accessibilityLabel="Tìm theo địa chỉ, phường, xã hoặc số thửa"
              placeholder="Địa chỉ, phường/xã, số thửa..."
              placeholderTextColor={c.tx3}
              value={text}
              onChangeText={setText}
              onSubmitEditing={() => setFilter({ ...filter, q: text })}
              returnKeyType="search"
              style={[styles.input, { color: c.tx }]}
              testID="search-input"
            />
          </View>
          <FilterStrip filter={filter} onChange={setFilter} />
        </View>
      }
    >
      <Row style={{ justifyContent: "space-between" }}>
        <Row gap={8}>
          <Txt v="field" tn testID="result-count">
            {query.data ? `${formatInt(query.data.meta?.total_items ?? (query.data.data ?? []).length)} thửa đất` : "Đang tìm"}
          </Txt>
          <MockNote />
        </Row>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Xem trên bản đồ"
          onPress={() => router.push(ROUTES.map)}
          style={[styles.mapBtn, { borderColor: c.bd, backgroundColor: c.sf }]}
        >
          <Map size={16} color={c.pri} />
          <Txt v="body" w={600} c="pri">
            Bản đồ
          </Txt>
        </Pressable>
      </Row>
      <QueryBlock
        query={query}
        blockName="Kết quả tra cứu"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{ title: "Không có thửa đất phù hợp", reason: "Thử bỏ bớt bộ lọc hoặc tìm theo tên phường, xã khác." }}
      >
        {(d) => (
          <Card pad={0}>
            {(d.data ?? []).map((l, i) => (
              <View key={l.id}>
                {i > 0 ? <Divider /> : null}
                <ListingRow item={l} from="tra-cuu" />
              </View>
            ))}
          </Card>
        )}
      </QueryBlock>
    </Screen>
  );
}

const styles = StyleSheet.create({
  head: { paddingTop: SPACE.s12, borderBottomWidth: 1, gap: SPACE.s8 },
  search: {
    marginHorizontal: SPACE.s16,
    flexDirection: "row",
    alignItems: "center",
    gap: SPACE.s8,
    borderWidth: 1,
    borderRadius: RADIUS.card,
    paddingHorizontal: 14,
    minHeight: TOUCH_MIN + 4,
  },
  input: { flex: 1, fontSize: 16, fontFamily: FONT_FAMILY[400], paddingVertical: 10, minHeight: TOUCH_MIN },
  strip: { paddingHorizontal: SPACE.s16, paddingBottom: SPACE.s8 },
  mapBtn: { flexDirection: "row", alignItems: "center", gap: 6, borderWidth: 1, borderRadius: RADIUS.card, paddingHorizontal: 12, minHeight: TOUCH_MIN },
});
