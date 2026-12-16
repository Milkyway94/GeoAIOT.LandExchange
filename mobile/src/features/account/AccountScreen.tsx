import { useQuery } from "@tanstack/react-query";
import { useRouter } from "expo-router";
import { ChevronRight, Lock } from "lucide-react-native";
import { useState } from "react";
import { Pressable, StyleSheet, View } from "react-native";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/identity-service";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { MockNote } from "@/design/components/MockNote";
import { QueryBlock } from "@/design/components/States";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { TOUCH_MIN } from "@/design/tokens";
import { useSession } from "@/features/session/SessionProvider";
import { ROUTES } from "@/layout/routes";
import { RequireLogin } from "@/layout/RequireLogin";
import { Screen } from "@/layout/Screen";
import { formatDateTime, unitName } from "@/lib/format";
import { MyDataSection } from "./AccountData";
import { CHANNEL_LABEL } from "./accountView";
import { platformName } from "@/lib/locality";

type Citizen = components["schemas"]["Citizen"];

function initials(name: string): string {
  const parts = name.trim().split(/\s+/);
  const a = parts[0]?.[0] ?? "";
  const b = parts.length > 1 ? (parts[parts.length - 1]?.[0] ?? "") : "";
  return (a + b).toUpperCase();
}

function NavRow({ label, sub, onPress, testID }: { label: string; sub?: string; onPress: () => void; testID?: string }) {
  const { c } = useTheme();
  return (
    <Pressable accessibilityRole="link" onPress={onPress} style={({ pressed }) => [styles.nav, pressed && { backgroundColor: c.bg }]} testID={testID}>
      <Stack gap={2} style={{ flex: 1 }}>
        <Txt v="body" w={600} c="tx">
          {label}
        </Txt>
        {sub ? <Txt v="cap">{sub}</Txt> : null}
      </Stack>
      <ChevronRight size={18} color={c.tx3} />
    </Pressable>
  );
}

function RoRow({ label, value }: { label: string; value: string }) {
  const { c } = useTheme();
  return (
    <Row style={{ justifyContent: "space-between", paddingVertical: 6 }} gap={8}>
      <Txt v="lb">{label}</Txt>
      <Row gap={4}>
        <Txt v="vl" tn>
          {value}
        </Txt>
        <Lock size={12} color={c.tx3} />
      </Row>
    </Row>
  );
}

function Profile({ me }: { me: Citizen }) {
  const { c } = useTheme();
  const lv2 = me.identity_level === "level_2";
  return (
    <>
      <Card>
        <Row gap={12}>
          <View style={[styles.avatar, { backgroundColor: c.pril }]}>
            <Txt v="sec" c="pri">
              {initials(me.full_name)}
            </Txt>
          </View>
          <Stack gap={4} style={{ flex: 1 }}>
            <Txt v="title">{me.full_name}</Txt>
            <Txt v="cap">{unitName(me.residence_admin_unit)}</Txt>
            <Badge tone={lv2 ? "ok" : "w"} label={lv2 ? "Đã xác thực qua VNeID mức 2" : "VNeID mức 1 — chưa ký số được"} />
          </Stack>
        </Row>
      </Card>
      <Card testID="identity">
        <Stack gap={4}>
          <Row style={{ justifyContent: "space-between" }}>
            <Txt v="sec">Thông tin định danh</Txt>
            <Badge tone="i" label="Từ VNeID" />
          </Row>
          {/* Số định danh chỉ hiện dạng che từ máy chủ, không lưu trên máy (luật riêng của ứng dụng). */}
          <RoRow label="Số định danh cá nhân" value={me.national_id_masked} />
          <RoRow label="Họ và tên" value={me.full_name} />
          <RoRow label="Ngày sinh" value={me.date_of_birth_masked ?? "—"} />
          <RoRow label="Nơi thường trú" value={unitName(me.residence_admin_unit)} />
          <Txt v="cap">Các trường này do Cơ sở dữ liệu quốc gia về dân cư cung cấp, sàn không sửa được. Nếu sai, bạn cần chỉnh trên ứng dụng VNeID.</Txt>
        </Stack>
      </Card>
      <Card>
        <Stack gap={4}>
          <Txt v="sec">Thông tin liên hệ</Txt>
          <Txt v="cap">Dùng để nhận thông báo về hồ sơ</Txt>
          <Row style={{ justifyContent: "space-between", paddingVertical: 6 }}>
            <Txt v="lb">Số điện thoại</Txt>
            <Txt v="vl" tn>
              {me.phone_masked ?? "Chưa khai"}
            </Txt>
          </Row>
          <Row style={{ justifyContent: "space-between", paddingVertical: 6 }}>
            <Txt v="lb">Thư điện tử</Txt>
            <Txt v="vl">{me.email_masked ?? "Chưa khai"}</Txt>
          </Row>
          <Row style={{ justifyContent: "space-between", paddingVertical: 6 }}>
            <Txt v="lb">Cách nhận thông báo</Txt>
            <Txt v="vl">{(me.notification_channels ?? []).map((ch) => CHANNEL_LABEL[ch]).join(", ") || "—"}</Txt>
          </Row>
        </Stack>
      </Card>
    </>
  );
}

function Delegations() {
  const q = useQuery({ queryKey: ["me-delegations"], queryFn: () => unwrap(api.identity.GET("/me/delegations")) });
  const rows = q.data?.data ?? [];
  const granted = rows.filter((r) => r.direction === "granted" && r.status === "active").length;
  const received = rows.filter((r) => r.direction !== "granted" && r.status === "active").length;
  return (
    <Card>
      <Stack gap={6}>
        <Txt v="sec">Uỷ quyền</Txt>
        <Txt v="cap">Cho phép người khác thay bạn làm thủ tục. Cần văn bản uỷ quyền có công chứng hoặc chứng thực.</Txt>
        <QueryBlock query={q} blockName="Uỷ quyền">
          {() => (
            <Stack gap={4}>
              <Row style={{ justifyContent: "space-between" }}>
                <Txt v="body" c="tx">
                  Người được tôi uỷ quyền
                </Txt>
                <Txt v="vl" tn>
                  {granted === 0 ? "Chưa có" : String(granted)}
                </Txt>
              </Row>
              <Row style={{ justifyContent: "space-between" }}>
                <Txt v="body" c="tx">
                  Tôi được người khác uỷ quyền
                </Txt>
                <Txt v="vl" tn>
                  {received === 0 ? "Chưa có" : `${received} văn bản còn hiệu lực`}
                </Txt>
              </Row>
            </Stack>
          )}
        </QueryBlock>
      </Stack>
    </Card>
  );
}

function Activity() {
  const [showSessions, setShowSessions] = useState(false);
  const saved = useQuery({ queryKey: ["saved-listings"], queryFn: () => unwrap(api.transaction.GET("/me/saved-listings", { params: { query: { page_size: 1 } } })) });
  const sessions = useQuery({ queryKey: ["me-sessions"], queryFn: () => unwrap(api.identity.GET("/me/sessions")) });
  return (
    <Card>
      <Stack gap={4}>
        <Txt v="sec">Hoạt động và bảo mật</Txt>
        <Row style={{ justifyContent: "space-between", paddingVertical: 6 }}>
          <Txt v="body" c="tx">
            Tin đã lưu
          </Txt>
          <Txt v="vl" tn>
            {saved.data?.meta ? String(saved.data.meta.total_items) : "—"}
          </Txt>
        </Row>
        <NavRow
          label="Phiên đăng nhập"
          sub={sessions.data ? `${sessions.data.data.length} thiết bị đang đăng nhập` : undefined}
          onPress={() => setShowSessions((v) => !v)}
          testID="sessions-toggle"
        />
        {showSessions
          ? (sessions.data?.data ?? []).map((x) => (
              <Stack key={x.sid} gap={2} style={{ paddingVertical: 4 }}>
                <Row gap={8}>
                  <Txt v="body" c="tx">
                    {x.device_label ?? "Thiết bị không xác định"}
                  </Txt>
                  {x.is_current ? <Badge tone="ok" label="Phiên này" /> : null}
                </Row>
                <Txt v="cap" tn>
                  Bắt đầu {formatDateTime(x.started_at)}
                  {x.client_ip_masked ? ` · IP ${x.client_ip_masked}` : ""}
                </Txt>
              </Stack>
            ))
          : null}
        <Txt v="cap">Bạn đăng nhập bằng VNeID; sàn không có mật khẩu riêng.</Txt>
      </Stack>
    </Card>
  );
}

/** M-14 Tài khoản (C-15): thông tin định danh chỉ đọc từ VNeID, dữ liệu của tôi, uỷ quyền, phiên đăng nhập. */
export function AccountScreen() {
  const router = useRouter();
  const { signedIn, logout } = useSession();
  const [busy, setBusy] = useState(false);
  const me = useQuery({ queryKey: ["me"], queryFn: () => unwrap(api.identity.GET("/me")), enabled: signedIn });
  return (
    <Screen title="Tài khoản" tab="account" testID="screen-account">
      <RequireLogin>
        <MockNote />
        <QueryBlock query={me} blockName="Thông tin tài khoản">
          {(d) => (d.data ? <Profile me={d.data} /> : null)}
        </QueryBlock>
        <MyDataSection />
        <Delegations />
        <Activity />
      </RequireLogin>
      <Card>
        <NavRow label="Hướng dẫn và thủ tục" onPress={() => router.push(ROUTES.guide)} testID="nav-guide" />
        <Divider />
        <NavRow label="Phản ánh và khiếu nại" onPress={() => router.push(ROUTES.complaints)} testID="nav-complaints" />
        <Divider />
        <NavRow label="Điều khoản và chính sách" onPress={() => router.push(ROUTES.legal)} testID="nav-legal" />
      </Card>
      {signedIn ? (
        <Button
          label={busy ? "Đang đăng xuất…" : "Đăng xuất"}
          variant="secondary"
          loading={busy}
          onPress={() => {
            setBusy(true);
            void logout().finally(() => setBusy(false));
          }}
          testID="logout"
        />
      ) : null}
      <Stack gap={2} style={{ alignItems: "center", paddingVertical: 8 }}>
        <Txt v="cap">{platformName()}</Txt>
        <Txt v="cap" tn>
          Phiên bản 0.1.0 · Sở Nông nghiệp và Môi trường
        </Txt>
      </Stack>
    </Screen>
  );
}

const styles = StyleSheet.create({
  nav: { flexDirection: "row", alignItems: "center", minHeight: TOUCH_MIN, paddingVertical: 8, gap: 8 },
  avatar: { width: 52, height: 52, borderRadius: 26, alignItems: "center", justifyContent: "center" },
});
