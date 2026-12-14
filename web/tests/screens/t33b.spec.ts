import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T3.3b: C-11, A-07, A-03 (bước 7), A-14 theo hợp đồng T3.C1. Dữ liệu giả lập MSW.
// Chạy: pnpm exec playwright test -c tests/screens/t33b.config.ts — ảnh vào reports/screens/T3.3b/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T3.3b");
mkdirSync(OUT, { recursive: true });

const T = 30_000;

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

test.beforeEach(async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
});

test.describe("C-11 khoản của tôi theo is_mine", () => {
  test.beforeEach(async ({ page }) => addCitizenSession(page));
  test("đến hạn nộp", async ({ page }) => {
    await page.goto("/ho-so/GL-HS-0001/thanh-toan?msw_fees=notice");
    await expect(page.getByRole("table", { name: "Các khoản phải nộp" })).toBeVisible({ timeout: T });
    await expect(page.getByText("Tình trạng bên nhận")).toBeVisible({ timeout: T });
    await shoot(page, "c11-is-mine-1440");
  });
});

test.describe("A-07 Tài chính và đặt cọc", () => {
  const URL = "/admin/tai-chinh?msw_role=unit_leader";

  test("số liệu theo kỳ, bộ lọc và cột ghi nhận", async ({ page }) => {
    await page.goto(URL);
    await expect(page.getByRole("table", { name: "Tiền đặt cọc" })).toBeVisible({ timeout: T });
    await expect(page.getByText("Thu ngân sách trong kỳ")).toBeVisible({ timeout: T });
    await shoot(page, "a07-tien-dat-coc-1440");
  });

  test("lọc theo mã hồ sơ", async ({ page }) => {
    await page.goto(URL);
    await expect(page.getByRole("table", { name: "Tiền đặt cọc" })).toBeVisible({ timeout: T });
    await page.getByLabel("Mã hồ sơ").fill("GL-HS-2026-0004");
    await page.getByRole("button", { name: "Lọc", exact: true }).click();
    await expect(page.getByRole("table", { name: "Tiền đặt cọc" }).getByText("GL-HS-2026-0001")).toHaveCount(0, { timeout: T });
    await shoot(page, "a07-loc-ma-ho-so-1440");
  });

  test("ghi nhận mở tranh chấp", async ({ page }) => {
    await page.goto(URL);
    const row = page.getByRole("row").filter({ hasText: "GL-HS-2026-0001" });
    await row.getByRole("button", { name: "Ghi nhận tranh chấp" }).click({ timeout: T });
    await expect(page.getByRole("dialog")).toBeVisible();
    await shoot(page, "a07-ghi-nhan-tranh-chap-1440");
  });

  test("ghi nhận căn cứ đóng tranh chấp", async ({ page }) => {
    await page.goto(URL);
    const row = page.getByRole("row").filter({ hasText: "GL-HS-2026-0004" });
    await row.getByRole("button", { name: "Ghi nhận căn cứ đóng" }).click({ timeout: T });
    const dialog = page.getByRole("dialog");
    await dialog.getByLabel("Bản án, quyết định của toà án").check();
    await dialog.getByLabel(/Số văn bản/).fill("12/2026/DS-ST");
    await dialog.getByLabel(/Ngày văn bản/).fill("2026-12-01");
    await dialog.getByLabel(/Tóm tắt nội dung văn bản/).fill("Toà tuyên trả cọc cho bên nhận (giả lập)");
    await dialog.getByLabel(/Tệp văn bản/).setInputFiles({ name: "ban-an.pdf", mimeType: "application/pdf", buffer: Buffer.from("ban an gia lap") });
    await expect(dialog.getByText(/SHA-256/).last()).toBeVisible({ timeout: T });
    await shoot(page, "a07-dong-tranh-chap-1440");
  });

  test("chạy đối soát và kết quả", async ({ page }) => {
    await page.goto(URL);
    await page.getByRole("button", { name: "Chạy đối soát kho bạc" }).click({ timeout: T });
    await expect(page.getByText(/Đã đối soát sao kê/)).toBeVisible({ timeout: T });
    await shoot(page, "a07-chay-doi-soat-1440");
  });

  test("thu ngân sách theo kỳ", async ({ page }) => {
    await page.goto(URL);
    await page.getByRole("tab", { name: "Thu ngân sách" }).click({ timeout: T });
    await expect(page.getByLabel("Đầu kỳ")).toBeVisible();
    await shoot(page, "a07-thu-ngan-sach-1440");
  });

  test("xuất đối soát", async ({ page }) => {
    await page.goto(URL);
    await page.getByRole("button", { name: "Xuất đối soát" }).click({ timeout: T });
    await expect(page.getByRole("dialog")).toBeVisible();
    await shoot(page, "a07-xuat-doi-soat-1440");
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

test.describe("A-03 bước 7", () => {
  test("bắt đầu đăng ký biến động", async ({ page }) => {
    await page.goto("/admin/ho-so/GL-HS-2026-0007?msw_role=verification_officer");
    await expect(page.getByRole("button", { name: "Bắt đầu đăng ký biến động" })).toBeVisible({ timeout: T });
    await shoot(page, "a03-bat-dau-dang-ky-1440");
  });

  test("hoàn tất đăng ký (ký số)", async ({ page }) => {
    await page.goto("/admin/ho-so/GL-HS-2026-0008?msw_role=verification_officer");
    await page.getByRole("button", { name: "Hoàn tất đăng ký" }).click({ timeout: T });
    await expect(page.getByRole("dialog")).toBeVisible();
    await shoot(page, "a03-hoan-tat-dang-ky-1440");
  });
});

test.describe("A-14 Nhật ký gọi kết nối", () => {
  const URL = "/admin/nhat-ky-ket-noi?msw_role=unit_leader";

  test("lọc ở máy chủ, cột hồ sơ liên quan, số liệu 24 giờ", async ({ page }) => {
    await page.goto(URL);
    await expect(page.getByRole("table", { name: "Lượt gọi kết nối" })).toBeVisible({ timeout: T });
    await shoot(page, "a14-binh-thuong-1440");
  });

  test("lọc theo mã hồ sơ", async ({ page }) => {
    await page.goto(URL);
    await expect(page.getByRole("table", { name: "Lượt gọi kết nối" })).toBeVisible({ timeout: T });
    await page.getByLabel("Mã hồ sơ").fill("GL-NK-025-1198");
    await page.getByRole("button", { name: "Lọc", exact: true }).click();
    await expect(page.getByRole("table", { name: "Lượt gọi kết nối" }).getByRole("row")).toHaveCount(4, { timeout: T });
    await shoot(page, "a14-loc-ma-ho-so-1440");
  });

  test("bộ lọc không khớp", async ({ page }) => {
    await page.goto(URL);
    await expect(page.getByRole("table", { name: "Lượt gọi kết nối" })).toBeVisible({ timeout: T });
    await page.getByLabel("Mã kết quả").selectOption("http_500");
    await page.getByRole("button", { name: "Lọc", exact: true }).click();
    await expect(page.getByText("Không có lượt gọi khớp bộ lọc")).toBeVisible({ timeout: T });
    await shoot(page, "a14-loc-rong-1440");
  });

  test("kết xuất vượt ngưỡng chuyển sang yêu cầu phê duyệt", async ({ page }) => {
    await page.goto(`${URL}&msw_export=approval`);
    await page.getByRole("button", { name: "Kết xuất theo bộ lọc" }).click({ timeout: T });
    const dialog = page.getByRole("dialog");
    await dialog.getByRole("button", { name: "Kết xuất", exact: true }).click();
    await expect(dialog.getByRole("button", { name: "Gửi yêu cầu phê duyệt kết xuất" })).toBeVisible({ timeout: T });
    await shoot(page, "a14-ket-xuat-phe-duyet-1440");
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
