import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T4.7: màn quản trị còn lại (A-09, A-12..A-21), xử lý khiếu nại và C-14 ở 1440 và 390. Dữ liệu giả lập MSW.
// Chạy: pnpm exec playwright test -c tests/screens/t47.config.ts — ảnh vào reports/screens/T4.7/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T4.7");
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
  { name: "A-09-Reports", path: "/admin/bao-cao", role: "unit_leader", ready: "Xu hướng giao dịch 12 tháng gần nhất" },
  { name: "A-12-Settings", path: "/admin/cai-dat", role: "system_admin", ready: "Lớp ghi mốc sổ cái" },
  { name: "A-12-Settings-unit_leader-forbidden", path: "/admin/cai-dat", role: "unit_leader", ready: "không có quyền" },
  { name: "A-13-AddressMapping", path: "/admin/ban-do-dia-chi", role: "verification_officer", ready: "Bảng ánh xạ đơn vị hành chính" },
  { name: "A-15-FormTemplates", path: "/admin/bieu-mau", role: "unit_leader", ready: "Biểu mẫu hành chính", click: "Xem mẫu form_change_registration" },
  { name: "A-16-OfficerSessions", path: "/admin/phien-dang-nhap", role: "unit_leader", ready: "Phiên của bạn" },
  { name: "A-17-DataSubjectRequests", path: "/admin/yeu-cau-du-lieu", role: "unit_leader", ready: "Danh sách yêu cầu", click: "Mở yêu cầu YC-GL-0004" },
  { name: "A-17-DataSubjectRequests-system_admin", path: "/admin/yeu-cau-du-lieu", role: "system_admin", ready: "không có quyền" },
  { name: "A-18-RetentionPolicy", path: "/admin/thoi-han-luu-tru", role: "unit_leader", ready: "Nhóm dữ liệu và thời hạn lưu" },
  { name: "A-19-DataQuality", path: "/admin/chat-luong-du-lieu", role: "verification_officer", ready: "Loại lỗi dữ liệu địa chính" },
  { name: "A-20-PeriodicReports", path: "/admin/bao-cao-dinh-ky", role: "unit_leader", ready: "Kỳ báo cáo", click: "Xem trước" },
  { name: "A-21-NewsAdmin", path: "/admin/tin-tuc", role: "unit_leader", ready: "Danh sách tin", click: "Mở tin Hướng dẫn giả lập tra cứu mã xác minh" },
  { name: "Admin-Complaints-verification", path: "/admin/phan-anh", role: "verification_officer", ready: "Danh sách văn bản" },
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

  for (const sc of ["loading", "empty", "error", "forbidden"] as const) {
    test(`A-21 trạng thái ${sc} ${w}px`, async ({ page }) => {
      await page.setViewportSize({ width: w, height: 900 });
      await page.goto(`/admin/tin-tuc?msw_role=unit_leader&msw=${sc}`);
      await page.waitForTimeout(2500);
      await shoot(page, `A-21-NewsAdmin-${sc}-${w}`);
    });
  }

  test(`C-14 Complaints ${w}px`, async ({ page }) => {
    await page.setViewportSize({ width: w, height: 900 });
    await addCitizenSession(page);
    await page.goto("/phan-anh");
    await expect(page.getByRole("heading", { name: "Phản ánh, kiến nghị và khiếu nại" })).toBeVisible({ timeout: T });
    await shoot(page, `C-14-Complaints-${w}`);
    await page.getByRole("tab", { name: /Đã gửi/ }).click();
    await expect(page.getByText("Văn bản bạn đã gửi")).toBeVisible({ timeout: T });
    await shoot(page, `C-14-Complaints-sent-${w}`);
  });
}
