import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";

// T4.20: màn đổi theo hợp đồng T4.C3 (A-01, A-03, A-09, A-13, A-19, A-21, A-22) và C-05 với cấu hình đọc lúc chạy,
// ở 1440 và 390. Dữ liệu giả lập MSW. Chạy: pnpm exec playwright test -c tests/screens/t420.config.ts
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T4.20");
mkdirSync(OUT, { recursive: true });

const T = 45_000;
const WIDTHS = [1440, 390] as const;

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

interface Screen {
  name: string;
  path: string;
  role: string;
  ready: string;
  click?: string;
}

const SCREENS: readonly Screen[] = [
  { name: "A-01-AdminDashboard", path: "/admin", role: "unit_leader", ready: "Mở danh sách xử lý" },
  { name: "A-03-CaseDetail", path: "/admin/ho-so/GL-HS-2026-0001", role: "unit_leader", ready: "Mở xử lý phản ánh, khiếu nại" },
  { name: "A-09-Reports", path: "/admin/bao-cao", role: "unit_leader", ready: "Xu hướng giao dịch 12 tháng gần nhất" },
  { name: "A-13-AddressMapping", path: "/admin/ban-do-dia-chi", role: "verification_officer", ready: "Bảng ánh xạ đơn vị hành chính" },
  { name: "A-19-DataQuality", path: "/admin/chat-luong-du-lieu", role: "verification_officer", ready: "Loại lỗi dữ liệu địa chính" },
  { name: "A-21-NewsAdmin-draft-pinned", path: "/admin/tin-tuc", role: "unit_leader", ready: "Danh sách tin", click: "Mở tin Hướng dẫn giả lập tra cứu mã xác minh" },
  { name: "A-21-NewsAdmin-published-pinned", path: "/admin/tin-tuc", role: "unit_leader", ready: "Danh sách tin", click: "Mở tin Thông báo giả lập về lịch tiếp nhận hồ sơ" },
  { name: "A-22-Complaints", path: "/admin/phan-anh", role: "unit_leader", ready: "Danh sách văn bản" },
  { name: "A-22-Complaints-system_admin-forbidden", path: "/admin/phan-anh", role: "system_admin", ready: "không có quyền" },
];

for (const w of WIDTHS) {
  for (const s of SCREENS) {
    test(`${s.name} ${w}px`, async ({ page }) => {
      await page.setViewportSize({ width: w, height: 900 });
      await page.goto(`${s.path}?msw_role=${s.role}`);
      await expect(page.getByText(s.ready, { exact: false }).first()).toBeVisible({ timeout: T });
      if (s.click) {
        await page.getByRole("button", { name: s.click }).first().click();
        await page.waitForTimeout(400);
      }
      await shoot(page, `${s.name}-${w}`);
    });
  }

  test(`A-21 hộp soạn có ô ghim ${w}px`, async ({ page }) => {
    await page.setViewportSize({ width: w, height: 900 });
    await page.goto("/admin/tin-tuc?msw_role=unit_leader");
    await page.getByRole("button", { name: "Mở tin Hướng dẫn giả lập tra cứu mã xác minh" }).click({ timeout: T });
    await page.getByRole("button", { name: "Sửa bản nháp" }).click();
    await expect(page.getByText("Ghim lên đầu trang tin khi phát hành", { exact: true })).toBeVisible({ timeout: T });
    await page.screenshot({ path: resolve(OUT, `A-21-NewsAdmin-draft-dialog-${w}.png`) });
  });

  for (const sc of ["loading", "empty", "error"] as const) {
    test(`A-22 trạng thái ${sc} ${w}px`, async ({ page }) => {
      await page.setViewportSize({ width: w, height: 900 });
      await page.goto(`/admin/phan-anh?msw_role=unit_leader&msw=${sc}`);
      await page.waitForTimeout(2500);
      await shoot(page, `A-22-Complaints-${sc}-${w}`);
    });
  }

  test(`C-05 đăng nhập, liên kết cổng quản trị theo ADMIN_PORTAL_URL lúc chạy ${w}px`, async ({ page }) => {
    await page.setViewportSize({ width: w, height: 900 });
    await page.goto("/dang-nhap");
    await expect(page.getByRole("link", { name: "cổng quản trị nội bộ" })).toHaveAttribute("href", "https://quan-tri.gia-lap.invalid/admin", { timeout: T });
    await shoot(page, `C-05-Login-runtime-config-${w}`);
  });
}
