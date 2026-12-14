import { Pressable, ScrollView, StyleSheet, View } from "react-native";
import { useTheme } from "../theme";
import { SPACE, TOUCH_MIN } from "../tokens";
import { Txt } from "./Txt";

export interface TabItem<K extends string> {
  key: K;
  label: string;
}

/** Tab ngang trong một trang (.tb): chữ --tx3, tab đang chọn chữ --pri và viền dưới 2px. Cuộn ngang khi dài. */
export function Tabs<K extends string>({ items, active, onChange }: { items: readonly TabItem<K>[]; active: K; onChange: (k: K) => void }) {
  const { c } = useTheme();
  return (
    <View style={[styles.wrap, { borderBottomColor: c.bd, backgroundColor: c.sf }]}>
      <ScrollView horizontal showsHorizontalScrollIndicator={false} contentContainerStyle={styles.row}>
        {items.map((t) => {
          const on = t.key === active;
          return (
            <Pressable
              key={t.key}
              accessibilityRole="tab"
              accessibilityState={{ selected: on }}
              onPress={() => onChange(t.key)}
              style={[styles.tab, { borderBottomColor: on ? c.pri : "transparent" }]}
            >
              <Txt v="body" w={600} style={{ color: on ? c.pri : c.tx3 }}>
                {t.label}
              </Txt>
            </Pressable>
          );
        })}
      </ScrollView>
    </View>
  );
}

const styles = StyleSheet.create({
  wrap: { borderBottomWidth: 1 },
  row: { paddingHorizontal: SPACE.s16, gap: SPACE.s20 },
  tab: { minHeight: TOUCH_MIN, justifyContent: "center", borderBottomWidth: 2 },
});
