import { render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { adminPortalHref } from "@/features/login/adminPortalLink";
import { LoginPage } from "@/features/login/LoginPage";
import NotFound from "@/app/not-found";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
  usePathname: () => "/dang-nhap",
}));

afterEach(() => {
  vi.unstubAllEnvs();
});

describe("adminPortalHref (T2.13g)", () => {
  it("bản citizen chưa đặt biến thì ẩn liên kết", () => {
    expect(adminPortalHref("citizen", undefined)).toBeNull();
    expect(adminPortalHref("citizen", "  ")).toBeNull();
  });

  it("bản citizen dùng origin cổng quản trị đã cấu hình", () => {
    expect(adminPortalHref("citizen", "https://quantri.example.vn/admin")).toBe("https://quantri.example.vn/admin");
  });

  it("bỏ qua giá trị không phải URL http(s) tuyệt đối", () => {
    expect(adminPortalHref("citizen", "/admin")).toBeNull();
    expect(adminPortalHref("citizen", "javascript:alert(1)")).toBeNull();
    expect(adminPortalHref("all", "khong-phai-url")).toBe("/admin");
  });

  it("máy phát triển (cả hai vùng) dùng /admin cùng origin", () => {
    expect(adminPortalHref("all", undefined)).toBe("/admin");
  });
});

describe("LoginPage — lối vào cán bộ (T2.13g)", () => {
  // children thay khối VNeID để không cần QueryClient; phần đang kiểm là ghi chú lối vào cán bộ.
  it("citizen-web chưa đặt NEXT_PUBLIC_ADMIN_PORTAL_URL: không có liên kết nào tới /admin", () => {
    vi.stubEnv("NEXT_PUBLIC_PORTAL", "citizen");
    vi.stubEnv("NEXT_PUBLIC_ADMIN_PORTAL_URL", "");
    const { container } = render(<LoginPage><span /></LoginPage>);
    expect(screen.queryByText("cổng quản trị nội bộ")).toBeNull();
    const hrefs = Array.from(container.querySelectorAll("a")).map((a) => a.getAttribute("href") ?? "");
    expect(hrefs.some((h) => h === "/admin" || h.startsWith("/admin/"))).toBe(false);
  });

  it("citizen-web có NEXT_PUBLIC_ADMIN_PORTAL_URL: thẻ <a> trỏ origin cổng quản trị", () => {
    vi.stubEnv("NEXT_PUBLIC_PORTAL", "citizen");
    vi.stubEnv("NEXT_PUBLIC_ADMIN_PORTAL_URL", "https://quantri.example.vn/admin");
    render(<LoginPage><span /></LoginPage>);
    const link = screen.getByRole("link", { name: "cổng quản trị nội bộ" });
    expect(link.getAttribute("href")).toBe("https://quantri.example.vn/admin");
  });

  it("máy phát triển: liên kết /admin như artboard", () => {
    vi.stubEnv("NEXT_PUBLIC_PORTAL", "");
    vi.stubEnv("NEXT_PUBLIC_ADMIN_PORTAL_URL", "");
    render(<LoginPage><span /></LoginPage>);
    expect(screen.getByRole("link", { name: "cổng quản trị nội bộ" }).getAttribute("href")).toBe("/admin");
  });
});

describe("Trang 404 theo đơn vị triển khai (T2.13g)", () => {
  it("admin-web quay về /admin, không về trang chủ công dân", () => {
    vi.stubEnv("NEXT_PUBLIC_PORTAL", "admin");
    render(<NotFound />);
    expect(screen.getByRole("link", { name: "Về trang chủ" }).getAttribute("href")).toBe("/admin");
  });

  it("citizen-web quay về /", () => {
    vi.stubEnv("NEXT_PUBLIC_PORTAL", "citizen");
    render(<NotFound />);
    expect(screen.getByRole("link", { name: "Về trang chủ" }).getAttribute("href")).toBe("/");
  });
});
