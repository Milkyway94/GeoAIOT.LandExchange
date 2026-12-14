import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T3.3: C-11 Nộp nghĩa vụ tài chính, A-07 Tài chính và đặt cọc, A-14 Nhật ký gọi kết nối. Dữ liệu giả lập MSW.
// Chạy: pnpm exec playwright test -c tests/screens/t33.config.ts — ảnh vào reports/screens/T3.3/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T3.3");
mkdirSync(OUT, { recursive: true });

const T = 30_000;

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

test.beforeEach(async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
});

test.describe("C-11 Nộp nghĩa vụ tài chính", () => {
  const URL = "/ho-so/GL-HS-0001/thanh-toan";
  test.beforeEach(async ({ page }) => addCitizenSession(page));

  test("đến hạn nộp, chọn khoản của mình", async ({ page }) => {
    await page.goto(`${URL}?msw_fees=notice`);
    await expect(page.getByRole("table", { name: "Các khoản phải nộp" })).toBeVisible({ timeout: T });
    await expect(page.getByRole("button", { name: /^Nộp / })).toBeEnabled({ timeout: T });
    await expect(page.getByText("Kho bạc đang tạm giữ")).toBeVisible();
    await shoot(page, "c11-binh-thuong-1440");
  });

  test("chuyển khoản: nội dung chuyển khoản chuẩn", async ({ page }) => {
    await page.goto(`${URL}?msw_fees=notice`);
    const pay = page.getByRole("button", { name: /^Nộp / });
    await expect(pay).toBeEnabled({ timeout: T });
    await page.getByLabel(/Chuyển khoản theo mã hồ sơ/).check();
    await pay.click();
    await expect(page.getByText("Nội dung chuyển khoản — ghi đúng để tự đối soát")).toBeVisible({ timeout: T });
    await shoot(page, "c11-chuyen-khoan-1440");
  });

  test("cổng thanh toán lỗi", async ({ page }) => {
    await page.goto(`${URL}?msw_fees=notice&msw_gateway=down`);
    const pay = page.getByRole("button", { name: /^Nộp / });
    await expect(pay).toBeEnabled({ timeout: T });
    await page.getByRole("radio", { name: "Mã QR" }).check();
    await pay.click();
    await expect(page.getByText("Cổng thanh toán đang không phản hồi")).toBeVisible({ timeout: T });
    await shoot(page, "c11-cong-thanh-toan-loi-1440");
  });

  test("chưa đến hạn, số tiền tạm tính", async ({ page }) => {
    await page.goto(URL);
    await expect(page.getByText("Chưa đến hạn, số tiền đang là tạm tính")).toBeVisible({ timeout: T });
    await shoot(page, "c11-chua-den-han-1440");
  });

  test("màn hẹp 390", async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(`${URL}?msw_fees=notice`);
    await expect(page.getByRole("table", { name: "Các khoản phải nộp" })).toBeVisible({ timeout: T });
    await shoot(page, "c11-binh-thuong-390");
  });

  for (const s of ["loading", "empty", "error", "forbidden"] as const) {
    test(`trạng thái ${s}`, async ({ page }) => {
      await page.goto(`${URL}?msw=${s}`);
      // Trạng thái đang tải không có tiêu đề trang ổn định; chờ khung trang rồi chụp.
      await expect(page.locator("main")).toBeVisible({ timeout: T });
      await page.waitForTimeout(2500);
      await shoot(page, `c11-${s}-1440`);
    });
  }
});

test.describe("A-07 Tài chính và đặt cọc", () => {
  const URL = "/admin/tai-chinh?msw_role=unit_leader";

  test("tiền đặt cọc", async ({ page }) => {
    await page.goto(URL);
    await expect(page.getByRole("table", { name: "Tiền đặt cọc" })).toBeVisible({ timeout: T });
    await expect(page.getByText(/giao dịch lệch khi đối soát/)).toBeVisible({ timeout: T });
    await shoot(page, "a07-tien-dat-coc-1440");
  });

  test("đối soát kho bạc và xử lý dòng lệch", async ({ page }) => {
    await page.goto(URL);
    await page.getByRole("tab", { name: "Đối soát kho bạc" }).click({ timeout: T });
    const table = page.getByRole("table", { name: "Kết quả đối soát Kho bạc" });
    await expect(table).toBeVisible({ timeout: T });
    await shoot(page, "a07-doi-soat-1440");
    await table.getByRole("row").filter({ hasText: "GL-KB-0001" }).getByRole("button", { name: "Xử lý" }).click();
    await expect(page.getByRole("dialog")).toBeVisible({ timeout: T });
    await shoot(page, "a07-xu-ly-dong-lech-1440");
  });

  test("thu ngân sách và hoàn trả", async ({ page }) => {
    await page.goto(URL);
    await page.getByRole("tab", { name: "Thu ngân sách" }).click({ timeout: T });
    await shoot(page, "a07-thu-ngan-sach-1440");
    await page.getByRole("tab", { name: "Hoàn trả" }).click();
    await expect(page.getByRole("table", { name: "Tiền đặt cọc" })).toBeVisible({ timeout: T });
    await shoot(page, "a07-hoan-tra-1440");
  });

  test("đầu nối Kho bạc lỗi", async ({ page }) => {
    await page.goto(`${URL}&msw_treasury=down`);
    await expect(page.getByText(/Đầu nối Kho bạc đang lỗi/)).toBeVisible({ timeout: T });
    await shoot(page, "a07-kho-bac-loi-1440");
  });

  test("quản trị hệ thống không có quyền", async ({ page }) => {
    await page.goto("/admin/tai-chinh?msw_role=system_admin");
    await expect(page.getByText(/không có quyền/i).first()).toBeVisible({ timeout: T });
    await shoot(page, "a07-khong-co-quyen-1440");
  });

  for (const s of ["loading", "empty", "error"] as const) {
    test(`trạng thái ${s}`, async ({ page }) => {
      await page.goto(`${URL}&msw=${s}`);
      await page.waitForTimeout(2500);
      await shoot(page, `a07-${s}-1440`);
    });
  }
});

test.describe("A-14 Nhật ký gọi kết nối", () => {
  const URL = "/admin/nhat-ky-ket-noi?msw_role=unit_leader";

  test("lượt gọi gần nhất", async ({ page }) => {
    await page.goto(URL);
    await expect(page.getByRole("table", { name: "Lượt gọi kết nối" })).toBeVisible({ timeout: T });
    await expect(page.getByText("Hai đầu nối trả mã 403")).toBeVisible({ timeout: T });
    await shoot(page, "a14-binh-thuong-1440");
  });

  test("bộ lọc không khớp", async ({ page }) => {
    await page.goto(URL);
    await expect(page.getByRole("table", { name: "Lượt gọi kết nối" })).toBeVisible({ timeout: T });
    await page.getByLabel("Mã kết quả").selectOption("500");
    await page.getByRole("button", { name: "Lọc", exact: true }).click();
    await expect(page.getByText("Không có lượt gọi khớp bộ lọc")).toBeVisible();
    await shoot(page, "a14-loc-rong-1440");
  });

  test("kết xuất theo bộ lọc", async ({ page }) => {
    await page.goto(URL);
    await page.getByRole("button", { name: "Kết xuất theo bộ lọc" }).click({ timeout: T });
    await expect(page.getByRole("dialog")).toBeVisible();
    await shoot(page, "a14-ket-xuat-1440");
  });

  test("cán bộ xác thực không có quyền", async ({ page }) => {
    await page.goto("/admin/nhat-ky-ket-noi?msw_role=verification_officer");
    await expect(page.getByText(/không có quyền/i).first()).toBeVisible({ timeout: T });
    await shoot(page, "a14-khong-co-quyen-1440");
  });

  for (const s of ["loading", "empty", "error"] as const) {
    test(`trạng thái ${s}`, async ({ page }) => {
      await page.goto(`${URL}&msw=${s}`);
      await page.waitForTimeout(2500);
      await shoot(page, `a14-${s}-1440`);
    });
  }
});
