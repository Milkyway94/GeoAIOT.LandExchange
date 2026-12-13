import { expect, type Page } from "@playwright/test";
import { addCitizenSession } from "./citizen-session";

// Đi qua C-09 tới bước 5 với MSW (tách từ t213e.spec.ts để T2.13f dùng lại).
const T = 30_000;

/** Đi từ bước 1 tới bước 5 của C-09 (hồ sơ nháp nằm trong bộ nhớ MSW của trang nên phải đi trong cùng trang). */
export async function walkToSign(page: Page, sign: string): Promise<void> {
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

export async function signAndSubmit(page: Page): Promise<void> {
  await page.getByLabel(/Tôi cam đoan/).check();
  await page.getByRole("button", { name: /Ký số và gửi hồ sơ/ }).click();
}
