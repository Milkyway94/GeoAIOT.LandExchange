import { useMutation } from "@tanstack/react-query";
import { useLocalSearchParams, useRouter } from "expo-router";
import { ChevronRight, Fingerprint, Info } from "lucide-react-native";
import { Pressable, StyleSheet, View } from "react-native";
import { ApiError } from "@/api/errors";
import { Card, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { RADIUS, SPACE } from "@/design/tokens";
import { useSession } from "@/features/session/SessionProvider";
import { LoginCancelled, LoginStateMismatch } from "@/features/session/vneid";
import { ROUTES, safeReturnRoute } from "@/layout/routes";
import { Screen } from "@/layout/Screen";
import { LOCALITY, operatorName } from "@/lib/locality";

function loginErrorText(err: unknown): string {
  if (err instanceof LoginCancelled || err instanceof LoginStateMismatch) return err.message;
  if (err instanceof ApiError && err.code === "AUTH_IDENTITY_LEVEL_INSUFFICIENT") {
    return "Thao tác này cần tài khoản định danh điện tử VNeID mức 2.";
  }
  return "Hệ thống định danh VNeID chưa phản hồi. Đây là lỗi của hệ thống định danh, không phải của tài khoản bạn. Vui lòng thử lại sau ít phút.";
}

/**
 * M-02 Đăng nhập (C-05). Chỉ một đường: VNeID (CLAUDE.md ràng buộc 4, D-08). Artboard M-Login có thêm "Chữ ký số /
 * USB Token" và "Cổng Dịch vụ công quốc gia" — không dựng, vì trái ràng buộc 4 (ghi ở báo cáo T4.6, lệch artboard).
 */
export function LoginScreen() {
  const { c } = useTheme();
  const router = useRouter();
  const { quay_lai } = useLocalSearchParams<{ quay_lai?: string }>();
  const { login } = useSession();
  const m = useMutation({
    mutationFn: login,
    onSuccess: () => router.replace(safeReturnRoute(quay_lai)),
  });

  return (
    <Screen title="Đăng nhập" tab={null} back testID="screen-login">
      <Stack gap={8}>
        <Txt v="hero" accessibilityRole="header">
          Cổng giao dịch đất đai chính quyền số
        </Txt>
        <Txt v="body">{LOCALITY.localityName ? `${LOCALITY.localityName} · phường, xã` : "Phường, xã"}</Txt>
      </Stack>

      <Stack gap={10}>
        <Txt v="sec">Đăng nhập bằng tài khoản định danh điện tử</Txt>
        <Txt v="body">Cổng dịch vụ công chỉ chấp nhận tài khoản định danh điện tử.</Txt>
        <Pressable
          accessibilityRole="button"
          accessibilityLabel="Đăng nhập bằng VNeID"
          accessibilityState={{ busy: m.isPending }}
          disabled={m.isPending}
          onPress={() => m.mutate()}
          style={({ pressed }) => [styles.method, { borderColor: c.pri, backgroundColor: pressed ? c.pril : c.sf }]}
          testID="login-vneid"
        >
          <View style={[styles.mark, { backgroundColor: c.pri }]}>
            <Fingerprint size={22} color={c.onPri} />
          </View>
          <View style={{ flex: 1 }}>
            <Txt v="field" w={700}>
              VNeID
            </Txt>
            <Txt v="cap">{m.isPending ? "Đang chuyển sang VNeID…" : "Tài khoản định danh mức 2"}</Txt>
          </View>
          <ChevronRight size={20} color={c.tx3} />
        </Pressable>
        {m.isError ? (
          <Card edge="e" testID="login-error">
            <Txt v="body" c="err" accessibilityRole="alert">
              {loginErrorText(m.error)}
            </Txt>
          </Card>
        ) : null}
      </Stack>

      <Card tint="i">
        <Row gap={10} style={{ alignItems: "flex-start" }}>
          <Info size={18} color={c.info} />
          <Stack gap={4} style={{ flex: 1 }}>
            <Txt v="field">Không có đăng nhập bằng mật khẩu</Txt>
            <Txt v="body" c="tx">
              Từ 01/7/2024, cổng dịch vụ công chỉ cho phép đăng nhập bằng tài khoản định danh điện tử.
            </Txt>
          </Stack>
        </Row>
      </Card>

      <Txt v="body">
        Chưa có VNeID mức 2? Mang thẻ Căn cước đến Công an phường, xã nơi cư trú hoặc đăng ký trên ứng dụng VNeID.
      </Txt>

      <Pressable accessibilityRole="link" onPress={() => router.push(ROUTES.guide)} style={{ minHeight: 44, justifyContent: "center" }}>
        <Txt v="body" w={600} c="pri">
          Hướng dẫn giao dịch và thủ tục
        </Txt>
      </Pressable>

      <Txt v="cap" align="center">
        Vận hành bởi {operatorName()}
      </Txt>
    </Screen>
  );
}

const styles = StyleSheet.create({
  method: { flexDirection: "row", alignItems: "center", gap: SPACE.s12, borderWidth: 1.5, borderRadius: RADIUS.card, padding: SPACE.s16, minHeight: 72 },
  mark: { width: 40, height: 40, borderRadius: 8, alignItems: "center", justifyContent: "center" },
});
