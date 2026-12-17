import { Check } from "lucide-react-native";
import { StyleSheet, View } from "react-native";
import { Txt } from "@/design/components/Txt";
import type { ProgressStep } from "@/design/status";
import { useTheme } from "@/design/theme";
import { SPACE } from "@/design/tokens";

/** Tiến độ dạng danh sách dọc: bước xong có dấu, bước hiện tại tô --pri, bước sau chữ --tx3. */
export function StepList({ steps, meta }: { steps: readonly ProgressStep[]; meta?: Readonly<Record<number, string>> }) {
  const { c } = useTheme();
  return (
    <View accessibilityRole="list">
      {steps.map((s, i) => {
        const done = s.status === "done";
        const cur = s.status === "current";
        return (
          <View key={s.no} style={styles.row} accessibilityLabel={`Bước ${s.no}: ${s.label}${done ? ", đã xong" : cur ? ", đang xử lý" : ""}`}>
            <View style={styles.rail}>
              <View
                style={[
                  styles.dot,
                  done ? { backgroundColor: c.ok, borderColor: c.ok } : cur ? { backgroundColor: c.pri, borderColor: c.pri } : { backgroundColor: c.sf, borderColor: c.bd },
                ]}
              >
                {done ? <Check size={13} color="#FFFFFF" strokeWidth={3} /> : <Txt v="cap" w={700} style={{ color: cur ? c.onPri : c.tx3, fontSize: 13 }}>{String(s.no)}</Txt>}
              </View>
              {i < steps.length - 1 ? <View style={[styles.line, { backgroundColor: done ? c.ok : c.bd }]} /> : null}
            </View>
            <View style={styles.text}>
              <Txt v="body" w={cur ? 700 : done ? 500 : 400} c={cur ? "pri" : done ? "tx" : "tx3"}>
                {s.label}
              </Txt>
              {meta?.[s.no] ? (
                <Txt v="cap" tn>
                  {meta[s.no]}
                </Txt>
              ) : cur ? (
                <Txt v="cap" c="pri">
                  Đang xử lý
                </Txt>
              ) : null}
            </View>
          </View>
        );
      })}
    </View>
  );
}

const styles = StyleSheet.create({
  row: { flexDirection: "row", gap: SPACE.s12 },
  rail: { alignItems: "center", width: 26 },
  dot: { width: 26, height: 26, borderRadius: 13, borderWidth: 1.5, alignItems: "center", justifyContent: "center" },
  line: { width: 2, flex: 1, minHeight: 14 },
  text: { flex: 1, paddingBottom: SPACE.s12, paddingTop: 2 },
});
