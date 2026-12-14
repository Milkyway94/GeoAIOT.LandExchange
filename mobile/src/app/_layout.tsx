import {
  BeVietnamPro_400Regular,
  BeVietnamPro_500Medium,
  BeVietnamPro_600SemiBold,
  BeVietnamPro_700Bold,
  useFonts,
} from "@expo-google-fonts/be-vietnam-pro";
import { Stack } from "expo-router";
import { StatusBar } from "expo-status-bar";
import { Providers } from "@/app-shell/Providers";

/** Gốc ứng dụng: nạp Be Vietnam Pro (8.3), dựng các nhà cung cấp, ngăn xếp màn hình không có tiêu đề hệ thống. */
export default function RootLayout() {
  // Chưa nạp xong font thì vẫn dựng giao diện với font hệ thống, không chặn màn hình.
  useFonts({ BeVietnamPro_400Regular, BeVietnamPro_500Medium, BeVietnamPro_600SemiBold, BeVietnamPro_700Bold });
  return (
    <Providers>
      <StatusBar style="dark" />
      <Stack screenOptions={{ headerShown: false, animation: "slide_from_right" }} />
    </Providers>
  );
}
