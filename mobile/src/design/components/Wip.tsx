import { Sparkles } from "lucide-react-native";
import { StyleSheet, View } from "react-native";
import { useTheme } from "../theme";
import { RADIUS, SPACE } from "../tokens";
import { WipBadge } from "./Badge";
import { Txt } from "./Txt";

/** Câu bắt buộc của dòng phạm vi (8.7a quy tắc 4). */
export const WIP_SCOPE_TEXT = "Ngoài phạm vi giai đoạn 1.";

/**
 * Khối "đang phát triển" (.wip, QĐ-2): nền --bg, viền nét đứt, không bóng, không thao tác được, không con số,
 * không hạ opacity lên chữ (8.7a).
 */
export function WipBlock({ title, text }: { title: string; text: string }) {
  const { c } = useTheme();
  return (
    <View
      pointerEvents="none"
      accessible
      accessibilityLabel={`${title}. Đang phát triển. ${text} ${WIP_SCOPE_TEXT}`}
      testID="wip-block"
      style={[styles.wip, { backgroundColor: c.bg, borderColor: c.bd2 }]}
    >
      <View style={styles.head}>
        <View style={{ opacity: 0.55 }}>
          <Sparkles size={18} color={c.tx3} />
        </View>
        <Txt v="field" c="tx3" style={{ flex: 1 }}>
          {title}
        </Txt>
        <WipBadge />
      </View>
      <Txt v="cap" c="tx3">
        {text}
      </Txt>
      <Txt v="cap" c="tx3">
        {WIP_SCOPE_TEXT}
      </Txt>
    </View>
  );
}

const styles = StyleSheet.create({
  wip: { borderWidth: 1, borderStyle: "dashed", borderRadius: RADIUS.card, padding: SPACE.s16, gap: SPACE.s8 },
  head: { flexDirection: "row", alignItems: "center", gap: SPACE.s8 },
});
