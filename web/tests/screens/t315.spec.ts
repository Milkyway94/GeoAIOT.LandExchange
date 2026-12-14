import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T3.15: sửa lỗi web sau V3 — L4 (C-19 ở khung hẹp), L2 phần hiển thị (A-03), G-10, G-11 (C-17), G-13 và khoản miễn (C-11).
// Dữ liệu giả lập MSW. Chạy: pnpm exec playwright test -c tests/screens/t315.config.ts — ảnh vào reports/screens/T3.15/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T3.15");
mkdirSync(OUT, { recursive: true });

const T = 30_000;
const WIDTHS = [1440, 390] as const;
const UUID_RE = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i;

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

async function noOverflow(page: Page): Promise<void> {
  const over = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(over).toBeLessThanOrEqual(0);
}

/** C-19 bước 2 với hai người nhận (người khai và một người thêm). */
async function inheritanceStep2(page: Page): Promise<void> {
  await page.goto("/ho-so/tao/thua-ke");
  await page.getByLabel(/Mã thửa di sản/).fill("119-GL-2018", { timeout: T });
  await page.getByLabel(/Số định danh cá nhân của người để lại di sản/).fill("092012345201");
  await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
  await page.getByLabel("Ngày mất").fill("2026-10-14", { timeout: T });
  await page.getByLabel("Nơi thường trú cuối cùng").fill("Phường Ninh Kiều, TP. Cần Thơ (giả lập)");
  await page.getByLabel("Quan hệ của người nhận 1").fill("Con trai");
  await page.getByLabel("Phần của người nhận 1").fill("60");
  await page.getByRole("button", { name: /Thêm người nhận/ }).click();
  await page.getByLabel("Số định danh người nhận 2").fill("092012345133");
  await page.getByLabel("Quan hệ của người nhận 2").fill("Vợ");
  await page.getByLabel("Phần của người nhận 2").fill("40");
}

/** Bấm bằng chuột thật tại tâm ô (không qua DOM): ô phải là phần tử trên cùng ở điểm đó. */
async function mouseToggle(page: Page, label: string): Promise<void> {
  const box = page.getByLabel(label);
  await box.scrollIntoViewIfNeeded();
  const before = await box.isChecked();
  const r = await box.boundingBox();
  if (!r) throw new Error(`Không thấy ô ${label}`);
  await page.mouse.click(r.x + r.width / 2, r.y + r.height / 2);
  await expect(box).toBeChecked({ checked: !before });
}

for (const w of [390, 320] as const) {
  test(`L4 C-19 ${w}px: bấm được ô "Đang ở nước ngoài", nhãn Điều 55 không bị ép`, async ({ page }) => {
    await page.setViewportSize({ width: w, height: 844 });
    await addCitizenSession(page);
    await inheritanceStep2(page);
    // Thanh điều hướng dưới dính ở khung hẹp có thể che ô: cuộn ô lên giữa màn hình trước khi bấm.
    for (const n of [1, 2]) {
      await page.getByLabel(`Người nhận ${n} đang ở nước ngoài`).evaluate((el) => el.scrollIntoView({ block: "center" }));
      await mouseToggle(page, `Người nhận ${n} đang ở nước ngoài`);
    }
    await expect(page.getByRole("heading", { name: "Cần cán bộ xét riêng" })).toBeVisible();
    await page.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }).click();
    await expect(page.locator(".sb-check").first()).toBeVisible({ timeout: T });
    const widths = await page.locator(".sb-check > span:first-child").evaluateAll((els) => els.map((e) => e.getBoundingClientRect().width));
    const listWidth = await page.locator(".sb-checks").evaluate((e) => e.getBoundingClientRect().width);
    for (const x of widths) expect(x).toBeGreaterThanOrEqual(listWidth * 0.6);
    await noOverflow(page);
    await shoot(page, `c19-buoc-2-${w}`);
  });
}

for (const w of WIDTHS) {
  test.describe(`${w}px`, () => {
    test.beforeEach(async ({ page }) => {
      await page.setViewportSize({ width: w, height: w === 390 ? 844 : 900 });
      await addCitizenSession(page);
    });

    if (w === 1440) {
      test("C-19 bước 2 khung rộng", async ({ page }) => {
        await inheritanceStep2(page);
        await mouseToggle(page, "Người nhận 2 đang ở nước ngoài");
        await page.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }).click();
        await expect(page.locator(".sb-check").first()).toBeVisible({ timeout: T });
        await shoot(page, `c19-buoc-2-${w}`);
      });
    }

    test("C-17: thừa kế không áp dụng, panel thửa khác không có UUID", async ({ page }) => {
      await page.goto("/ho-so/chon-hinh-thuc");
      const card = page.getByRole("article", { name: "Thừa kế" });
      await expect(card.getByText(/Không áp dụng cho thửa .* vì bạn đang là người sử dụng đất/)).toBeVisible({ timeout: T });
      await expect(card.getByRole("button", { name: "Chưa mở được hình thức này" })).toBeDisabled();
      const panel = page.locator("section", { has: page.getByRole("heading", { name: "Thửa đất khác của bạn" }) });
      await expect(panel).toBeVisible();
      expect(await panel.textContent()).not.toMatch(UUID_RE);
      await noOverflow(page);
      await shoot(page, `c17-${w}`);
    });

    test("C-11 hồ sơ đã hoàn tất: không có khung chọn cách nộp, khoản miễn kèm lý do", async ({ page }) => {
      await page.goto("/ho-so/GL-HS-0005/thanh-toan");
      await expect(page.getByText("Bạn không còn khoản nào phải nộp cho hồ sơ này")).toBeVisible({ timeout: T });
      await expect(page.getByText(/Miễn, 0 đồng — Số phải nộp 0 đồng theo thông báo/)).toBeVisible();
      await expect(page.getByRole("heading", { name: "Chọn cách nộp" })).toHaveCount(0);
      await expect(page.getByRole("button", { name: /^Nộp / })).toHaveCount(0);
      await noOverflow(page);
      await shoot(page, `c11-hoan-tat-${w}`);
    });

    test("A-03 hồ sơ đã hoàn tất: nghĩa vụ tài chính, tiền đặt cọc, không in null", async ({ page }) => {
      await page.goto("/admin/ho-so/GL-HS-2026-0005?msw_role=unit_leader");
      await expect(page.getByRole("table", { name: /Nghĩa vụ tài chính/ })).toBeVisible({ timeout: T });
      await expect(page.getByText(/Chưa có thông báo nghĩa vụ tài chính/)).toHaveCount(0);
      await expect(page.getByText(/Tiền đặt cọc 100\.000\.000 đồng/)).toBeVisible();
      expect(await page.locator("main").textContent()).not.toMatch(/\bnull\b|undefined/);
      await shoot(page, `a03-hoan-tat-${w}`);
    });
  });
}
