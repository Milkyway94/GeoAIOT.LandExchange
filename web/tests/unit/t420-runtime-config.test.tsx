import { render, screen } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { RuntimeConfigProvider } from "@/app/RuntimeConfigProvider";
import { OfficerLoginButton } from "@/features/admin/auth/OfficerLoginButton";
import { officerOidcConfig } from "@/features/admin/auth/oidc";
import { LoginPage } from "@/features/login/LoginPage";
import { getRuntimeConfig, readRuntimeConfig, resetRuntimeConfig, type RuntimeConfig } from "@/lib/runtimeConfig";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ push: vi.fn(), replace: vi.fn(), prefetch: vi.fn() }),
  useSearchParams: () => new URLSearchParams(),
  usePathname: () => "/dang-nhap",
}));

afterEach(() => {
  vi.unstubAllEnvs();
  resetRuntimeConfig();
});

const EMPTY: RuntimeConfig = {
  tileUrl: "",
  adminPortalUrl: "",
  officerOidcIssuer: "",
  officerOidcClientId: "",
  mapStyleUrl: "",
  localityName: "",
  registryOfficeName: "",
  supportHotline: "",
  supportAddress: "",
  legacyProvinces: "",
  mapInitialView: "",
  mapInitialBounds: "",
  explorerBaseUrl: "",
};

describe("readRuntimeConfig (T4.20)", () => {
  it("đọc đúng năm biến công khai, cắt khoảng trắng", () => {
    const cfg = readRuntimeConfig({
      TILE_URL: " https://a.example.vn/api/v1/tiles ",
      ADMIN_PORTAL_URL: "https://qt.a.example.vn/admin",
      OFFICER_OIDC_ISSUER: "https://qt.a.example.vn/realms/officers",
      OFFICER_OIDC_CLIENT_ID: "officer-portal",
      MAP_STYLE_URL: "",
      EXPLORER_BASE_URL: " https://explorer.exchange.geoaiot.vn ",
    });
    expect(cfg).toEqual({
      ...EMPTY,
      tileUrl: "https://a.example.vn/api/v1/tiles",
      adminPortalUrl: "https://qt.a.example.vn/admin",
      officerOidcIssuer: "https://qt.a.example.vn/realms/officers",
      officerOidcClientId: "officer-portal",
      mapStyleUrl: "",
      explorerBaseUrl: "https://explorer.exchange.geoaiot.vn",
    });
  });

  it("không đặt biến nào thì mọi khoá rỗng", () => {
    expect(readRuntimeConfig({})).toEqual(EMPTY);
  });

  it("không mang theo biến nào ngoài danh sách công khai", () => {
    const cfg = readRuntimeConfig({ DATABASE_PASSWORD: "bi-mat", API_INTERNAL_URL: "http://gateway:9080" });
    expect(Object.values(cfg)).not.toContain("bi-mat");
    expect(Object.keys(cfg).sort()).toEqual(Object.keys(EMPTY).sort());
  });

  it("bỏ qua biến NEXT_PUBLIC_* cũ (đã chuyển sang đọc lúc chạy)", () => {
    expect(readRuntimeConfig({ NEXT_PUBLIC_TILE_URL: "https://cu.example.vn/tiles" }).tileUrl).toBe("");
  });
});

describe("getRuntimeConfig (T4.20)", () => {
  it("chưa có provider thì đọc process.env lúc gọi, không phải lúc nạp mô-đun", () => {
    vi.stubEnv("TILE_URL", "https://mot.example.vn/tiles");
    expect(getRuntimeConfig().tileUrl).toBe("https://mot.example.vn/tiles");
    vi.stubEnv("TILE_URL", "https://hai.example.vn/tiles");
    expect(getRuntimeConfig().tileUrl).toBe("https://hai.example.vn/tiles");
  });

  it("provider ghi giá trị máy chủ truyền xuống, ưu tiên hơn process.env", () => {
    vi.stubEnv("OFFICER_OIDC_ISSUER", "https://env.example.vn/realms/officers");
    const cfg = { ...EMPTY, officerOidcIssuer: "https://qt.b.example.vn/realms/officers/" };
    render(
      <RuntimeConfigProvider config={cfg}>
        <span>con</span>
      </RuntimeConfigProvider>,
    );
    expect(screen.getByText("con")).toBeTruthy();
    expect(officerOidcConfig("https://qt.b.example.vn")).toEqual({
      issuer: "https://qt.b.example.vn/realms/officers",
      clientId: "officer-portal",
      redirectUri: "https://qt.b.example.vn/admin",
    });
  });

  it("hai bộ cấu hình cho ra hai liên kết cổng quản trị khác nhau trên cùng mã", () => {
    vi.stubEnv("NEXT_PUBLIC_PORTAL", "citizen");
    const first = render(
      <RuntimeConfigProvider config={{ ...EMPTY, adminPortalUrl: "https://qt.a.example.vn/admin" }}>
        <LoginPage>
          <span />
        </LoginPage>
      </RuntimeConfigProvider>,
    );
    expect(screen.getByRole("link", { name: "cổng quản trị nội bộ" }).getAttribute("href")).toBe("https://qt.a.example.vn/admin");
    first.unmount();
    render(
      <RuntimeConfigProvider config={{ ...EMPTY, adminPortalUrl: "https://qt.b.example.vn/admin" }}>
        <LoginPage>
          <span />
        </LoginPage>
      </RuntimeConfigProvider>,
    );
    expect(screen.getByRole("link", { name: "cổng quản trị nội bộ" }).getAttribute("href")).toBe("https://qt.b.example.vn/admin");
  });

  it("nút đăng nhập cán bộ theo issuer lúc chạy", () => {
    const off = render(
      <RuntimeConfigProvider config={EMPTY}>
        <OfficerLoginButton />
      </RuntimeConfigProvider>,
    );
    expect(screen.getByText(/chưa cấu hình địa chỉ đăng nhập/)).toBeTruthy();
    off.unmount();
    render(
      <RuntimeConfigProvider config={{ ...EMPTY, officerOidcIssuer: "https://qt.a.example.vn/realms/officers" }}>
        <OfficerLoginButton />
      </RuntimeConfigProvider>,
    );
    expect(screen.getByRole("button", { name: "Đăng nhập cổng quản trị" })).toBeTruthy();
  });
});
