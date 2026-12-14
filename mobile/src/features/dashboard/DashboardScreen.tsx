import { useQuery } from "@tanstack/react-query";
import { useRouter } from "expo-router";
import { Pressable, StyleSheet, View } from "react-native";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { MockNote } from "@/design/components/MockNote";
import { QueryBlock } from "@/design/components/States";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { caseStateView } from "@/design/status";
import { useTheme } from "@/design/theme";
import { RADIUS, SPACE } from "@/design/tokens";
import { daysLeft } from "@/features/caseDetail/caseDetailView";
import { useSession } from "@/features/session/SessionProvider";
import { ROUTES } from "@/layout/routes";
import { RequireLogin } from "@/layout/RequireLogin";
import { Screen } from "@/layout/Screen";
import { formatDate, formatInt, formatPriceShort } from "@/lib/format";
import { buildTodos } from "./dashboardView";

type CaseRow = components["schemas"]["CitizenCaseSummary"];

const CLOSED: readonly string[] = ["completed", "rejected", "returned", "cancelled"];

function dueText(iso: string | null): string | null {
  if (!iso) return null;
  const d = daysLeft(iso, new Date());
  if (d === null) return null;
  return d > 0 ? `Hạn ${formatDate(iso)} — còn ${d} ngày` : `Hạn ${formatDate(iso)} — đã quá hạn`;
}

function CaseLine({ c: row }: { c: CaseRow }) {
  const { c } = useTheme();
  const router = useRouter();
  const st = row.state && row.case_type ? caseStateView(row.state, row.case_type) : null;
  return (
    <Pressable
      accessibilityRole="link"
      accessibilityLabel={`Hồ sơ ${row.case_code ?? ""}${st ? `, ${st.label}` : ""}`}
      onPress={() => router.push(ROUTES.caseDetail(row.case_code ?? ""))}
      style={({ pressed }) => [styles.line, { backgroundColor: pressed ? c.pril : "transparent" }]}
      testID={`case-${row.case_code}`}
    >
      <Row style={{ justifyContent: "space-between", flexWrap: "wrap" }} gap={8}>
        <Txt v="field" mono>
          {row.case_code ?? ""}
        </Txt>
        {st ? <Badge tone={st.tone} label={st.label} /> : null}
      </Row>
      <Txt v="cap">
        {row.address_display ?? ""}
        {row.parcel_code ? ` · thửa ${row.parcel_code}` : ""}
      </Txt>
      {row.declared_price_vnd ? (
        <Txt v="body" tn>
          Giá {formatPriceShort(row.declared_price_vnd)}
        </Txt>
      ) : null}
      {row.citizen_action_required ? (
        <Txt v="body" w={600} c="err">
          {row.citizen_action_label ?? "Cần bạn thao tác"}
        </Txt>
      ) : null}
    </Pressable>
  );
}

/** M-06 Hồ sơ của tôi (C-07): GET /cases, /complaints, /me/privacy-requests, /me/saved-listings. */
export function DashboardScreen() {
  const { c } = useTheme();
  const router = useRouter();
  const { citizen, signedIn } = useSession();
  const cases = useQuery({ queryKey: ["cases", "mine"], queryFn: () => unwrap(api.transaction.GET("/cases", { params: { query: { page_size: 20 } } })), enabled: signedIn });
  const complaints = useQuery({ queryKey: ["complaints"], queryFn: () => unwrap(api.transaction.GET("/complaints", {})), enabled: signedIn });
  const privacy = useQuery({ queryKey: ["privacy-requests"], queryFn: () => unwrap(api.identity.GET("/me/privacy-requests", {})), enabled: signedIn });
  const saved = useQuery({ queryKey: ["saved-listings"], queryFn: () => unwrap(api.transaction.GET("/me/saved-listings", {})), enabled: signedIn });

  const todos = buildTodos(cases.data?.data ?? [], complaints.data?.data ?? [], privacy.data?.data ?? []);
  const first = todos[0];

  return (
    <Screen title="Hồ sơ của tôi" tab="cases" testID="screen-dashboard">
      <RequireLogin>
        <Txt v="title">Chào {citizen?.full_name ?? "bạn"}</Txt>
        {first ? (
          <Card tint="w" testID="todo-first">
            <Stack gap={8}>
              <Txt v="cap" w={600} c="warn">
                Bạn có {formatInt(todos.length)} việc cần làm
              </Txt>
              <Txt v="field">{first.title}</Txt>
              <Txt v="body" c="tx">
                {first.detail}
              </Txt>
              {dueText(first.dueAt) ? (
                <Txt v="body" w={600} c="warn" tn>
                  {dueText(first.dueAt)}
                </Txt>
              ) : null}
              <Button label={first.kind === "case" ? "Xem và nộp lại" : "Xem chi tiết"} onPress={() => router.push(first.href.split("#")[0] ?? ROUTES.dashboard)} />
            </Stack>
          </Card>
        ) : null}
        <QueryBlock query={cases} blockName="Hồ sơ của tôi">
          {(d) => {
            const rows = d.data ?? [];
            const open = rows.filter((x) => x.state && !CLOSED.includes(x.state)).length;
            const done = rows.filter((x) => x.state === "completed").length;
            const stats = [
              { label: "Tổng hồ sơ", value: formatInt(d.meta?.total_items ?? rows.length) },
              { label: "Đang xử lý", value: formatInt(open) },
              { label: "Hoàn thành", value: formatInt(done) },
              { label: "Tin đã lưu", value: saved.data ? formatInt(saved.data.meta?.total_items ?? (saved.data.data ?? []).length) : "—" },
            ];
            return (
              <Stack gap={12}>
                <View style={[styles.stats, { borderColor: c.bd, backgroundColor: c.sf }]}>
                  {stats.map((s, i) => (
                    <View key={s.label} style={[styles.stat, i > 0 ? { borderLeftWidth: 1, borderLeftColor: c.bd2 } : null]}>
                      <Txt v="sec" tn>
                        {s.value}
                      </Txt>
                      <Txt v="cap">{s.label}</Txt>
                    </View>
                  ))}
                </View>
                <Row gap={8}>
                  <Txt v="sec">Hồ sơ gần đây</Txt>
                  <MockNote />
                </Row>
                {rows.length === 0 ? (
                  <Txt v="body">Bạn chưa có hồ sơ nào. Vào “Thửa đất” để nộp hồ sơ giao dịch cho thửa đứng tên bạn.</Txt>
                ) : (
                  <Card pad={0}>
                    {rows.map((x, i) => (
                      <View key={x.id ?? x.case_code}>
                        {i > 0 ? <Divider /> : null}
                        <CaseLine c={x} />
                      </View>
                    ))}
                  </Card>
                )}
              </Stack>
            );
          }}
        </QueryBlock>
      </RequireLogin>
    </Screen>
  );
}

const styles = StyleSheet.create({
  stats: { flexDirection: "row", borderWidth: 1, borderRadius: RADIUS.card, paddingVertical: SPACE.s12 },
  stat: { flex: 1, paddingHorizontal: 10, gap: 2 },
  line: { paddingHorizontal: SPACE.s16, paddingVertical: SPACE.s12, gap: 4 },
});
