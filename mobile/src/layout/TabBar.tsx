import { useQuery } from "@tanstack/react-query";
import { useRouter } from "expo-router";
import { FileText, House, Map, Search, UserRound } from "lucide-react-native";
import { Pressable, StyleSheet, View } from "react-native";
import { useSafeAreaInsets } from "react-native-safe-area-context";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { RADIUS, TOUCH_MIN } from "@/design/tokens";
import { useSession } from "@/features/session/SessionProvider";
import { TABS, type TabKey } from "./routes";

const ICONS = { home: House, search: Search, parcels: Map, cases: FileText, account: UserRound } as const;

/** Số hồ sơ đang chờ công dân làm việc (citizen_action_required) — dấu hiệu .tabb trên tab Hồ sơ. */
function useActionCount(enabled: boolean): number {
  const q = useQuery({
    queryKey: ["cases", "action-count"],
    queryFn: () => unwrap(api.transaction.GET("/cases", { params: { query: { page_size: 50 } } })),
    enabled,
  });
  return (q.data?.data ?? []).filter((x) => x.citizen_action_required).length;
}

/** Thanh 5 tab dưới (.tab, .tabi, .tabb — 8.5). Vùng chạm mỗi tab tối thiểu 44px. */
export function TabBar({ active }: { active: TabKey | null }) {
  const { c } = useTheme();
  const router = useRouter();
  const insets = useSafeAreaInsets();
  const { signedIn } = useSession();
  const actions = useActionCount(signedIn);
  return (
    <View
      accessibilityRole="tablist"
      style={[styles.bar, { backgroundColor: c.sf, borderTopColor: c.bd, paddingBottom: Math.max(insets.bottom, 8) }]}
    >
      {TABS.map((t) => {
        const on = t.key === active;
        const Icon = ICONS[t.key];
        const badge = t.key === "cases" && actions > 0 ? actions : 0;
        return (
          <Pressable
            key={t.key}
            testID={`tab-${t.key}`}
            accessibilityRole="tab"
            accessibilityState={{ selected: on }}
            accessibilityLabel={badge ? `${t.label}, ${badge} việc cần làm` : t.label}
            onPress={() => router.navigate(t.href)}
            style={styles.tab}
          >
            <View style={[styles.tabi, on ? { backgroundColor: c.pril } : null]}>
              <Icon size={21} color={on ? c.pri : c.tx3} strokeWidth={on ? 2.2 : 2} />
              {badge ? (
                <View testID="tab-badge" style={[styles.tabb, { backgroundColor: c.err, borderColor: c.sf }]}>
                  <Txt v="cap" w={700} style={styles.tabbText}>
                    {String(badge)}
                  </Txt>
                </View>
              ) : null}
            </View>
            <Txt v="cap" w={on ? 700 : 500} style={{ color: on ? c.pri : c.tx3, fontSize: 13, lineHeight: 15 }} numberOfLines={1}>
              {t.label}
            </Txt>
          </Pressable>
        );
      })}
    </View>
  );
}

const styles = StyleSheet.create({
  bar: { flexDirection: "row", borderTopWidth: 1, paddingTop: 8 },
  tab: { flex: 1, alignItems: "center", gap: 5, minHeight: TOUCH_MIN + 10 },
  tabi: { width: 54, height: 30, borderRadius: RADIUS.tabi, alignItems: "center", justifyContent: "center" },
  tabb: {
    position: "absolute",
    top: -2,
    right: 4,
    minWidth: 20,
    height: 20,
    paddingHorizontal: 4,
    borderRadius: 10,
    borderWidth: 2,
    alignItems: "center",
    justifyContent: "center",
  },
  tabbText: { color: "#FFFFFF", fontSize: 13, lineHeight: 15 },
});
