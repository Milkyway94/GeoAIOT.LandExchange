import type { Metadata, Viewport } from "next";
import type { ReactNode } from "react";
// Phông Be Vietnam Pro tự host qua @fontsource (8.3): bốn cân nặng dùng trong thiết kế, có tập ký tự tiếng Việt.
import "@fontsource/be-vietnam-pro/400.css";
import "@fontsource/be-vietnam-pro/500.css";
import "@fontsource/be-vietnam-pro/600.css";
import "@fontsource/be-vietnam-pro/700.css";
import "@/design/tokens.css";
import "@/design/base.css";
import "@/design/components.css";
import "@/layout/citizen.css";
import "@/layout/admin.css";
import "@/features/home/home.css";
import "@/features/admin-dashboard/admin-dashboard.css";
import "@/features/public/public.css";
import "@/features/public/search/search.css";
import "@/features/public/listing/listing.css";
import "@/features/public/map/map.css";
import "@/features/public/land-price/land-price.css";
import "@/features/public/news/content.css";
import "@/features/cases/cases.css";
import "@/features/login/login.css";
import { readRuntimeConfig } from "@/lib/runtimeConfig";
import { Providers } from "./providers";
import { RuntimeConfigProvider } from "./RuntimeConfigProvider";

// Dựng động mỗi request để cấu hình bản triển khai (src/lib/runtimeConfig.ts) đọc process.env lúc chạy, không nhúng
// giá trị lúc build vào trang dựng sẵn (task T4.20: một ảnh web cho mọi bản triển khai).
export const dynamic = "force-dynamic";

export const metadata: Metadata = {
  title: {
    default: "Sàn giao dịch đất đai TP. Cần Thơ",
    template: "%s — Sàn giao dịch đất đai TP. Cần Thơ",
  },
  description: "Sàn giao dịch quyền sử dụng đất do Sở Nông nghiệp và Môi trường TP. Cần Thơ vận hành.",
};

export const viewport: Viewport = {
  width: "device-width",
  initialScale: 1,
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="vi" data-theme="light">
      <body data-theme="light">
        <RuntimeConfigProvider config={readRuntimeConfig(process.env)}>
          <Providers>{children}</Providers>
        </RuntimeConfigProvider>
      </body>
    </html>
  );
}
