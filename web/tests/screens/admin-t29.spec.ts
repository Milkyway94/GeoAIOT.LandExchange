import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";

// T2.9: tám màn cổng cán bộ (A-01..A-06, A-08, A-10). Dữ liệu giả lập (MSW).
// Chạy riêng: pnpm exec playwright test -c tests/screens/admin-t29.config.ts — ảnh vào reports/screens/T2.9/.
// SCREENS_OUT_DIR (cấu hình t213.config.ts) đổi thư mục ảnh để không ghi đè ảnh của task cũ.
const OUT = process.env.SCREENS_OUT_DIR ? resolve(process.env.SCREENS_OUT_DIR, "admin-t29") : resolve(__dirname, "..", "..", "..", "reports", "screens", "T2.9");
mkdirSync(OUT, { recursive: true });

const VIEWPORTS = [
  { name: "1440", width: 1440, height: 900 },
  { name: "1024", width: 1024, height: 900 },
  { name: "768", width: 768, height: 1024 },
] as const;

interface Shot {
  file: string;
  path: string;
  ready: (page: Page) => Promise<void>;
}

const text = (t: string | RegExp) => async (p: Page) => {
  await expect(p.getByText(t).first()).toBeVisible();
};

const SCREENS: readonly Shot[] = [
  { file: "a01-tong-quan", path: "/admin", ready: text("Chưa có nguồn dữ liệu") },
  { file: "a02-ho-so", path: "/admin/ho-so", ready: text("GL-HS-2026-0002") },
  { file: "a03-chi-tiet-ho-so", path: "/admin/ho-so/GL-HS-2026-0001", ready: text("Công dân giả lập A") },
  { file: "a03-chi-tiet-da-ghi-moc", path: "/admin/ho-so/GL-HS-2026-0005", ready: text("Mã giao dịch trên sổ cái") },
  { file: "a04-xac-thuc", path: "/admin/xac-thuc/GL-HS-2026-0001?msw_role=verification_officer", ready: text("3/4 đạt") },
  { file: "a04-xac-thuc-du-dieu-kien", path: "/admin/xac-thuc/GL-HS-2026-0002", ready: text("4/4 đạt") },
  { file: "a05-ngan-chan", path: "/admin/ngan-chan", ready: text("QĐ GL-412/QĐ-THADS") },
  { file: "a06-thua-dat", path: "/admin/thua-dat", ready: text("148-GL-2026") },
  { file: "a08-nguoi-dung", path: "/admin/nguoi-dung?msw_role=system_admin", ready: text("canbo.gialap2") },
  { file: "a10-nhat-ky", path: "/admin/nhat-ky", ready: text("Lớp 2 — Mạng Besu riêng của thành phố") },
];

const STATE_PATHS: readonly { key: string; path: string }[] = [
  { key: "a02", path: "/admin/ho-so" },
  { key: "a03", path: "/admin/ho-so/GL-HS-2026-0001" },
  { key: "a04", path: "/admin/xac-thuc/GL-HS-2026-0001" },
  { key: "a05", path: "/admin/ngan-chan" },
  { key: "a06", path: "/admin/thua-dat" },
  { key: "a08", path: "/admin/nguoi-dung" },
  { key: "a10", path: "/admin/nhat-ky" },
];

const STATES: readonly { name: string; query: string; ready: (p: Page) => Promise<void> }[] = [
  { name: "dang-tai", query: "msw=loading", ready: async (p) => void (await expect(p.locator(".skeleton, [aria-busy=true]").first()).toBeVisible()) },
  { name: "rong", query: "msw=empty", ready: async (p) => void (await expect(p.locator(".state").first()).toBeVisible()) },
  { name: "loi", query: "msw=error", ready: text(/Thử lại/) },
  { name: "khong-quyen", query: "msw=forbidden", ready: text(/không có quyền/i) },
];

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

for (const vp of VIEWPORTS) {
  test.describe(`T2.9 ${vp.name}px`, () => {
    test.use({ viewport: { width: vp.width, height: vp.height } });
    for (const s of SCREENS) {
      test(`${s.file} @${vp.name}`, async ({ page }) => {
        await page.goto(s.path);
        await s.ready(page);
        await shoot(page, `${s.file}-${vp.name}`);
      });
    }
  });
}

test.describe("T2.9 trạng thái @1440", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const sp of STATE_PATHS) {
    for (const st of STATES) {
      test(`${sp.key} ${st.name}`, async ({ page }) => {
        const sep = sp.path.includes("?") ? "&" : "?";
        await page.goto(`${sp.path}${sep}${st.query}`);
        await st.ready(page);
        await shoot(page, `${sp.key}-${st.name}-1440`);
      });
    }
  }
  test("quản trị hệ thống bị chặn ở hồ sơ", async ({ page }) => {
    await page.goto("/admin/ho-so/GL-HS-2026-0001?msw_role=system_admin");
    await text(/không có quyền/i)(page);
    await expect(page.getByText("Công dân giả lập A")).toHaveCount(0);
    await shoot(page, "a03-quan-tri-he-thong-bi-chan-1440");
  });
  test("chưa đăng nhập", async ({ page }) => {
    await page.goto("/admin/ho-so?msw=unauthorized");
    await text("Cần đăng nhập bằng tài khoản cán bộ")(page);
    await expect(page.locator('input[type="password"]')).toHaveCount(0);
    await shoot(page, "a02-chua-dang-nhap-1440");
  });
});

test.describe("T2.9 hộp thoại", () => {
  test.use({ viewport: { width: 1440, height: 900 } });

  test("từ chối: chỉ chọn mẫu kèm căn cứ, không có ô nhập tự do", async ({ page }) => {
    await page.goto("/admin/xac-thuc/GL-HS-2026-0001?msw_role=verification_officer");
    await page.getByRole("button", { name: "Từ chối", exact: true }).click();
    const dialog = page.getByRole("dialog");
    await expect(dialog.getByText("Đất đang có tranh chấp")).toBeVisible();
    await expect(dialog.locator("textarea")).toHaveCount(0);
    await expect(dialog.locator('input[type="text"], input:not([type])')).toHaveCount(0);
    await expect(dialog.getByRole("radio")).toHaveCount(5);
    await shoot(page, "a04-tu-choi-hop-thoai-1440");
    await dialog.getByLabel(/Đất đang có tranh chấp/).check();
    await dialog.getByRole("button", { name: /Ký số và từ chối/ }).click();
    await expect(page.getByText(/Đã từ chối hồ sơ GL-HS-2026-0001/)).toBeVisible();
    await expect(page.getByText(/đang chờ ghi mốc/).first()).toBeVisible();
    await shoot(page, "a04-tu-choi-ket-qua-1440");
  });

  test("duyệt bị vô hiệu khi còn khoản kiểm thủ công", async ({ page }) => {
    await page.goto("/admin/xac-thuc/GL-HS-2026-0001?msw_role=verification_officer");
    await expect(page.getByRole("button", { name: "Duyệt hồ sơ" })).toBeDisabled();
  });

  test("yêu cầu bổ sung và ghi nhận ngăn chặn", async ({ page }) => {
    await page.goto("/admin/xac-thuc/GL-HS-2026-0002");
    await page.getByRole("button", { name: "Yêu cầu bổ sung" }).click();
    await expect(page.getByRole("dialog").getByText("Giấy chứng nhận quyền sử dụng đất (bản scan)")).toBeVisible();
    await shoot(page, "a04-bo-sung-hop-thoai-1440");
    await page.goto("/admin/ngan-chan");
    await page.getByRole("button", { name: "Nhập từ văn bản giấy" }).click();
    await expect(page.getByRole("dialog").getByText(/bắt buộc với nguồn nhập tay/)).toBeVisible();
    await shoot(page, "a05-ghi-nhan-hop-thoai-1440");
  });
});

test.describe("T2.9 axe", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const s of SCREENS) {
    test(`axe ${s.file}`, async ({ page }) => {
      await page.goto(s.path);
      await s.ready(page);
      const result = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
      const bad = result.violations
        .filter((v) => v.impact === "serious" || v.impact === "critical")
        .map((v) => `${v.id} (${v.impact}): ${v.nodes.map((n) => n.target.join(" ")).slice(0, 3).join(" | ")}`);
      expect(bad, bad.join("\n")).toEqual([]);
    });
  }
  test("axe hộp thoại từ chối", async ({ page }) => {
    await page.goto("/admin/xac-thuc/GL-HS-2026-0001?msw_role=verification_officer");
    await page.getByRole("button", { name: "Từ chối", exact: true }).click();
    await expect(page.getByRole("dialog").getByText("Đất đang có tranh chấp")).toBeVisible();
    const result = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa"]).analyze();
    const bad = result.violations.filter((v) => v.impact === "serious" || v.impact === "critical").map((v) => v.id);
    expect(bad).toEqual([]);
  });
});
