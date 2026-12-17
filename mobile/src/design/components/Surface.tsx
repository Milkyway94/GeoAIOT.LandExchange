import type { ReactNode } from "react";
import { StyleSheet, View, type StyleProp, type ViewStyle } from "react-native";
import { useTheme } from "../theme";
import { RADIUS, SPACE, toneColors, type Tone } from "../tokens";

interface CardProps {
  children: ReactNode;
  /** Viền trái 3px màu ngữ nghĩa để đánh dấu khối cảnh báo (8.5 .cd biến thể). */
  edge?: Tone;
  /** Nền nhạt theo sắc thái (khối cần làm, khối thông báo chậm). */
  tint?: Tone;
  pad?: number;
  style?: StyleProp<ViewStyle>;
  testID?: string;
  accessibilityLabel?: string;
}

/** Thẻ .cd: nền --sf, viền 1px --bd, bo 10px trên điện thoại, bóng --sh1. Không lồng thẻ trong thẻ. */
export function Card({ children, edge, tint, pad = SPACE.s16, style, testID, accessibilityLabel }: CardProps) {
  const { c, mode } = useTheme();
  const t = tint ? toneColors(c, tint) : null;
  const e = edge ? toneColors(c, edge) : null;
  return (
    <View
      testID={testID}
      accessibilityLabel={accessibilityLabel}
      style={[
        styles.card,
        {
          backgroundColor: t ? t.bg : c.sf,
          borderColor: t ? t.fg : c.bd,
          padding: pad,
          shadowOpacity: mode === "dark" ? 0.3 : 0.05,
        },
        t ? styles.tintBorder : null,
        e ? { borderLeftWidth: 3, borderLeftColor: e.fg } : null,
        style,
      ]}
    >
      {children}
    </View>
  );
}

/** Đường kẻ giữa các dòng trong danh sách (--bd2). */
export function Divider({ inset = 0 }: { inset?: number }) {
  const { c } = useTheme();
  return <View style={{ height: StyleSheet.hairlineWidth * 2, backgroundColor: c.bd2, marginLeft: inset }} />;
}

export function Row({ children, gap = SPACE.s8, style }: { children: ReactNode; gap?: number; style?: StyleProp<ViewStyle> }) {
  return <View style={[{ flexDirection: "row", alignItems: "center", gap }, style]}>{children}</View>;
}

export function Stack({ children, gap = SPACE.s12, style }: { children: ReactNode; gap?: number; style?: StyleProp<ViewStyle> }) {
  return <View style={[{ gap }, style]}>{children}</View>;
}

const styles = StyleSheet.create({
  card: {
    borderWidth: 1,
    borderRadius: RADIUS.card,
    shadowColor: "#000",
    shadowOffset: { width: 0, height: 1 },
    shadowRadius: 2,
    elevation: 1,
  },
  tintBorder: { borderWidth: 1 },
});
