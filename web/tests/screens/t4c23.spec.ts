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
    if (w <= 767) {
      // Điện thoại: bảng thành danh sách thẻ, không tràn ngang trang; mọi vùng chạm >= 44px.
      const layout = await page.evaluate(() => {
        const firstRow = document.querySelector("table.lg-table tbody tr");
        const small = [...document.querySelectorAll("button, a, input")]
          .filter((el) => {
            const r = el.getBoundingClientRect();
            const s = getComputedStyle(el);
            return r.width > 0 && r.height > 0 && s.visibility !== "hidden" && s.display !== "none";
          })
          .map((el) => {
            const r = el.getBoundingClientRect();
            return {
              label: (el.getAttribute("aria-label") || el.textContent?.trim() || el.getAttribute("id") || "").slice(0, 30),
              w: Math.round(r.width),
              h: Math.round(r.height),
            };
          })
          .filter((x) => x.w < 44 || x.h < 44);
        return {
          viewport: innerWidth,
          docScrollWidth: document.documentElement.scrollWidth,
          tableWrap: (document.querySelector(".table-wrap") as HTMLElement).scrollWidth,
          rowDisplay: firstRow ? getComputedStyle(firstRow).display : "",
          small,
        };
      });
      expect(layout.docScrollWidth).toBeLessThanOrEqual(layout.viewport);
      expect(layout.tableWrap).toBeLessThanOrEqual(layout.viewport);
      expect(layout.rowDisplay).toBe("block");
      expect(layout.small).toEqual([]);
    }
    await shoot(page, `C-23-SoCaiMinhBach-${w}`);
    await page.getByRole("button", { name: /Xem chi tiết lô khối 42/ }).click();
    await expect(page.getByRole("dialog", { name: /Chi tiết lô/ })).toBeVisible({ timeout: T });
    if (w <= 767) {
      const dialogSmall = await page.evaluate(() => {
        const root = document.querySelector("[role=dialog]") as HTMLElement;
        return [...root.querySelectorAll("button, a")]
          .map((el) => {
            const r = el.getBoundingClientRect();
            return {
              label: (el.getAttribute("aria-label") || el.textContent?.trim() || "").slice(0, 30),
              w: Math.round(r.width),
              h: Math.round(r.height),
            };
          })
          .filter((x) => x.w < 44 || x.h < 44);
      });
      expect(dialogSmall).toEqual([]);
    }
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
