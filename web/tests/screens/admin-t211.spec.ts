import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";

// T2.11: A-11 Tích hợp hệ thống (hàng đợi lỗi đồng bộ, phiên đồng bộ) và A-06 nối sang. Dữ liệu giả lập (MSW).
// Chạy riêng: pnpm exec playwright test -c tests/screens/admin-t211.config.ts — ảnh vào reports/screens/T2.11/.
// SCREENS_OUT_DIR (cấu hình t213.config.ts) đổi thư mục ảnh để không ghi đè ảnh của task cũ.
const OUT = process.env.SCREENS_OUT_DIR ? resolve(process.env.SCREENS_OUT_DIR, "admin-t211") : resolve(__dirname, "..", "..", "..", "reports", "screens", "T2.11");
mkdirSync(OUT, { recursive: true });

const VIEWPORTS = [
  { name: "1440", width: 1440, height: 900 },
  { name: "1024", width: 1024, height: 900 },
  { name: "768", width: 768, height: 1024 },
] as const;

const ERR = (n: number) => `5e2b0000-0000-4000-8000-${String(n).padStart(12, "0")}`;

interface Shot {
  file: string;
  path: string;
  ready: (page: Page) => Promise<void>;
}

const text = (t: string | RegExp) => async (p: Page) => {
  await expect(p.getByText(t).first()).toBeVisible();
};

const SCREENS: readonly Shot[] = [
  { file: "a11-tich-hop", path: "/admin/tich-hop", ready: text("203-GL-2026") },
  { file: "a11-loi-lech-chu", path: `/admin/tich-hop?loi=${ERR(1)}`, ready: text("Công dân giả lập D1") },
  { file: "a11-loi-chon-don-vi", path: `/admin/tich-hop?ma_loi=e_addr_unresolved&loi=${ERR(4)}`, ready: text("Chọn phường, xã hiện hành — chỉ trong danh sách ứng viên") },
  { file: "a06-the-ilis", path: "/admin/thua-dat", ready: text("Xem hàng đợi lỗi đồng bộ →") },
];

const STATES: readonly { name: string; query: string; ready: (p: Page) => Promise<void> }[] = [
  { name: "dang-tai", query: "msw=loading", ready: async (p) => void (await expect(p.locator("[aria-busy=true]").first()).toBeVisible()) },
  { name: "rong", query: "msw=empty", ready: text("Hàng đợi lỗi đồng bộ đang trống") },
  { name: "loi", query: "msw=error", ready: text(/Thử lại/) },
  { name: "khong-quyen", query: "msw=forbidden", ready: text(/không có quyền/i) },
];

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

async function axe(page: Page): Promise<void> {
  const result = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
  const bad = result.violations
    .filter((v) => v.impact === "serious" || v.impact === "critical")
    .map((v) => `${v.id} (${v.impact}): ${v.nodes.map((n) => n.target.join(" ")).slice(0, 3).join(" | ")}`);
  expect(bad, bad.join("\n")).toEqual([]);
}

for (const vp of VIEWPORTS) {
  test.describe(`T2.11 ${vp.name}px`, () => {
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

test.describe("T2.11 trạng thái @1440", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const st of STATES) {
    test(`a11 ${st.name}`, async ({ page }) => {
      await page.goto(`/admin/tich-hop?${st.query}`);
      await st.ready(page);
      await shoot(page, `a11-${st.name}-1440`);
    });
  }
  test("quản trị hệ thống: thấy đầu nối, không thấy hàng đợi lỗi", async ({ page }) => {
    await page.goto("/admin/tich-hop?msw_role=system_admin");
    await text(/Bạn không có quyền xem hàng đợi lỗi đồng bộ/)(page);
    await expect(page.getByText("203-GL-2026")).toHaveCount(0);
    await shoot(page, "a11-quan-tri-he-thong-1440");
  });
  test("lỗi Kho bạc: gán thủ công vô hiệu kèm lý do", async ({ page }) => {
    await page.goto(`/admin/tich-hop?ma_loi=e_treasury_ref&loi=${ERR(5)}`);
    await text(/Gán thủ công khoản nộp tiền làm ở màn Tài chính và đặt cọc/)(page);
    await shoot(page, "a11-loi-kho-bac-1440");
  });
  test("bản ghi đã xử lý", async ({ page }) => {
    await page.goto(`/admin/tich-hop?trang_thai=resolved&loi=${ERR(6)}`);
    await text("Quyết định đã ghi")(page);
    await shoot(page, "a11-da-xu-ly-1440");
  });
});

test.describe("T2.11 thao tác @1440", () => {
  test.use({ viewport: { width: 1440, height: 900 } });

  test("quyết định lệch chủ: ghi chú bắt buộc, sau đó đang chờ ghi mốc, không mã giả", async ({ page }) => {
    await page.goto(`/admin/tich-hop?loi=${ERR(1)}`);
    const submit = page.getByRole("button", { name: "Ghi quyết định xử lý" });
    await expect(submit).toBeEnabled();
    await page.getByLabel(/Lấy theo VNPT iLIS/).check();
    await submit.click();
    await expect(page.getByRole("alert").filter({ hasText: /tối thiểu 10 ký tự/ })).toBeVisible();
    await shoot(page, "a11-quyet-dinh-thieu-ghi-chu-1440");
    await page.getByLabel(/Ghi chú căn cứ/).fill("Đã đối chiếu hồ sơ thừa kế, hồ sơ địa chính trên iLIS đúng.");
    await page.getByLabel(/Mở lại giao dịch thửa đất/).check();
    await submit.click();
    await text("Đã ghi quyết định xử lý")(page);
    await expect(page.getByText("Đang chờ ghi mốc").first()).toBeVisible();
    expect(await page.locator("body").innerText()).not.toMatch(/0x[0-9a-f]{8,}/i);
    await shoot(page, "a11-quyet-dinh-ket-qua-1440");
  });

  test("chạy đồng bộ thủ công", async ({ page }) => {
    await page.goto("/admin/tich-hop");
    await text("203-GL-2026")(page);
    await page.getByRole("button", { name: "Chạy đồng bộ thủ công" }).click();
    const dialog = page.getByRole("dialog");
    await expect(dialog.getByText("VNPT iLIS — thay đổi")).toBeVisible();
    await shoot(page, "a11-chay-dong-bo-hop-thoai-1440");
    await axe(page);
    await dialog.getByRole("button", { name: "Chạy đồng bộ" }).click();
    await expect(dialog.getByText("Đã tạo phiên đồng bộ")).toBeVisible();
    await shoot(page, "a11-chay-dong-bo-ket-qua-1440");
  });

  test("A-06 dẫn sang hàng đợi lọc theo iLIS", async ({ page }) => {
    await page.goto("/admin/thua-dat?msw_role=verification_officer");
    await page.getByRole("link", { name: /Xem hàng đợi lỗi đồng bộ/ }).click();
    await expect(page).toHaveURL(/\/admin\/tich-hop\?dau_noi=ilis/);
    await text("203-GL-2026")(page);
  });
});

test.describe("T2.11 axe", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const s of SCREENS) {
    test(`axe ${s.file}`, async ({ page }) => {
      await page.goto(s.path);
      await s.ready(page);
      await axe(page);
    });
  }
});
