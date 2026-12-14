import type { ReactNode } from "react";
import { ActivityIndicator, Pressable, StyleSheet, View, type StyleProp, type ViewStyle } from "react-native";
import { useTheme } from "../theme";
import { BUTTON_HEIGHT, RADIUS, SPACE, TOUCH_MIN } from "../tokens";
import { Txt } from "./Txt";

export type ButtonVariant = "primary" | "secondary";

interface ButtonProps {
  label: string;
  onPress: () => void;
  variant?: ButtonVariant;
  icon?: ReactNode;
  disabled?: boolean;
  loading?: boolean;
  /** Nút gọn (44px) dùng trong dòng; mặc định 50px (.btn). */
  compact?: boolean;
  style?: StyleProp<ViewStyle>;
  accessibilityHint?: string;
  testID?: string;
}

/** Nút trên điện thoại (.btn-p hành động chính, .btn-s hành động phụ). Không có nút không hoạt động (8.6 D5). */
export function Button({ label, onPress, variant = "primary", icon, disabled, loading, compact, style, accessibilityHint, testID }: ButtonProps) {
  const { c } = useTheme();
  const primary = variant === "primary";
  const inactive = disabled || loading;
  return (
    <Pressable
      testID={testID}
      accessibilityRole="button"
      accessibilityLabel={label}
      accessibilityHint={accessibilityHint}
      accessibilityState={{ disabled: Boolean(inactive), busy: Boolean(loading) }}
      disabled={inactive}
      onPress={onPress}
      style={({ pressed }) => [
        styles.btn,
        { height: compact ? TOUCH_MIN : BUTTON_HEIGHT },
        primary
          ? { backgroundColor: pressed ? c.prih : c.pri }
          : { backgroundColor: pressed ? c.pril : c.sf, borderColor: pressed ? c.pri : c.bd, borderWidth: 1 },
        inactive ? { opacity: 0.55 } : null,
        style,
      ]}
    >
      {loading ? <ActivityIndicator color={primary ? c.onPri : c.pri} /> : icon ? <View>{icon}</View> : null}
      <Txt v={compact ? "body" : "field"} w={600} style={{ color: primary ? c.onPri : c.tx2 }}>
        {label}
      </Txt>
    </Pressable>
  );
}

/** Liên kết dạng chữ trong dòng, vùng chạm 44px (8.8). */
export function TextLink({ label, onPress, testID }: { label: string; onPress: () => void; testID?: string }) {
  return (
    <Pressable testID={testID} accessibilityRole="link" onPress={onPress} hitSlop={SPACE.s12} style={styles.link}>
      <Txt v="body" w={600} c="pri">
        {label}
      </Txt>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  btn: {
    flexDirection: "row",
    alignItems: "center",
    justifyContent: "center",
    gap: SPACE.s8,
    borderRadius: RADIUS.card,
    paddingHorizontal: SPACE.s16,
  },
  link: { minHeight: 24, justifyContent: "center" },
});
