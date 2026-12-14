import { useQuery } from "@tanstack/react-query";
import { useRouter } from "expo-router";
import { CircleAlert, CircleCheck, CircleX } from "lucide-react-native";
import { StyleSheet, View } from "react-native";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/land-parcel-service";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { KeyValueGrid } from "@/design/components/KeyValue";
import { MockNote } from "@/design/components/MockNote";
import { QueryBlock } from "@/design/components/States";
import { Card, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { RADIUS, SPACE } from "@/design/tokens";
import { ROUTES } from "@/layout/routes";
import { RequireLogin } from "@/layout/RequireLogin";
import { Screen } from "@/layout/Screen";
import { formatArea, formatDateTime, formatInt, formatPriceShort } from "@/lib/format";
import { ilisSyncNotice, parcelChecks, submitGate, tradeStatusView, type CheckLine } from "./parcelView";

type MyParcel = components["schemas"]["MyParcel"];

function CheckIcon({ ok }: { ok: CheckLine["ok"] }) {
  const { c } = useTheme();
  if (ok === true) return <CircleCheck size={16} color={c.ok} />;
  if (ok === "warn") return <CircleAlert size={16} color={c.warn} />;
  return <CircleX size={16} color={c.err} />;
}

function ParcelBlock({ p }: { p: MyParcel }) {
  const router = useRouter();
  const view = tradeStatusView(p.trade_status);
  const gate = submitGate(p);
  const edge = view.accent === "warn" ? "w" : view.accent === "info" ? "i" : view.accent === "err" ? "e" : undefined;
  return (
    <Card edge={edge} testID={`parcel-${p.parcel_code}`}>
      <Stack gap={10}>
        <Row style={{ justifyContent: "space-between", flexWrap: "wrap" }} gap={8}>
          <Txt v="field" mono>
            {p.parcel_code}
          </Txt>
          <Badge tone={view.tone} label={view.label} />
        </Row>
        <Txt v="body">{p.address_text ?? p.admin_unit?.name ?? ""}</Txt>
        <KeyValueGrid
          items={[
            { label: "Diện tích", value: formatArea(p.area_m2), tn: true },
            { label: "Loại đất", value: p.land_type?.name ?? p.land_type?.code ?? "—" },
          ]}
        />
        <Stack gap={6}>
          {parcelChecks(p).map((l) => (
            <Row key={l.text} gap={8} style={{ alignItems: "flex-start" }}>
              <View style={{ paddingTop: 2 }}>
                <CheckIcon ok={l.ok} />
              </View>
              <View style={{ flex: 1 }}>
                <Txt v="body" c={l.ok === true ? "tx2" : "tx"}>
                  {l.text}
                </Txt>
                {l.detail ? <Txt v="cap">{l.detail}</Txt> : null}
              </View>
            </Row>
          ))}
        </Stack>
        {p.reference_price?.total_vnd !== undefined ? (
          <Row style={{ justifyContent: "space-between" }}>
            <Txt v="lb">Giá tham chiếu nhà nước</Txt>
            <Txt v="vl" tn>
              {formatPriceShort(p.reference_price.total_vnd)}
            </Txt>
          </Row>
        ) : null}
        {p.open_case?.case_code ? (
          <Stack gap={8}>
            <Txt v="body" c="info">
              Hồ sơ {p.open_case.case_code} đang xử lý
              {p.open_case.citizen_action_required ? " · cần bạn bổ sung" : ""}
            </Txt>
            <Button label="Mở hồ sơ" variant="secondary" compact onPress={() => router.push(ROUTES.caseDetail(p.open_case?.case_code ?? ""))} />
          </Stack>
        ) : gate.allowed ? (
          <Button
            label="Nộp hồ sơ giao dịch"
            compact
            onPress={() => router.push(`${ROUTES.submit}?thua=${encodeURIComponent(p.parcel_code)}`)}
            testID={`submit-${p.parcel_code}`}
          />
        ) : (
          <Txt v="cap" c="warn">
            {gate.reason}
          </Txt>
        )}
      </Stack>
    </Card>
  );
}

/** M-07 Thửa đất của tôi (C-08): GET /me/parcels — bản sao từ iLIS, sàn không ghi đè (ràng buộc 3). */
export function MyParcelsScreen() {
  const { c } = useTheme();
  const q = useQuery({ queryKey: ["me-parcels"], queryFn: () => unwrap(api.landParcel.GET("/me/parcels", { params: { query: { page_size: 50 } } })) });
  const notice = ilisSyncNotice(q.data?.meta);
  return (
    <Screen
      title="Thửa đất của tôi"
      subtitle={notice?.kind === "synced" ? `Đồng bộ ${formatDateTime(notice.syncedAt)}` : undefined}
      tab="parcels"
      testID="screen-parcels"
    >
      <RequireLogin>
        <QueryBlock
          query={q}
          blockName="Thửa đất của tôi"
          isEmpty={(d) => (d.data ?? []).length === 0}
          empty={{ title: "Chưa có thửa đất đứng tên bạn", reason: "Danh sách lấy từ hệ thống đăng ký đất đai theo số định danh của bạn trên VNeID." }}
        >
          {(d) => {
            const rows = d.data ?? [];
            const tradable = d.meta?.summary?.tradable ?? rows.filter((p) => p.trade_status === "tradable").length;
            return (
              <Stack gap={12}>
                {notice?.kind === "stale" ? (
                  <Card edge="w">
                    <Txt v="body" c="tx">
                      Hệ thống đăng ký đất đai tạm thời không kết nối được. Đây là bản sao lưu trên sàn
                      {notice.syncedAt ? `, đồng bộ lần cuối ${formatDateTime(notice.syncedAt)}` : ""}.
                    </Txt>
                  </Card>
                ) : null}
                <View style={[styles.summary, { borderColor: c.bd, backgroundColor: c.sf }]}>
                  <View style={styles.sumCell}>
                    <Txt v="lb">Tổng số thửa</Txt>
                    <Txt v="title" tn>
                      {formatInt(d.meta?.total_items ?? rows.length)}
                    </Txt>
                  </View>
                  <View style={[styles.sumCell, { borderLeftWidth: 1, borderLeftColor: c.bd2 }]}>
                    <Txt v="lb">Giao dịch được</Txt>
                    <Txt v="title" c="ok" tn>
                      {formatInt(tradable)}
                    </Txt>
                  </View>
                  <View style={{ justifyContent: "center", paddingRight: SPACE.s12 }}>
                    <MockNote />
                  </View>
                </View>
                {rows.map((p) => (
                  <ParcelBlock key={p.id} p={p} />
                ))}
              </Stack>
            );
          }}
        </QueryBlock>
      </RequireLogin>
    </Screen>
  );
}

const styles = StyleSheet.create({
  summary: { flexDirection: "row", borderWidth: 1, borderRadius: RADIUS.card, paddingVertical: SPACE.s12 },
  sumCell: { flex: 1, paddingHorizontal: SPACE.s16, gap: 2 },
});
