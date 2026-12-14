import type { ReactNode } from "react";
import { ScrollView, StyleSheet, View } from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import { useTheme } from "@/design/theme";
import { SPACE } from "@/design/tokens";
import { AppBar } from "./AppBar";
import type { TabKey } from "./routes";
import { TabBar } from "./TabBar";

interface ScreenProps {
  title: string;
  subtitle?: string;
  back?: boolean;
  monoTitle?: boolean;
  /** Tab đang chọn; null thì không có thanh tab (màn đăng nhập). */
  tab: TabKey | null;
  /** Vùng hành động dính dưới (nút chính của màn). */
  footer?: ReactNode;
  /** Thành phần ngay dưới thanh trên (tab ngang, ô tìm kiếm) không cuộn theo nội dung. */
  header?: ReactNode;
  /** false: nội dung tự quản lý cuộn (bản đồ). */
  scroll?: boolean;
  headerRight?: ReactNode;
  children: ReactNode;
  testID?: string;
}

/** Khung chung của một màn: thanh trên, nội dung cuộn, nút dính dưới, thanh 5 tab. */
export function Screen({ title, subtitle, back, monoTitle, tab, footer, header, scroll = true, headerRight, children, testID }: ScreenProps) {
  const { c } = useTheme();
  return (
    <SafeAreaView edges={["top", "left", "right"]} style={[styles.root, { backgroundColor: c.sf }]} testID={testID}>
      <AppBar title={title} subtitle={subtitle} back={back} monoTitle={monoTitle} right={headerRight} />
      {header}
      <View style={[styles.body, { backgroundColor: c.bg }]}>
        {scroll ? (
          <ScrollView contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
            {children}
          </ScrollView>
        ) : (
          children
        )}
      </View>
      {footer ? <View style={[styles.footer, { backgroundColor: c.sf, borderTopColor: c.bd }]}>{footer}</View> : null}
      {tab !== null ? <TabBar active={tab} /> : null}
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  root: { flex: 1 },
  body: { flex: 1 },
  content: { padding: SPACE.s16, gap: SPACE.s16, paddingBottom: SPACE.s32 },
  footer: { padding: SPACE.s12, paddingHorizontal: SPACE.s16, borderTopWidth: 1 },
});
