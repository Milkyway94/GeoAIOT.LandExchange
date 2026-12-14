import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { buildLogoutUrl, officerOidcConfig } from "@/features/admin/auth/oidc";
import { clearTokens, installOfficerAuth, loadTokens, logoutOfficer, saveTokens } from "@/features/admin/auth/session";
import { AdminSidebar } from "@/layout/AdminSidebar";
import { mockOfficer } from "@/mocks/fixtures";
import { server } from "@/mocks/node";

vi.mock("next/navigation", () => ({
  usePathname: () => "/admin",
}));

const ISSUER = "http://localhost:8180/realms/officers";
const ORIGIN = window.location.origin;

function seedSession(): void {
  saveTokens({ accessToken: "at-gia-lap", refreshToken: "rt-gia-lap", idToken: "idt-gia-lap", expiresAt: Date.now() + 600_000 });
  window.sessionStorage.setItem("san_officer_pending_login", JSON.stringify({ state: "s", verifier: "v", returnTo: "/admin" }));
}

/** Ghi lại lời gọi POST /admin/auth/logout (QT-SS10, T3.9) kèm Authorization và thân để kiểm token và refresh_token. */
function recordSessionCalls(opts: { status?: number } = {}) {
  const calls: { method: string; path: string; auth: string | null; body: string }[] = [];
  server.use(
    http.post("*/api/v1/admin/auth/logout", async ({ request }) => {
      calls.push({ method: "POST", path: new URL(request.url).pathname, auth: request.headers.get("Authorization"), body: await request.text() });
      if (opts.status && opts.status !== 204) {
        return HttpResponse.json({ error: { code: opts.status === 401 ? "AUTH_TOKEN_INVALID" : "SERVICE_UNAVAILABLE", message: "x", request_id: "r", occurred_at: "2026-12-08T00:00:00Z" } }, { status: opts.status });
      }
      return new HttpResponse(null, { status: 204 });
    }),
  );
  return calls;
}

beforeEach(() => {
  clearTokens();
  window.sessionStorage.clear();
});

afterEach(() => {
  vi.unstubAllEnvs();
});

describe("buildLogoutUrl (QT-VR5)", () => {
  it("end-session Keycloak với id_token_hint và post_logout_redirect_uri = <origin>/admin khớp tuyệt đối", () => {
    vi.stubEnv("NEXT_PUBLIC_OFFICER_OIDC_ISSUER", `${ISSUER}/`);
    const cfg = officerOidcConfig("https://quantri.example.vn");
    expect(cfg).not.toBeNull();
    const url = new URL(buildLogoutUrl(cfg!, "idt-1"));
    expect(`${url.origin}${url.pathname}`).toBe(`${ISSUER}/protocol/openid-connect/logout`);
    expect(url.searchParams.get("post_logout_redirect_uri")).toBe("https://quantri.example.vn/admin");
    expect(url.searchParams.get("id_token_hint")).toBe("idt-1");
    expect(url.searchParams.get("client_id")).toBe("officer-portal");
  });

  it("không có id_token thì không gửi id_token_hint rỗng", () => {
    vi.stubEnv("NEXT_PUBLIC_OFFICER_OIDC_ISSUER", ISSUER);
    const url = new URL(buildLogoutUrl(officerOidcConfig(ORIGIN)!, null));
    expect(url.searchParams.has("id_token_hint")).toBe(false);
  });
});

describe("logoutOfficer (T2.13i, đổi sang POST /admin/auth/logout ở T3.10)", () => {
  it("gọi POST /admin/auth/logout mang token và refresh_token, xoá phiên trình duyệt, rồi chuyển tới end-session", async () => {
    vi.stubEnv("NEXT_PUBLIC_OFFICER_OIDC_ISSUER", ISSUER);
    installOfficerAuth();
    seedSession();
    const calls = recordSessionCalls();
    const navigate = vi.fn();

    const target = await logoutOfficer(navigate);

    expect(calls.map((c) => `${c.method} ${c.path}`)).toEqual(["POST /api/v1/admin/auth/logout"]);
    expect(calls[0]?.auth).toBe("Bearer at-gia-lap");
    expect(JSON.parse(calls[0]?.body ?? "")).toEqual({ refresh_token: "rt-gia-lap" });
    expect(loadTokens()).toBeNull();
    expect(window.sessionStorage.getItem("san_officer_tokens")).toBeNull();
    expect(window.sessionStorage.getItem("san_officer_pending_login")).toBeNull();
    const url = new URL(target);
    expect(url.searchParams.get("id_token_hint")).toBe("idt-gia-lap");
    expect(url.searchParams.get("post_logout_redirect_uri")).toBe(`${ORIGIN}/admin`);
    expect(navigate).toHaveBeenCalledWith(target);
  });

  it("không giữ refresh token thì thân rỗng", async () => {
    vi.stubEnv("NEXT_PUBLIC_OFFICER_OIDC_ISSUER", ISSUER);
    installOfficerAuth();
    saveTokens({ accessToken: "at-gia-lap", refreshToken: null, idToken: null, expiresAt: Date.now() + 600_000 });
    const calls = recordSessionCalls();
    await logoutOfficer(vi.fn());
    expect(JSON.parse(calls[0]?.body || "{}")).toEqual({});
  });

  it.each([401, 503])("API trả %i vẫn xoá phiên và đăng xuất tiếp", async (status) => {
    vi.stubEnv("NEXT_PUBLIC_OFFICER_OIDC_ISSUER", ISSUER);
    seedSession();
    const calls = recordSessionCalls({ status });
    const navigate = vi.fn();

    const target = await logoutOfficer(navigate);

    expect(calls.map((c) => c.method)).toEqual(["POST"]);
    expect(loadTokens()).toBeNull();
    expect(target.startsWith(`${ISSUER}/protocol/openid-connect/logout?`)).toBe(true);
    expect(navigate).toHaveBeenCalledTimes(1);
  });

  it("chưa cấu hình issuer thì chỉ quay về /admin", async () => {
    vi.stubEnv("NEXT_PUBLIC_OFFICER_OIDC_ISSUER", "");
    seedSession();
    recordSessionCalls();
    const navigate = vi.fn();
    expect(await logoutOfficer(navigate)).toBe("/admin");
    expect(navigate).toHaveBeenCalledWith("/admin");
    expect(loadTokens()).toBeNull();
  });
});

describe("Nút Đăng xuất ở khối người dùng (T2.13i)", () => {
  it("chưa có thông tin cán bộ thì không hiện nút", () => {
    render(<AdminSidebar officer={undefined} />);
    expect(screen.queryByRole("button", { name: "Đăng xuất" })).toBeNull();
  });

  it("có cán bộ: nút có mặt, bấm thì thu hồi phiên và chuyển tới end-session", async () => {
    vi.stubEnv("NEXT_PUBLIC_OFFICER_OIDC_ISSUER", ISSUER);
    seedSession();
    const calls = recordSessionCalls();
    const assign = vi.fn();
    const original = window.location;
    Object.defineProperty(window, "location", { configurable: true, value: { ...original, origin: original.origin, assign } });
    try {
      render(<AdminSidebar officer={mockOfficer("system_admin")} />);
      const button = screen.getByRole("button", { name: "Đăng xuất" });
      fireEvent.click(button);
      await waitFor(() => expect(assign).toHaveBeenCalledTimes(1));
      expect(button).toBeDisabled();
      const url = new URL(String(assign.mock.calls[0]?.[0]));
      expect(url.searchParams.get("post_logout_redirect_uri")).toBe(`${original.origin}/admin`);
      expect(url.searchParams.get("id_token_hint")).toBe("idt-gia-lap");
      expect(calls.map((c) => c.path)).toEqual(["/api/v1/admin/auth/logout"]);
      expect(loadTokens()).toBeNull();
    } finally {
      Object.defineProperty(window, "location", { configurable: true, value: original });
    }
  });
});
