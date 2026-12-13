import { describe, expect, it } from "vitest";
import { ApiError } from "@/api/errors";
import { safeReturnPath } from "@/features/citizen/session/session";
import {
  outcomeOf,
  rejectedKind,
  signatureInvalidText,
  signingFailureText,
  type SigningRequest,
} from "@/features/signing/remoteSigning";
import { isSameOriginRequest, isSecureRequest, publicOrigin, publicUrl } from "@/lib/publicOrigin";

const ORIGIN = "http://localhost:3000";

describe("G-VR4-DOTSEG: QT-VR4 kiểm trên đường dẫn đã chuẩn hoá", () => {
  it.each([
    "/.//evil.example",
    "/..//evil.example",
    "/./..//evil.example/x",
    "/a/..//evil.example",
    "/a/b/../..//evil.example",
    "/%2e//evil.example",
    "/%2e%2e//evil.example",
    "/%2E%2E//evil.example",
    "/.%2e//evil.example",
    "/%2F%2Fevil.example",
    "/%2f%2fevil.example",
    "/%5Cevil.example",
    "/%252F%252Fevil.example",
    "/%25252F%25252Fevil.example",
    "/%2e%2e%2F%2Fevil.example",
    "/%252e%252e%252F%252Fevil.example",
    "/x/%2e%2e/%2e%2e//evil.example",
    "/%2e%2e/dang-nhap",
    "/a/../dang-nhap/xu-ly",
    "/%64ang-nhap",
    "/%2564ang-nhap",
    "/%",
    "/%E0%A4%A",
  ])("%s → /tong-quan", (value) => {
    expect(safeReturnPath(value, ORIGIN)).toBe("/tong-quan");
  });

  it("trả đường dẫn đã chuẩn hoá, không trả chuỗi gốc", () => {
    expect(safeReturnPath("/ho-so/./GL-HS-0001", ORIGIN)).toBe("/ho-so/GL-HS-0001");
    expect(safeReturnPath("/tin/x/../abc?tab=gia#khoi", ORIGIN)).toBe("/tin/abc?tab=gia#khoi");
    expect(safeReturnPath("/../ho-so", ORIGIN)).toBe("/ho-so");
  });

  it("vẫn nhận đường dẫn nội bộ thường và mã hoá hợp lệ", () => {
    expect(safeReturnPath("/ho-so/GL-HS-0001", ORIGIN)).toBe("/ho-so/GL-HS-0001");
    expect(safeReturnPath("/tim-kiem?q=%C4%91%E1%BA%A5t", ORIGIN)).toBe("/tim-kiem?q=%C4%91%E1%BA%A5t");
    expect(safeReturnPath("/dang-nhap-khac", ORIGIN)).toBe("/dang-nhap-khac");
  });

  it("không đích nào nhận được bắt đầu bằng // hay chứa \\ sau khi giải mã", () => {
    const samples = ["/.//a", "/..//a", "/%2F/a", "/%252F/a", "/a/..//b", "/./%2e/%2F%2Fa", "/ok/path"];
    for (const s of samples) {
      const r = safeReturnPath(s, ORIGIN);
      const decoded = decodeURIComponent(decodeURIComponent(r));
      expect(decoded.startsWith("//")).toBe(false);
      expect(decoded.includes("\\")).toBe(false);
      expect(new URL(r, ORIGIN).origin).toBe(ORIGIN);
    }
  });
});

function req(over: Partial<SigningRequest>): SigningRequest {
  return {
    id: "00000000-0000-4000-8000-000000000001",
    status: "rejected",
    action_code: "case.submit",
    target_type: "case",
    target_id: "c1",
    signed_digest: "0".repeat(64),
    expires_at: "2026-12-13T03:05:00Z",
    created_at: "2026-12-13T03:00:00Z",
    ...over,
  } as SigningRequest;
}

describe("G-SR-UNVERIFIABLE: yêu cầu ký rejected theo status_reason (QT-SR6, QT-SR10)", () => {
  it.each([
    ["declined_by_signer", "declined"],
    ["provider_rejected", "provider_rejected"],
    ["provider_mismatch", "provider_mismatch"],
    ["signer_identity_unverifiable", "identity_unverifiable"],
    ["signer_mismatch", "signer_mismatch"],
    ["expired_unconfirmed", "expired"],
    ["cancelled_by_relying_party", "expired"],
    ["ma_la", "provider_rejected"],
    [null, "provider_rejected"],
  ] as const)("%s → %s", (reason, kind) => {
    expect(rejectedKind(reason)).toBe(kind);
    expect(() => outcomeOf(req({ status_reason: reason }))).toThrow(expect.objectContaining({ kind }));
  });

  it("T2.13h: provider_mismatch trở về nghĩa thuần (không khớp mã băm, chứng thư của người khác); hướng dẫn số định danh thuộc signer_identity_unverifiable", () => {
    const text = signingFailureText("provider_mismatch", "citizen");
    expect(text).toMatch(/không khớp nội dung cần ký/);
    expect(text).toMatch(/không phải của bạn/);
    expect(text).not.toMatch(/số định danh/);
    expect(text).not.toMatch(/tại quầy/);
    expect(signingFailureText("identity_unverifiable", "citizen")).toMatch(/số định danh \(số căn cước\)/);
    expect(signingFailureText("identity_unverifiable", "citizen")).toMatch(/nộp hồ sơ tại quầy/);
    expect(signingFailureText("provider_mismatch", "officer")).not.toMatch(/tại quầy/);
  });

  it("signer_identity_unverifiable: cùng một câu cho yêu cầu ký và cho 403 khi nộp", () => {
    const viaRequest = signingFailureText("identity_unverifiable", "citizen");
    const viaSubmit = signatureInvalidText(
      new ApiError(403, "x", "AUTH_SIGNATURE_INVALID", undefined, [{ field: "signature", issue: "signer_identity_unverifiable" }]),
      "citizen",
    );
    expect(viaRequest).toBe(viaSubmit);
    expect(viaRequest).toMatch(/không mang số định danh cá nhân/);
    expect(viaRequest).toMatch(/tại quầy/);
  });
});

function src(headers: Record<string, string>, nextUrl = "http://0.0.0.0:3000/dang-nhap") {
  return { headers: new Headers(headers), nextUrl: new URL(nextUrl) };
}

describe("origin công khai khi chạy sau gateway (L11)", () => {
  it("lấy từ X-Forwarded-Proto/Host, không từ địa chỉ Next lắng nghe", () => {
    const s = src({ host: "web:3000", "x-forwarded-host": "san.cantho.gov.vn", "x-forwarded-proto": "https" });
    expect(publicOrigin(s)).toBe("https://san.cantho.gov.vn");
    expect(publicUrl(s, "/dang-nhap").href).toBe("https://san.cantho.gov.vn/dang-nhap");
    expect(isSecureRequest(s)).toBe(true);
  });

  it("không có header chuyển tiếp thì dùng Host; header sai dạng thì về nextUrl", () => {
    expect(publicOrigin(src({ host: "localhost:15485" }))).toBe("http://localhost:15485");
    expect(publicOrigin(src({ "x-forwarded-host": "evil.example/x", host: "bad host" }))).toBe("http://0.0.0.0:3000");
    expect(publicOrigin(src({ "x-forwarded-host": "a.vn, b.vn", "x-forwarded-proto": "https, http" }))).toBe("https://a.vn");
  });

  it("kiểm cùng nguồn theo host trình duyệt gọi tới", () => {
    const s = (origin?: string) =>
      src({ host: "web:3000", "x-forwarded-host": "san.cantho.gov.vn", ...(origin ? { origin } : {}) });
    expect(isSameOriginRequest(s("https://san.cantho.gov.vn"))).toBe(true);
    expect(isSameOriginRequest(s("https://evil.example"))).toBe(false);
    expect(isSameOriginRequest(s("http://0.0.0.0:3000"))).toBe(false);
    expect(isSameOriginRequest(s())).toBe(false);
    expect(isSameOriginRequest(s("null"))).toBe(false);
  });
});
