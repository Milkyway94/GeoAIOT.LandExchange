import { readdirSync, readFileSync, statSync } from "node:fs";
import { join, resolve } from "node:path";
import { describe, expect, it } from "vitest";
import { safeReturnPath } from "@/features/login/VneidLoginButton";
import {
  ADMIN_NAV,
  CITIZEN_NAV,
  CITIZEN_TABS,
  canAccess,
  isActive,
  isCitizenProtected,
} from "@/layout/routes";

const srcDir = resolve(__dirname, "..", "..", "src");

function listFiles(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const p = join(dir, name);
    if (statSync(p).isDirectory()) return name === "generated" ? [] : listFiles(p);
    return /\.(tsx?|css)$/.test(name) ? [p] : [];
  });
}

describe("điều hướng theo docs/07", () => {
  it("cổng công dân có đúng 7 mục và thanh tab dưới có đúng 5 tab", () => {
    expect(CITIZEN_NAV.map((n) => n.label)).toEqual([
      "Trang chủ",
      "Tra cứu",
      "Bản đồ",
      "Sổ cái",
      "Thửa đất của tôi",
      "Hồ sơ của tôi",
      "Hướng dẫn",
    ]);
    expect(CITIZEN_TABS.map((t) => t.label)).toEqual(["Trang chủ", "Tra cứu", "Thửa đất", "Hồ sơ", "Tài khoản"]);
  });

  it("cổng quản trị có 11 mục kể cả Cài đặt", () => {
    expect(ADMIN_NAV).toHaveLength(11);
    expect(ADMIN_NAV.at(-1)?.label).toBe("Cài đặt");
  });

  it("system_admin không thấy Hồ sơ giao dịch, Xác thực pháp lý, Tài chính (docs/07 mục 5.2)", () => {
    const blocked = ["/admin/ho-so", "/admin/xac-thuc", "/admin/tai-chinh"];
    for (const href of blocked) {
      const item = ADMIN_NAV.find((i) => i.href === href);
      expect(item && canAccess(["system_admin"], item.roles)).toBe(false);
    }
  });

  it("route cần đăng nhập của công dân; tin tức và mã xác minh là công khai", () => {
    expect(isCitizenProtected("/tong-quan")).toBe(true);
    expect(isCitizenProtected("/ho-so/chon-hinh-thuc")).toBe(true);
    expect(isCitizenProtected("/tin-tuc")).toBe(false);
    expect(isCitizenProtected("/tra-cuu-ma-xac-minh")).toBe(false);
    expect(isCitizenProtected("/")).toBe(false);
  });

  it("mục đang chọn: trang gốc chỉ khớp chính nó", () => {
    expect(isActive("/tra-cuu", "/")).toBe(false);
    expect(isActive("/admin/ho-so", "/admin")).toBe(false);
    expect(isActive("/admin/ho-so/CT-1", "/admin/ho-so")).toBe(true);
  });

  it("tham số quay lại chỉ nhận đường dẫn nội bộ", () => {
    expect(safeReturnPath("/tong-quan")).toBe("/tong-quan");
    expect(safeReturnPath("//evil.example")).toBe("/tong-quan");
    expect(safeReturnPath("https://evil.example")).toBe("/tong-quan");
    expect(safeReturnPath(null)).toBe("/tong-quan");
  });
});

describe("luật cứng trên mã nguồn giao diện", () => {
  const files = listFiles(srcDir);
  // Bỏ chú thích: luật áp cho mã và chuỗi hiển thị, không áp cho lời giải thích trong chú thích.
  const stripComments = (s: string) => s.replace(/\/\*[\s\S]*?\*\//g, "").replace(/^\s*\/\/.*$/gm, "");
  const contents = files.map((f) => ({ f, text: stripComments(readFileSync(f, "utf8")) }));

  it("không có khái niệm cấp huyện (CLAUDE.md ràng buộc 1)", () => {
    const bad = contents.filter(({ text }) => /\bdistrict\b|[Qq]uận\b|[Hh]uyện\b/.test(text)).map((x) => x.f);
    expect(bad).toEqual([]);
  });

  it("không có ô mật khẩu, đăng ký hay OTP ở cổng công dân (ràng buộc 4)", () => {
    const bad = contents
      .filter(({ f }) => !f.includes(`${join("src", "app", "(admin)")}`))
      .filter(({ text }) => /type=["']password["']|Đăng ký tài khoản|Quên mật khẩu|mã OTP/i.test(text))
      .map((x) => x.f);
    expect(bad).toEqual([]);
  });

  it("không dùng glassmorphism hay backdrop blur (8.6 A3)", () => {
    const bad = contents.filter(({ text }) => /backdrop-filter/.test(text)).map((x) => x.f);
    expect(bad).toEqual([]);
  });
});
