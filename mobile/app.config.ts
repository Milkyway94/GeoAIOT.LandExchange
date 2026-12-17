// Cấu hình Expo theo bản triển khai (docs/10 mục 10.8, NB-01, NB-04): cùng mã nguồn, khác biến môi trường lúc build.
// Giá trị riêng địa phương không viết ở đây; đặt qua EXPO_PUBLIC_* (đọc lại trong src/lib/locality.ts) và APP_* (chỉ dùng
// lúc build). Mẫu biến: env/trien-khai-mau.env. Chưa đặt thì dùng tên trung tính.
import type { ConfigContext, ExpoConfig } from "expo/config";

// Trình nạp cấu hình Expo không đọc được tệp TS khác, nên hai giá trị dưới đây lặp lại src/lib/locality.ts
// (DEFAULT_APP_SCHEME, parseScheme); tests/locality.test.tsx kiểm hai bên khớp. CẦN CHỐT: CC-228.
// Mặc định trung tính, không mang tên địa phương (docs/10 mục 10.8.5); lược đồ thật của mỗi bản triển khai đặt qua
// EXPO_PUBLIC_APP_SCHEME trong env/<bản>.env.
export const DEFAULT_APP_SCHEME = "sangdd";
const SCHEME_RE = /^[a-z][a-z0-9+.-]*$/;

export function parseScheme(value: string | undefined): string {
  const v = value?.trim().toLowerCase();
  return v && SCHEME_RE.test(v) ? v : DEFAULT_APP_SCHEME;
}

function clean(value: string | undefined): string | null {
  const v = value?.trim();
  return v ? v : null;
}

export default ({ config }: ConfigContext): ExpoConfig => {
  // Đọc qua biến trung gian: bộ chuyển mã của Expo chỉ nhúng sẵn dạng process.env.EXPO_PUBLIC_X, ở đây cần giá trị lúc nạp cấu hình.
  const env = process.env;
  const locality = clean(env.EXPO_PUBLIC_LOCALITY_NAME);
  const scheme = parseScheme(env.EXPO_PUBLIC_APP_SCHEME);
  // CẦN CHỐT: CC-231 — tên gói, định danh ứng dụng trên hai cửa hàng của từng bản triển khai.
  const bundleId = clean(env.APP_BUNDLE_ID) ?? "vn.gov.sangddd";
  return {
    ...config,
    name: locality ? `Sàn GDĐĐ ${locality}` : "Sàn GDĐĐ",
    slug: clean(env.APP_SLUG) ?? "san-gddd",
    version: "0.1.0",
    orientation: "portrait",
    icon: "./assets/icon.png",
    userInterfaceStyle: "automatic",
    ios: {
      supportsTablet: false,
      bundleIdentifier: bundleId,
    },
    android: {
      adaptiveIcon: {
        backgroundColor: "#164E63",
        foregroundImage: "./assets/android-icon-foreground.png",
        backgroundImage: "./assets/android-icon-background.png",
        monochromeImage: "./assets/android-icon-monochrome.png",
      },
      predictiveBackGestureEnabled: false,
      package: bundleId,
    },
    web: {
      favicon: "./assets/favicon.png",
      bundler: "metro",
      output: "single",
    },
    plugins: ["expo-router", "expo-web-browser", "expo-font"],
    scheme,
    experiments: {
      typedRoutes: false,
    },
  };
};
