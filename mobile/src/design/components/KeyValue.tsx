import { StyleSheet, View } from "react-native";
import { SPACE } from "../tokens";
import { Txt } from "./Txt";

export interface KV {
  label: string;
  value: string;
  tn?: boolean;
  mono?: boolean;
}

/** Danh sách khoá–giá trị .lb/.vl xếp hai cột; không dùng một thẻ cho mỗi trường (8.5). */
export function KeyValueGrid({ items }: { items: readonly KV[] }) {
  return (
    <View style={styles.grid}>
      {items.map((it) => (
        <View key={it.label} style={styles.cell}>
          <Txt v="lb">{it.label}</Txt>
          <Txt v="vl" tn={it.tn} mono={it.mono}>
            {it.value}
          </Txt>
        </View>
      ))}
    </View>
  );
}

/** Một dòng nhãn bên trái, giá trị số bên phải (bảng phí, thuế). */
export function AmountRow({ label, value, strong, sub }: { label: string; value: string; strong?: boolean; sub?: string }) {
  return (
    <View style={styles.row}>
      <View style={{ flex: 1, gap: 2 }}>
        <Txt v={strong ? "field" : "body"} c={strong ? "tx" : "tx2"}>
          {label}
        </Txt>
        {sub ? <Txt v="cap">{sub}</Txt> : null}
      </View>
      <Txt v={strong ? "field" : "vl"} tn align="right">
        {value}
      </Txt>
    </View>
  );
}

const styles = StyleSheet.create({
  grid: { flexDirection: "row", flexWrap: "wrap", rowGap: SPACE.s12 },
  cell: { width: "50%", paddingRight: SPACE.s8 },
  row: { flexDirection: "row", alignItems: "flex-start", gap: SPACE.s12, paddingVertical: 6 },
});
