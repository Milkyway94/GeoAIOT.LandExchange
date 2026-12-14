import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T3.5: C-17 chọn hình thức, C-18 thế chấp, C-19 thừa kế, C-20 cho thuê, C-09 tặng cho (phí chưa có số tạm tính).
// Dữ liệu giả lập MSW. Chạy: pnpm exec playwright test -c tests/screens/t35.config.ts — ảnh vào reports/screens/T3.5/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T3.5");
mkdirSync(OUT, { recursive: true });

const T = 30_000;
const WIDTHS = [1440, 390] as const;

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  // Cuộn về đầu trang để đầu trang dính không bị chụp lơ lửng giữa ảnh toàn trang.
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

const save = (page: Page) => page.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }).click();
const next = (page: Page) => page.getByRole("button", { name: /Tiếp tục — Giấy tờ kèm theo/ });

async function uploadAll(page: Page): Promise<void> {
  const inputs = page.locator('input[type="file"]');
  await expect(inputs.first()).toBeAttached({ timeout: T });
  const count = await inputs.count();
  for (let i = 0; i < count; i += 1) {
    await inputs.nth(i).setInputFiles({ name: `giay-to-${i}.pdf`, mimeType: "application/pdf", buffer: Buffer.from("%PDF-1.4 gia lap") });
    await expect(page.getByText(`giay-to-${i}.pdf`)).toBeVisible({ timeout: T });
  }
}

async function createDraft(page: Page, url: string): Promise<void> {
  await page.goto(url);
  await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click({ timeout: T });
}

// Từ T3.10 (QT-C2a): dòng 1 là người khai hồ sơ (is_me), người nhận khác thêm từ dòng 2.
async function fillInheritance(page: Page, shares: readonly string[]): Promise<void> {
  await page.getByLabel("Phần của người nhận 1").fill(shares[0] ?? "", { timeout: T });
  const ids = ["092012345133", "092012345628", "092012345945"];
  for (let i = 1; i < shares.length; i += 1) {
    await page.getByRole("button", { name: /Thêm người nhận/ }).click();
    await page.getByLabel(`Số định danh người nhận ${i + 1}`).fill(ids[i - 1] ?? "");
    await page.getByLabel(`Quan hệ của người nhận ${i + 1}`).fill(["Vợ", "Con gái", "Cháu nội"][i - 1] ?? "");
    await page.getByLabel(`Phần của người nhận ${i + 1}`).fill(shares[i] ?? "");
  }
}

for (const w of WIDTHS) {
  test.describe(`${w}px`, () => {
    test.beforeEach(async ({ page }) => {
      await page.setViewportSize({ width: w, height: w === 390 ? 844 : 900 });
      await addCitizenSession(page);
    });

    test("C-17 bình thường", async ({ page }) => {
      await page.goto("/ho-so/chon-hinh-thuc");
      await expect(page.getByRole("link", { name: "Khai hồ sơ thế chấp" })).toBeVisible({ timeout: T });
      await expect(page.getByRole("table", { name: /Ma trận tương thích/ })).toBeVisible({ timeout: T });
      await expect(page.getByText(/6 bước/).first()).toBeVisible({ timeout: T });
      await shoot(page, `c17-binh-thuong-${w}`);
    });

    test("C-17 thửa đang thế chấp một phần", async ({ page }) => {
      await page.goto("/ho-so/chon-hinh-thuc?thua=205-GL-2019");
      await expect(page.getByRole("link", { name: "Khai hồ sơ cho thuê" })).toBeVisible({ timeout: T });
      await shoot(page, `c17-thua-the-chap-${w}`);
    });

    for (const s of ["loading", "empty", "error", "forbidden", "unauthorized"] as const) {
      test(`C-17 ${s}`, async ({ page }) => {
        await page.goto(`/ho-so/chon-hinh-thuc?msw=${s}`);
        await expect(page.getByRole("heading", { name: "Chọn hình thức giao dịch", level: 1 })).toBeVisible({ timeout: T });
        if (s === "empty") await expect(page.getByText("Chưa có thửa đất nào đứng tên bạn")).toBeVisible({ timeout: T });
        if (s === "error") await expect(page.getByRole("button", { name: /Thử lại/ }).first()).toBeVisible({ timeout: T });
        if (s === "forbidden" || s === "unauthorized") await expect(page.getByText(/không thuộc tài khoản|Phiên đăng nhập đã hết hạn/).first()).toBeVisible({ timeout: T });
        await shoot(page, `c17-${s}-${w}`);
      });
    }

    test("C-18 bước 1 và bước 2 thông tin thế chấp", async ({ page }) => {
      await page.goto("/ho-so/tao/the-chap?thua=032-GL-2025&msw_fee_estimate=empty");
      await expect(page.getByText(/mở được hình thức thế chấp/)).toBeVisible({ timeout: T });
      await shoot(page, `c18-buoc-1-${w}`);
      await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
      await page.getByLabel(/^Tổ chức tín dụng/).fill("Ngân hàng giả lập — chi nhánh Cần Thơ", { timeout: T });
      await page.getByLabel(/Mã số doanh nghiệp của bên nhận thế chấp/).fill("1801234567");
      await page.getByLabel(/Số tiền vay được bảo đảm/).fill("1500000000");
      await page.getByLabel(/Thời hạn thế chấp từ ngày/).fill("2027-02-01");
      await page.getByLabel(/^Đến ngày/).fill("2032-01-31");
      await page.getByRole("radio", { name: /Một phần thửa đất/ }).check();
      await page.getByLabel(/Diện tích phần thế chấp/).fill("180");
      await page.getByLabel(/Vị trí, ranh giới phần thế chấp/).fill("Phần đất phía sau thửa, ngang 10,0 m, dài 18,0 m (giả lập)");
      await save(page);
      await expect(next(page)).toBeEnabled({ timeout: T });
      await shoot(page, `c18-buoc-2-${w}`);
      await next(page).click();
      await uploadAll(page);
      await page.getByRole("button", { name: "Tiếp tục" }).click();
      await expect(page.getByRole("heading", { name: "Kiểm tra và phí", level: 2 })).toBeVisible({ timeout: T });
      await expect(page.getByText("Không phát sinh").first()).toBeVisible({ timeout: T });
      await shoot(page, `c18-buoc-4-phi-${w}`);
      await page.getByRole("button", { name: "Tiếp tục" }).click();
      await page.getByLabel(/Tôi cam đoan/).check({ timeout: T });
      await page.getByRole("button", { name: /Ký số và gửi hồ sơ/ }).click();
      await expect(page.getByText(/Đã gửi hồ sơ/)).toBeVisible({ timeout: T });
      await shoot(page, `c18-da-gui-${w}`);
    });

    test("C-19 thừa kế: lệch tổng, đủ 100% và lỗi máy chủ khi gửi", async ({ page }) => {
      await page.goto("/ho-so/tao/thua-ke?msw_share=invalid");
      await page.getByLabel(/Mã thửa di sản/).fill("119-GL-2018", { timeout: T });
      await page.getByLabel(/Số định danh cá nhân của người để lại di sản/).fill("092012345201");
      await shoot(page, `c19-buoc-1-${w}`);
      await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
      await fillInheritance(page, ["40", "30", "20"]);
      await expect(page.getByText(/Còn thiếu 10,0%/).first()).toBeVisible({ timeout: T });
      await shoot(page, `c19-tong-thieu-${w}`);
      await page.getByRole("button", { name: /Thêm người nhận/ }).click();
      await page.getByLabel("Số định danh người nhận 4").fill("092012345945");
      await page.getByLabel("Quan hệ của người nhận 4").fill("Con trai");
      await page.getByLabel("Phần của người nhận 4").fill("10");
      await expect(page.getByText("Tổng phần được nhận đang bằng 100% diện tích thửa đất, hồ sơ đủ điều kiện gửi.")).toBeVisible();
      await save(page);
      await expect(next(page)).toBeEnabled({ timeout: T });
      await shoot(page, `c19-du-100-${w}`);
      await next(page).click();
      await uploadAll(page);
      await page.getByRole("button", { name: "Tiếp tục" }).click();
      await expect(page.getByRole("heading", { name: "Kiểm tra và phí", level: 2 })).toBeVisible({ timeout: T });
      await page.getByRole("button", { name: "Tiếp tục" }).click();
      await page.getByLabel(/Tôi cam đoan/).check({ timeout: T });
      await page.getByRole("button", { name: /Ký số và gửi hồ sơ/ }).click();
      await expect(page.getByText(/Tổng phần nhận thừa kế của các bên chưa đúng/)).toBeVisible({ timeout: T });
      await shoot(page, `c19-loi-may-chu-tong-${w}`);
    });

    test("C-20 cho thuê một phần trên thửa đang thế chấp", async ({ page }) => {
      await page.goto("/ho-so/tao/cho-thue?thua=205-GL-2019");
      await expect(page.getByText(/phải là hồ sơ một phần thửa/)).toBeVisible({ timeout: T });
      await page.getByLabel(/Diện tích phần cho thuê/).fill("1000");
      await page.getByLabel(/Vị trí, ranh giới phần cho thuê/).fill("Phần phía Bắc, giáp kênh (giả lập)");
      await shoot(page, `c20-buoc-1-${w}`);
      await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
      await page.getByLabel(/Tên tổ chức thuê/).fill("Hợp tác xã giả lập", { timeout: T });
      await page.getByLabel(/^Mã số doanh nghiệp/).fill("1801234542");
      await page.getByLabel(/Thuê từ ngày/).fill("2027-02-01");
      await page.getByLabel(/^Đến ngày/).fill("2045-01-31");
      await page.getByLabel(/Giá thuê/).fill("28800000");
      await save(page);
      await expect(page.getByText(/vượt thời hạn sử dụng đất còn lại/)).toBeVisible({ timeout: T });
      await shoot(page, `c20-loi-thoi-han-${w}`);
      await page.getByLabel(/^Đến ngày/).fill("2032-01-31");
      await save(page);
      await expect(next(page)).toBeEnabled({ timeout: T });
      await shoot(page, `c20-buoc-2-${w}`);
    });

    test("C-09 tặng cho: phí chưa có số tạm tính", async ({ page }) => {
      await createDraft(page, "/ho-so/tao?thua=032-GL-2025&hinh_thuc=gift&msw_fee_estimate=empty");
      await expect(page.getByText(/chưa có số tạm tính trên sàn/).first()).toBeVisible({ timeout: T });
      await shoot(page, `c09-tang-cho-phi-${w}`);
    });
  });
}
