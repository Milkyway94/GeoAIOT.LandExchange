import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T2.13d (hợp đồng T2.C11, lỗi L5, G14 của V2 lần 2): đường ký từ xa ở bước 5 cổng công dân (C-09) và hộp thoại
// UI-11 cổng quản trị (A-04, A-05); khối chứng thư ký số của tài khoản cán bộ ở A-08; tiêu đề tin khi land_type
// chỉ có code (C-04). Dữ liệu giả lập (MSW đóng vai document-service và nhà cung cấp ký số; ?msw_sign= chọn
// kết cục). Chạy: pnpm exec playwright test -c tests/screens/t213d.config.ts — ảnh vào reports/screens/T2.13d/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T2.13d");
mkdirSync(OUT, { recursive: true });

const T = 30_000;

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

async function assertAxe(page: Page): Promise<void> {
  const result = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
  const bad = result.violations
    .filter((v) => v.impact === "serious" || v.impact === "critical")
    .map((v) => `${v.id} (${v.impact}): ${v.nodes.map((n) => n.target.join(" ")).slice(0, 3).join(" | ")}`);
  expect(bad, bad.join("\n")).toEqual([]);
}

/** Đi từ bước 1 tới bước 5 của C-09 (hồ sơ nháp nằm trong bộ nhớ MSW của trang nên phải đi trong cùng trang). */
async function walkToSign(page: Page, sign: string): Promise<void> {
  await addCitizenSession(page);
  await page.goto(`/ho-so/tao?thua=032-GL-2025&msw_sign=${sign}`);
  await page.getByRole("radio", { name: /Chuyển nhượng/ }).check();
  await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
  await expect(page.getByText("Giá và điều kiện").first()).toBeVisible({ timeout: T });
  await page.getByLabel(/Giá chuyển nhượng theo hợp đồng/).fill("1000000000");
  const nid = page.getByLabel(/bên nhận chuyển nhượng/);
  if ((await nid.count()) > 0) await nid.fill("089123456789");
  await page.getByRole("button", { name: "Lưu và kiểm tra điều kiện" }).click();
  await expect(page.getByText(/Kiểm tra sơ bộ điều kiện Điều 55/).first()).toBeVisible({ timeout: T });
  await page.getByRole("button", { name: "Tiếp tục" }).click();
  const inputs = page.locator('input[type="file"]');
  await expect(inputs.first()).toBeAttached({ timeout: T });
  const count = await inputs.count();
  for (let i = 0; i < count; i += 1) {
    await inputs.nth(i).setInputFiles({ name: `giay-to-${i}.pdf`, mimeType: "application/pdf", buffer: Buffer.from("%PDF-1.4 gia lap") });
    await expect(page.getByText(`giay-to-${i}.pdf`)).toBeVisible({ timeout: T });
  }
  await expect(page.getByText("Còn thiếu")).toHaveCount(0);
  await page.getByRole("button", { name: "Tiếp tục" }).click();
  await expect(page.getByRole("heading", { name: "Kiểm tra và phí", level: 2 })).toBeVisible({ timeout: T });
  await page.getByRole("button", { name: "Tiếp tục" }).click();
  await expect(page.getByRole("heading", { name: "Ký số và gửi", level: 2 })).toBeVisible({ timeout: T });
  await expect(page.getByRole("button", { name: /Ký số và gửi hồ sơ/ })).toBeVisible({ timeout: T });
}

async function signAndSubmit(page: Page): Promise<void> {
  await page.getByLabel(/Tôi cam đoan/).check();
  await page.getByRole("button", { name: /Ký số và gửi hồ sơ/ }).click();
}

test.describe("T2.13d C-09 bước 5 ký số và gửi", () => {
  for (const vp of [
    { name: "1440", width: 1440, height: 900 },
    { name: "375", width: 375, height: 812 },
  ] as const) {
    test(`đang chờ xác nhận trên ứng dụng ký số @${vp.name}`, async ({ page }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height });
      await walkToSign(page, "pending");
      await shoot(page, `c09-buoc-5-truoc-khi-ky-${vp.name}`);
      await page.getByRole("button", { name: /Ký số và gửi hồ sơ/ }).click();
      await expect(page.getByText("Đánh dấu cam đoan trước khi ký số và gửi.")).toBeVisible();
      await shoot(page, `c09-buoc-5-chua-cam-doan-${vp.name}`);
      await signAndSubmit(page);
      await expect(page.getByText("Đang chờ xác nhận trên ứng dụng ký số")).toBeVisible({ timeout: T });
      await expect(page.getByText(/Thời gian còn lại/)).toContainText(/[45]:\d\d/);
      await assertAxe(page);
      await shoot(page, `c09-buoc-5-dang-cho-xac-nhan-${vp.name}`);
      await page.getByRole("button", { name: "Dừng chờ ký" }).click();
      await expect(page.getByText(/Đã dừng chờ xác nhận ký/)).toBeVisible();
      await shoot(page, `c09-buoc-5-dung-cho-${vp.name}`);
    });
  }

  test("ký xong thì gửi, hiện kết quả @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await walkToSign(page, "signed");
    await signAndSubmit(page);
    await expect(page.getByText(/Đã gửi hồ sơ/)).toBeVisible({ timeout: T });
    await expect(page.getByRole("link", { name: "Xem hồ sơ" })).toBeVisible();
    await assertAxe(page);
    await shoot(page, "c09-buoc-5-da-gui-1440");
  });

  for (const [sign, file, expected] of [
    ["not_registered", "chua-co-chung-thu", /nộp hồ sơ tại quầy/],
    ["declined", "tu-choi-tren-thiet-bi", /bị từ chối trên ứng dụng ký số/],
    ["expired", "het-han", /đã hết hạn mà chưa được xác nhận/],
    ["unavailable", "nha-cung-cap-khong-phan-hoi", /tạm thời không phản hồi/],
    ["invalid", "chu-ky-khong-hop-le", /Chữ ký số không hợp lệ/],
  ] as const) {
    test(`${file} @1440`, async ({ page }) => {
      await page.setViewportSize({ width: 1440, height: 900 });
      await walkToSign(page, sign);
      await signAndSubmit(page);
      await expect(page.getByText(expected).first()).toBeVisible({ timeout: T });
      await expect(page.getByRole("button", { name: /Ký lại và gửi/ })).toBeVisible();
      await shoot(page, `c09-buoc-5-${file}-1440`);
    });
  }
});

const VERIFY = "/admin/xac-thuc/GL-HS-2026-0001?msw_role=verification_officer";

async function openReject(page: Page, sign: string): Promise<ReturnType<Page["getByRole"]>> {
  await page.goto(`${VERIFY}&msw_sign=${sign}`);
  await page.getByRole("button", { name: "Từ chối", exact: true }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel(/Đất đang có tranh chấp/).check({ timeout: T });
  await dialog.getByRole("button", { name: /Ký số và từ chối/ }).click();
  return dialog;
}

test.describe("T2.13d UI-11 cổng quản trị", () => {
  for (const vp of [
    { name: "1440", width: 1440, height: 900 },
    { name: "1024", width: 1024, height: 900 },
    { name: "768", width: 768, height: 1024 },
  ] as const) {
    test(`từ chối: đang chờ xác nhận @${vp.name}`, async ({ page }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height });
      const dialog = await openReject(page, "pending");
      await expect(dialog.getByText("Đang chờ xác nhận trên ứng dụng ký số")).toBeVisible({ timeout: T });
      await expect(dialog.getByRole("button", { name: "Dừng chờ ký" })).toBeVisible();
      await assertAxe(page);
      await shoot(page, `a04-tu-choi-dang-cho-ky-${vp.name}`);
    });
  }

  for (const [sign, file, expected] of [
    ["not_registered", "chua-khai-chung-thu", /Đề nghị quản trị hệ thống khai chứng thư/],
    ["declined", "tu-choi-tren-thiet-bi", /bị từ chối trên ứng dụng ký số/],
    ["expired", "het-han", /đã hết hạn mà chưa được xác nhận/],
    ["invalid", "chu-ky-khong-hop-le", /Chữ ký số không hợp lệ/],
  ] as const) {
    test(`từ chối: ${file} @1440`, async ({ page }) => {
      await page.setViewportSize({ width: 1440, height: 900 });
      const dialog = await openReject(page, sign);
      await expect(dialog.getByText(expected).first()).toBeVisible({ timeout: T });
      await expect(dialog).toBeVisible();
      await shoot(page, `a04-tu-choi-${file}-1440`);
    });
  }

  test("từ chối: ký xong thì gửi, kết quả đang chờ ghi mốc @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await openReject(page, "signed");
    await expect(page.getByText(/Đã từ chối hồ sơ GL-HS-2026-0001/)).toBeVisible({ timeout: T });
    await expect(page.getByText(/đang chờ ghi mốc/).first()).toBeVisible();
    await shoot(page, "a04-tu-choi-da-ky-ket-qua-1440");
  });

  test("gỡ chặn: đang chờ xác nhận @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto("/admin/ngan-chan?msw_sign=pending");
    await page.getByRole("button", { name: "Gỡ chặn" }).first().click({ timeout: T });
    const dialog = page.getByRole("dialog");
    await dialog.getByLabel(/Căn cứ gỡ chặn/).fill("Quyết định huỷ bỏ biện pháp ngăn chặn giả lập");
    await dialog.getByRole("button", { name: "Ký số và gỡ chặn" }).click();
    await expect(dialog.getByText("Đang chờ xác nhận trên ứng dụng ký số")).toBeVisible({ timeout: T });
    await shoot(page, "a05-go-chan-dang-cho-ky-1440");
  });
});

test.describe("T2.13d A-08 chứng thư ký số", () => {
  for (const vp of [
    { name: "1440", width: 1440, height: 900 },
    { name: "768", width: 768, height: 1024 },
  ] as const) {
    test(`danh sách có cột chứng thư; khai cho cán bộ khác @${vp.name}`, async ({ page }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height });
      await page.goto("/admin/nguoi-dung?msw_role=system_admin");
      await expect(page.getByText("canbo.gialap2")).toBeVisible({ timeout: T });
      await shoot(page, `a08-cot-chung-thu-${vp.name}`);
      const row = page.getByRole("row", { name: /Cán bộ giả lập số 2/ });
      await row.getByRole("button", { name: "Chứng thư" }).click();
      const dialog = page.getByRole("dialog");
      await expect(dialog.getByText("Đã thu hồi")).toBeVisible({ timeout: T });
      await assertAxe(page);
      await shoot(page, `a08-chung-thu-can-bo-khac-${vp.name}`);
      await dialog.getByRole("button", { name: "Khai chứng thư" }).click();
      await expect(dialog.getByText(/Nhập mã nhà cung cấp/)).toBeVisible();
      await shoot(page, `a08-khai-loi-truong-${vp.name}`);
      await dialog.getByLabel(/Mã nhà cung cấp/).fill("ca_mock");
      await dialog.getByLabel(/Tài khoản ký ở nhà cung cấp/).fill("khong-ton-tai");
      await dialog.getByLabel(/Căn cứ khai/).fill("Văn bản cấp chứng thư giả lập số GL-09");
      await dialog.getByRole("button", { name: "Khai chứng thư" }).click();
      await expect(dialog.getByText(/Không khai được/)).toBeVisible({ timeout: T });
      await shoot(page, `a08-khai-422-${vp.name}`);
      await dialog.getByLabel(/Tài khoản ký ở nhà cung cấp/).fill("canbo2.moi@ca-gia-lap");
      await dialog.getByRole("button", { name: "Khai chứng thư" }).click();
      await expect(dialog.getByText("Đang hiệu lực")).toBeVisible({ timeout: T });
      await dialog.getByRole("button", { name: "Thu hồi" }).click();
      await shoot(page, `a08-khai-xong-thu-hoi-${vp.name}`);
    });
  }

  test("chính mình: không có biểu mẫu khai @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto("/admin/nguoi-dung?msw_role=system_admin");
    const row = page.getByRole("row", { name: /canbo\.gialap(?!\d)/ });
    await row.getByRole("button", { name: "Chứng thư" }).click({ timeout: T });
    const dialog = page.getByRole("dialog");
    await expect(dialog.getByText(/Không tự khai chứng thư cho tài khoản của mình/)).toBeVisible({ timeout: T });
    await expect(dialog.getByRole("button", { name: "Khai chứng thư" })).toHaveCount(0);
    await shoot(page, "a08-chung-thu-cua-minh-1440");
  });

  test("không có user.manage: không có cột chứng thư @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto("/admin/nguoi-dung?msw_role=unit_leader");
    await expect(page.getByText("canbo.gialap2")).toBeVisible({ timeout: T });
    await expect(page.getByRole("button", { name: "Chứng thư" })).toHaveCount(0);
  });
});

test.describe("T2.13d G14 tiêu đề tin rao bán", () => {
  test("land_type chỉ có code: tiêu đề lấy tên từ danh mục, không hiện undefined @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto("/tin/0b6f4c1e-0000-4000-8000-000000000001?msw_land_type=code_only");
    const h1 = page.getByRole("heading", { level: 1 });
    await expect(h1).toContainText(/ — /, { timeout: T });
    await expect(h1).not.toContainText("undefined");
    await shoot(page, "c04-tieu-de-land-type-chi-co-code-1440");
  });
});
