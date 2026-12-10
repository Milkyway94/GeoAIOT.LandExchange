// Một mã nguồn, hai đơn vị triển khai (đề xuất docs/02): citizen-web và admin-web.
// NEXT_PUBLIC_PORTAL=citizen|admin chọn đơn vị; để trống thì chạy cả hai vùng (máy phát triển).
// Middleware (src/middleware.ts) chặn route của cổng kia khi đã chọn đơn vị.
const portal = process.env.NEXT_PUBLIC_PORTAL ?? "";
if (portal !== "" && portal !== "citizen" && portal !== "admin") {
  throw new Error(`NEXT_PUBLIC_PORTAL không hợp lệ: "${portal}" (chỉ nhận citizen hoặc admin)`);
}

const securityHeaders = [
  { key: "X-Content-Type-Options", value: "nosniff" },
  { key: "X-Frame-Options", value: "DENY" },
  { key: "Referrer-Policy", value: "strict-origin-when-cross-origin" },
  { key: "Permissions-Policy", value: "camera=(), microphone=(), geolocation=()" },
];

/** @type {import('next').NextConfig} */
const nextConfig = {
  reactStrictMode: true,
  poweredByHeader: false,
  distDir: portal ? `.next-${portal}` : ".next",
  output: portal ? "standalone" : undefined,
  devIndicators: { buildActivity: false },
  async headers() {
    return [{ source: "/:path*", headers: securityHeaders }];
  },
};

export default nextConfig;
