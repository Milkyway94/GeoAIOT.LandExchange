import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T3.10: C-18, C-19, C-20 theo hợp đồng T3.C2; A-03 hoàn tất đăng ký (số đăng ký thế chấp, chọn Giấy chứng nhận mới);
// A-07 tài khoản tạm giữ. Dữ liệu giả lập MSW.
// Chạy: pnpm exec playwright test -c tests/screens/t310.config.ts — ảnh vào reports/screens/T3.10/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T3.10");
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
    });

    test.describe("công dân", () => {
      test.beforeEach(async ({ page }) => addCitizenSession(page));

      test("C-19 bước 1: không khớp người đứng tên thì câu chung", async ({ page }) => {
        await page.goto("/ho-so/tao/thua-ke");
        await page.getByLabel(/Mã thửa di sản/).fill("119-GL-2018", { timeout: T });
        await page.getByLabel(/Số định danh cá nhân của người để lại di sản/).fill("092099999999");
        await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
        await expect(page.getByText("Không lập được hồ sơ thừa kế cho thửa này với thông tin đã nhập.")).toBeVisible({ timeout: T });
        await expect(page.locator('input[type="file"], input[type="password"]')).toHaveCount(0);
        await noOverflow(page);
        await shoot(page, `c19-buoc-1-khong-khop-${w}`);
      });

      test("C-19 bước 2: phần của người khai, người nhận ở nước ngoài, chưa đủ 18 tuổi", async ({ page }) => {
        await page.goto("/ho-so/tao/thua-ke");
        await page.getByLabel(/Mã thửa di sản/).fill("119-GL-2018", { timeout: T });
        await page.getByLabel(/Số định danh cá nhân của người để lại di sản/).fill("092012345201");
        await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
        await page.getByLabel("Ngày mất").fill("2026-10-14", { timeout: T });
        await page.getByLabel("Nơi thường trú cuối cùng").fill("Phường Ninh Kiều, TP. Cần Thơ (giả lập)");
        await page.getByLabel("Quan hệ của người nhận 1").fill("Con trai");
        await page.getByLabel("Phần của người nhận 1").fill("30");
        const rows = [
          ["092012345133", "Vợ", "40"],
          ["092012345628", "Con gái", "20"],
          ["092012345945", "Cháu nội", "10"],
        ];
        for (let i = 0; i < rows.length; i += 1) {
          const [id, rel, share] = rows[i] ?? [];
          await page.getByRole("button", { name: /Thêm người nhận/ }).click();
          await page.getByLabel(`Số định danh người nhận ${i + 2}`).fill(id ?? "");
          await page.getByLabel(`Quan hệ của người nhận ${i + 2}`).fill(rel ?? "");
          await page.getByLabel(`Phần của người nhận ${i + 2}`).fill(share ?? "");
        }
        // Ở 390px thanh điều hướng dính phủ lên ô chọn khi cuộn; bấm qua DOM rồi kiểm trạng thái.
        const abroad = page.getByLabel("Người nhận 3 đang ở nước ngoài");
        await abroad.evaluate((el) => (el as HTMLInputElement).click());
        await expect(abroad).toBeChecked();
        await save(page);
        await expect(next(page)).toBeEnabled({ timeout: T });
        await expect(page.getByText("Chưa đủ 18 tuổi").first()).toBeVisible({ timeout: T });
        await expect(page.getByRole("heading", { name: "Cần cán bộ xét riêng" })).toBeVisible();
        await noOverflow(page);
        await shoot(page, `c19-buoc-2-${w}`);
      });

      test("C-18 bước 2: chi nhánh, mục đích vay; phí theo BR-090 (giả lập)", async ({ page }) => {
        await page.goto("/ho-so/tao/the-chap?thua=032-GL-2025");
        await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click({ timeout: T });
        await page.getByLabel(/^Tổ chức tín dụng/).fill("Ngân hàng giả lập", { timeout: T });
        await page.getByLabel(/Chi nhánh, phòng giao dịch/).fill("Chi nhánh Cần Thơ (giả lập)");
        await page.getByLabel(/Mã số doanh nghiệp của bên nhận thế chấp/).fill("1801234567");
        await page.getByLabel(/Số tiền vay được bảo đảm/).fill("1500000000");
        await page.getByLabel(/Thời hạn thế chấp từ ngày/).fill("2027-02-01");
        await page.getByLabel(/^Đến ngày/).fill("2032-01-31");
        await page.getByRole("radio", { name: "Xây dựng, sửa chữa nhà ở" }).check();
        await save(page);
        await expect(next(page)).toBeEnabled({ timeout: T });
        await expect(page.getByText("Phí đăng ký thế chấp").first()).toBeVisible({ timeout: T });
        await noOverflow(page);
        await shoot(page, `c18-buoc-2-${w}`);
      });

      test("C-20 bước 2: bên thuê là tổ chức, mục đích sử dụng, hợp đồng đến", async ({ page }) => {
        await page.goto("/ho-so/tao/cho-thue?thua=205-GL-2019");
        await page.getByLabel(/Diện tích phần cho thuê/).fill("1000", { timeout: T });
        await page.getByLabel(/Vị trí, ranh giới phần cho thuê/).fill("Phần phía Bắc, giáp kênh (giả lập)");
        await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
        await page.getByLabel(/Tên tổ chức thuê/).fill("Hợp tác xã giả lập", { timeout: T });
        await page.getByLabel(/^Mã số doanh nghiệp/).fill("1801234542");
        await page.getByLabel(/Người đại diện theo pháp luật/).fill("Người đại diện giả lập");
        await page.getByLabel(/Địa chỉ trụ sở/).fill("Xã Phong Điền (giả lập)");
        await page.getByLabel(/Thuê từ ngày/).fill("2027-02-01");
        await page.getByLabel(/^Đến ngày/).fill("2032-01-31");
        await page.getByLabel(/Giá thuê/).fill("28800000");
        await page.getByLabel(/Mục đích sử dụng đất trong thời gian thuê/).fill("Trồng cây ăn trái lâu năm (giả lập)");
        await save(page);
        await expect(next(page)).toBeEnabled({ timeout: T });
        await expect(page.getByText(/Hợp đồng đến 31\/12\/2028/).first()).toBeVisible({ timeout: T });
        await noOverflow(page);
        await shoot(page, `c20-buoc-2-${w}`);
      });
    });

    test.describe("cán bộ", () => {
      test("A-03 hoàn tất đăng ký thế chấp: số đăng ký thế chấp", async ({ page }) => {
        await page.goto("/admin/ho-so/GL-HS-2026-0009?msw_role=unit_leader");
        await page.getByRole("button", { name: "Hoàn tất đăng ký" }).click({ timeout: T });
        const dialog = page.getByRole("dialog");
        await dialog.getByLabel(/Số đăng ký thế chấp/).fill("DK-GL-0091");
        await shoot(page, `a03-hoan-tat-the-chap-${w}`);
      });

      test("A-03 hoàn tất đăng ký chuyển nhượng: chọn Giấy chứng nhận mới", async ({ page }) => {
        await page.goto("/admin/ho-so/GL-HS-2026-0007?msw_role=unit_leader");
        await page.getByRole("button", { name: "Bắt đầu đăng ký biến động" }).click({ timeout: T });
        await page.getByRole("dialog").getByRole("button", { name: "Bắt đầu đăng ký biến động" }).click();
        await page.getByRole("button", { name: "Hoàn tất đăng ký" }).click({ timeout: T });
        await page.getByRole("dialog").getByRole("radio", { name: /GL-CS 009301/ }).check({ timeout: T });
        await shoot(page, `a03-hoan-tat-chon-gcn-${w}`);
      });

      test("A-07 tài khoản tạm giữ đã che", async ({ page }) => {
        await page.goto("/admin/tai-chinh?msw_role=unit_leader");
        await expect(page.getByText("•••• 0001").first()).toBeVisible({ timeout: T });
        await shoot(page, `a07-tai-khoan-${w}`);
      });
    });
  });
}
