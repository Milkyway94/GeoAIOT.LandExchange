import type { ReactNode } from "react";
import { Pressable, StyleSheet, View } from "react-native";
import { useTheme } from "../theme";
import { RADIUS, SPACE, TOUCH_MIN } from "../tokens";
import { Txt } from "./Txt";

/**
 * Lựa chọn một trong nhiều dạng thẻ bo 10px kèm nút tròn (radio), dùng cho loại văn bản, cách nộp.
 * Không dùng .chip bo 20px cho việc này: .chip chỉ dành cho bộ lọc (8.4).
 */
export function ChoiceCard({ title, sub, meta, on, onPress, children, testID }: { title: string; sub?: string; meta?: string; on: boolean; onPress: () => void; children?: ReactNode; testID?: string }) {
  const { c } = useTheme();
  return (
    <Pressable
      accessibilityRole="radio"
      accessibilityState={{ selected: on }}
      onPress={onPress}
      testID={testID}
      style={[styles.card, { borderColor: on ? c.pri : c.bd, backgroundColor: on ? c.pril : c.sf }]}
    >
      <View style={[styles.radio, { borderColor: on ? c.pri : c.tx3 }]}>{on ? <View style={[styles.dot, { backgroundColor: c.pri }]} /> : null}</View>
      <View style={{ flex: 1, gap: 2 }}>
        <Txt v="field" c={on ? "pri" : "tx"}>
          {title}
        </Txt>
        {sub ? <Txt v="cap">{sub}</Txt> : null}
        {meta ? (
          <Txt v="cap" w={600} c="tx2" tn>
            {meta}
          </Txt>
        ) : null}
        {children}
      </View>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  card: { flexDirection: "row", alignItems: "flex-start", gap: SPACE.s12, borderWidth: 1.5, borderRadius: RADIUS.card, padding: SPACE.s12, minHeight: TOUCH_MIN },
  radio: { width: 20, height: 20, borderRadius: 10, borderWidth: 2, alignItems: "center", justifyContent: "center", marginTop: 2 },
  dot: { width: 10, height: 10, borderRadius: 5 },
});
