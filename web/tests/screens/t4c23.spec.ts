import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";

// Task 4: C-23 Sổ cái minh bạch (/so-cai) ở 1440 và 390, dữ liệu giả lập MSW theo bảy trường công khai.
// Chạy: pnpm exec playwright test -c tests/screens/t4c23.config.ts — ảnh vào reports/screens/T4.C23/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T4.C23");
mkdirSync(OUT, { recursive: true });

const T = 45_000;
const WIDTHS = [1440, 390] as const;

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

for (const w of WIDTHS) {
  test(`C-23 Sổ cái minh bạch ${w}px`, async ({ page }) => {
    await page.setViewportSize({ width: w, height: 900 });
    await page.goto("/so-cai");
    await expect(page.getByRole("heading", { name: "Sổ cái minh bạch" })).toBeVisible({ timeout: T });
    await expect(page.getByText("#42")).toBeVisible({ timeout: T });
    await shoot(page, `C-23-SoCaiMinhBach-${w}`);
    await page.getByRole("button", { name: /Xem chi tiết lô khối 42/ }).click();
    await expect(page.getByRole("dialog", { name: /Chi tiết lô/ })).toBeVisible({ timeout: T });
    await shoot(page, `C-23-SoCaiMinhBach-detail-${w}`);
  });

  for (const sc of ["empty", "error", "loading", "forbidden"] as const) {
    test(`C-23 Sổ cái minh bạch trạng thái ${sc} ${w}px`, async ({ page }) => {
      await page.setViewportSize({ width: w, height: 900 });
      await page.goto(`/so-cai?msw=${sc}`);
      if (sc === "loading") await page.getByRole("status").first().waitFor({ timeout: T });
      if (sc === "empty") await page.getByText("Chưa có bản ghi nào").waitFor({ timeout: T });
      if (sc === "error") await page.getByText(/Không tải được khối/).waitFor({ timeout: T });
      if (sc === "forbidden") await page.getByText(/Bạn không có quyền/).waitFor({ timeout: T });
      await shoot(page, `C-23-SoCaiMinhBach-${sc}-${w}`);
    });
  }
}
