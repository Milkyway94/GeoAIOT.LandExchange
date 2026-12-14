import { useRouter } from "expo-router";
import { ArrowLeft, Landmark, Moon, Sun } from "lucide-react-native";
import type { ReactNode } from "react";
import { Pressable, StyleSheet, View } from "react-native";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { SPACE, TOUCH_MIN } from "@/design/tokens";
import { ROUTES } from "./routes";

interface AppBarProps {
  title: string;
  subtitle?: string;
  /** Hiện nút quay lại thay ô biểu tượng hệ thống. */
  back?: boolean;
  /** Dòng chính dùng font đơn cách (mã hồ sơ). */
  monoTitle?: boolean;
  right?: ReactNode;
}

/** Thanh trên cùng (56px, nền --sf, viền dưới). Ô biểu tượng hệ thống là ngoại lệ được phép của 8.1. */
export function AppBar({ title, subtitle, back, monoTitle, right }: AppBarProps) {
  const { c, mode, toggle } = useTheme();
  const router = useRouter();
  const goBack = () => (router.canGoBack() ? router.back() : router.replace(ROUTES.home));
  return (
    <View style={[styles.bar, { backgroundColor: c.sf, borderBottomColor: c.bd }]}>
      {back ? (
        <Pressable accessibilityRole="button" accessibilityLabel="Quay lại" onPress={goBack} style={styles.icon} testID="appbar-back">
          <ArrowLeft size={22} color={c.tx} />
        </Pressable>
      ) : (
        <View style={[styles.brand, { backgroundColor: c.pri }]} accessibilityElementsHidden importantForAccessibility="no-hide-descendants">
          <Landmark size={16} color={c.onPri} />
        </View>
      )}
      <View style={{ flex: 1 }}>
        <Txt v={subtitle ? "field" : "field"} w={700} mono={monoTitle} numberOfLines={1} accessibilityRole="header">
          {title}
        </Txt>
        {subtitle ? (
          <Txt v="cap" numberOfLines={1}>
            {subtitle}
          </Txt>
        ) : null}
      </View>
      {right}
      <Pressable
        accessibilityRole="button"
        accessibilityLabel={mode === "dark" ? "Chuyển sang chế độ sáng" : "Chuyển sang chế độ tối"}
        onPress={toggle}
        style={styles.icon}
        testID="theme-toggle"
      >
        {mode === "dark" ? <Sun size={19} color={c.tx2} /> : <Moon size={19} color={c.tx2} />}
      </Pressable>
    </View>
  );
}

const styles = StyleSheet.create({
  bar: { height: 56, flexDirection: "row", alignItems: "center", gap: SPACE.s12, paddingHorizontal: 14, borderBottomWidth: 1 },
  brand: { width: 32, height: 32, borderRadius: 8, alignItems: "center", justifyContent: "center" },
  icon: { width: TOUCH_MIN, height: TOUCH_MIN, alignItems: "center", justifyContent: "center", borderRadius: 10 },
});
