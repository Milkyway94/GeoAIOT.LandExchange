import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { signAndSubmit, walkToSign } from "./c09-walk";

// T2.13f (ghi nhận G-SR-UNVERIFIABLE của V2 lần 4): yêu cầu ký kết thúc rejected/provider_mismatch như
// document-service thật khi chứng thư công dân không mang số định danh (QT-SR6) — công dân phải thấy hướng dẫn dùng
// chứng thư có số định danh hoặc nộp tại quầy. Dữ liệu giả lập MSW.
// Chạy: pnpm exec playwright test -c tests/screens/t213f.config.ts — ảnh vào reports/screens/T2.13f/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T2.13f");
mkdirSync(OUT, { recursive: true });

const T = 30_000;

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

test("C-09 bước 5: yêu cầu ký bị từ chối provider_mismatch @1440", async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 });
  await walkToSign(page, "provider_mismatch");
  await signAndSubmit(page);
  const alert = page.getByRole("alert").filter({ hasText: /Chưa ký được/ });
  await expect(alert).toBeVisible({ timeout: T });
  await expect(alert).toContainText(/số định danh \(số căn cước\)/);
  await expect(alert).toContainText(/nộp hồ sơ tại quầy/);
  await shoot(page, "c09-buoc-5-yeu-cau-ky-provider-mismatch-1440");
});
