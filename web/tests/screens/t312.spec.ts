import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T3.12: màn đổi theo hợp đồng T3.C3 — C-19 bước 2 (dòng decedent không gửi, chỉ sửa trường cho phép), C-20 bước 2 (kỳ trả
// "Sáu tháng một lần"). Dữ liệu giả lập MSW.
// Chạy: pnpm exec playwright test -c tests/screens/t312.config.ts — ảnh vào reports/screens/T3.12/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T3.12");
mkdirSync(OUT, { recursive: true });

const T = 30_000;
const WIDTHS = [1440, 390] as const;

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

const save = (page: Page) => page.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }).click();
const next = (page: Page) => page.getByRole("button", { name: /Tiếp tục — Giấy tờ kèm theo/ });

async function noOverflow(page: Page): Promise<void> {
  const over = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
  expect(over).toBeLessThanOrEqual(0);
}

for (const w of WIDTHS) {
  test.describe(`${w}px`, () => {
    test.beforeEach(async ({ page }) => {
      await page.setViewportSize({ width: w, height: w === 390 ? 844 : 900 });
      await addCitizenSession(page);
    });

    test("C-19 bước 2: lưu không gửi dòng người để lại di sản", async ({ page }) => {
      const patches: { parties?: { id?: string; role: string }[] }[] = [];
      page.on("request", (r) => {
        if (r.method() === "PATCH" && /\/cases\/[^/]+$/.test(new URL(r.url()).pathname)) patches.push(r.postDataJSON());
      });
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
      await save(page);
      await expect(next(page)).toBeEnabled({ timeout: T });
      expect(patches.length).toBeGreaterThan(0);
      expect((patches[0]?.parties ?? []).some((p) => p.role === "decedent")).toBe(false);
      await noOverflow(page);
      await shoot(page, `c19-buoc-2-${w}`);
    });

    test("C-20 bước 2: kỳ trả sáu tháng một lần", async ({ page }) => {
      await page.goto("/ho-so/tao/cho-thue?thua=205-GL-2019");
      await page.getByLabel(/Diện tích phần cho thuê/).fill("1000", { timeout: T });
      await page.getByLabel(/Vị trí, ranh giới phần cho thuê/).fill("Phần phía Bắc, giáp kênh (giả lập)");
      await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
      await page.getByLabel(/Tên tổ chức thuê/).fill("Hợp tác xã giả lập", { timeout: T });
      await page.getByLabel(/^Mã số doanh nghiệp/).fill("1801234542");
      await page.getByLabel(/Người đại diện theo pháp luật/).fill("Người đại diện giả lập");
      await page.getByLabel(/Địa chỉ trụ sở/).fill("Xã Phong Điền (giả lập)");
      await page.getByLabel(/Thuê từ ngày/).fill("2027-02-01");
      await page.getByLabel(/^Đến ngày/).fill("2028-01-31");
      await page.getByLabel(/Giá thuê/).fill("14400000");
      await page.getByLabel("Kỳ trả tiền thuê").selectOption("semiannual");
      await page.getByLabel(/Mục đích sử dụng đất trong thời gian thuê/).fill("Trồng cây ăn trái lâu năm (giả lập)");
      await save(page);
      await expect(next(page)).toBeEnabled({ timeout: T });
      await expect(page.getByLabel("Kỳ trả tiền thuê")).toHaveValue("semiannual");
      await noOverflow(page);
      await shoot(page, `c20-buoc-2-sau-thang-${w}`);
    });
  });
}
