import { StyleSheet, View } from "react-native";
import { useTheme } from "../theme";
import { RADIUS, toneColors, type Tone } from "../tokens";
import { Txt } from "./Txt";

/** Nhãn trạng thái .bd: luôn có chữ, màu chỉ là dấu hiệu bổ trợ (8.5, 8.8). */
export function Badge({ tone, label, testID }: { tone: Tone; label: string; testID?: string }) {
  const { c } = useTheme();
  const { fg, bg } = toneColors(c, tone);
  return (
    <View testID={testID} style={[styles.bd, { backgroundColor: bg }, tone === "n" ? { borderWidth: 1, borderColor: c.bd2 } : null]}>
      {tone === "n" ? <View style={[styles.ring, { borderColor: fg }]} /> : null}
      <Txt v="cap" w={600} style={{ color: fg }}>
        {label}
      </Txt>
    </View>
  );
}

/** Nhãn "Đang phát triển" (.bd.bd-n) — nội dung cố định (8.7a quy tắc 2). */
export function WipBadge() {
  return <Badge tone="n" label="Đang phát triển" />;
}

const styles = StyleSheet.create({
  bd: {
    flexDirection: "row",
    alignItems: "center",
    alignSelf: "flex-start",
    gap: 5,
    paddingVertical: 3,
    paddingHorizontal: 10,
    borderRadius: RADIUS.badge,
  },
  ring: { width: 6, height: 6, borderRadius: 3, borderWidth: 1.5 },
});
