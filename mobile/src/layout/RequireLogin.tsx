import { usePathname, useRouter } from "expo-router";
import type { ReactNode } from "react";
import { Linking } from "react-native";
import { Button } from "@/design/components/Button";
import { Card, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useSession } from "@/features/session/SessionProvider";
import { WEB_PORTAL_URL } from "@/lib/env";
import { ROUTES } from "./routes";

/**
 * Màn của công dân đã đăng nhập. Chưa đăng nhập thì hiện lời mời đăng nhập bằng VNeID (đường duy nhất, ràng buộc 4).
 * Phân quyền thật thực thi ở máy chủ (8.6 F7); đây chỉ là lối vào.
 */
export function RequireLogin({ children }: { children: ReactNode }) {
  const { signedIn, requiresOnboarding } = useSession();
  const router = useRouter();
  const path = usePathname();
  if (!signedIn) {
    return (
      <Card testID="require-login">
        <Stack gap={12}>
          <Txt v="sec">Cần đăng nhập bằng VNeID</Txt>
          <Txt v="body">Mục này hiển thị dữ liệu của chính bạn. Đăng nhập bằng tài khoản định danh điện tử VNeID mức 2 để tiếp tục.</Txt>
          <Button label="Đăng nhập bằng VNeID" onPress={() => router.push(`${ROUTES.login}?quay_lai=${encodeURIComponent(path)}`)} />
        </Stack>
      </Card>
    );
  }
  if (requiresOnboarding) {
    return (
      <Card edge="w" testID="require-onboarding">
        <Stack gap={12}>
          <Txt v="sec">Hoàn tất khai báo lần đầu</Txt>
          <Txt v="body">
            Bạn cần khai số điện thoại nhận thông báo và đồng ý mục đích xử lý dữ liệu trước khi làm thủ tục. Bước này làm trên cổng
            công dân bản web.
          </Txt>
          <Button label="Mở cổng công dân" variant="secondary" onPress={() => void Linking.openURL(`${WEB_PORTAL_URL}/hoan-thien-ho-so`)} />
        </Stack>
      </Card>
    );
  }
  return <>{children}</>;
}
