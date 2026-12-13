import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";

// T2.13b: A-08 rà soát quyền, A-10 bộ lọc nhật ký, A-11 ghi mốc quyết định và yêu cầu đối chiếu của công dân.
// Dữ liệu giả lập (MSW). Chạy: pnpm exec playwright test -c tests/screens/t213b.config.ts — ảnh vào reports/screens/T2.13b/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T2.13b");
mkdirSync(OUT, { recursive: true });

const ERR = (n: number) => `5e2b0000-0000-4000-8000-${String(n).padStart(12, "0")}`;

const VIEWPORTS = [
  { name: "1440", width: 1440, height: 900 },
  { name: "1024", width: 1024, height: 900 },
  { name: "768", width: 768, height: 1024 },
] as const;

const text = (t: string | RegExp) => async (p: Page) => {
  await expect(p.getByText(t).first()).toBeVisible();
};

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

const SCREENS: readonly { file: string; path: string; ready: (p: Page) => Promise<void> }[] = [
  { file: "a08-ra-soat-quyen", path: "/admin/nguoi-dung?msw_role=system_admin", ready: text("Ghi nhận rà soát") },
  { file: "a10-bo-loc", path: "/admin/nhat-ky?ngay=2026-12-13", ready: text("Lớp 2 — Mạng Besu riêng của thành phố") },
  { file: "a11-chua-doc-duoc-ghi-moc", path: `/admin/tich-hop?trang_thai=all&loi=${ERR(7)}`, ready: text("Chưa đọc được trạng thái ghi mốc") },
  { file: "a11-cong-dan-khai", path: `/admin/tich-hop?ma_loi=e_cert_not_found&loi=${ERR(9)}`, ready: text("Công dân khai") },
];

for (const vp of VIEWPORTS) {
  test.describe(`T2.13b ${vp.name}px`, () => {
    test.use({ viewport: { width: vp.width, height: vp.height } });
    for (const s of SCREENS) {
      test(`${s.file} @${vp.name}`, async ({ page }) => {
        await page.goto(s.path);
        await s.ready(page);
        await shoot(page, `${s.file}-${vp.name}`);
      });
    }
  });
}

test.describe("T2.13b thao tác @1440", () => {
  test.use({ viewport: { width: 1440, height: 900 } });

  test("A-08 ghi nhận rà soát và đóng đợt", async ({ page }) => {
    await page.goto("/admin/nguoi-dung?msw_role=system_admin");
    await page.getByRole("button", { name: "Ghi nhận rà soát" }).first().click();
    await expect(page.getByRole("dialog").getByText("Kết quả rà soát")).toBeVisible();
    await shoot(page, "a08-ghi-nhan-hop-thoai-1440");
    await page.getByRole("dialog").getByRole("button", { name: "Huỷ" }).click();
    await page.getByRole("button", { name: "Đóng đợt" }).click();
    const dialog = page.getByRole("dialog");
    await dialog.getByRole("button", { name: "Đóng đợt" }).click();
    await expect(dialog.getByText(/lý do đóng đợt/)).toBeVisible();
    await shoot(page, "a08-dong-dot-thieu-ghi-chu-1440");
  });

  test("A-10 IP sai dạng báo lỗi tại ô; không có nút Xuất nhật ký", async ({ page }) => {
    await page.goto("/admin/nhat-ky?ngay=2026-12-13");
    await expect(page.getByRole("button", { name: "Xuất nhật ký" })).toHaveCount(0);
    await page.getByLabel("Địa chỉ IP hoặc dải CIDR").fill("10.0.0.300");
    await page.getByRole("button", { name: "Lọc" }).click();
    await expect(page.getByText(/dải CIDR \(ví dụ/)).toBeVisible();
    await shoot(page, "a10-ip-sai-dang-1440");
    await page.goto("/admin/nhat-ky?ngay=2026-12-13&ip=10.0.0.0%2F24&nguoi=officer");
    await expect(page.getByText("GL-HS-2026-0005")).toBeVisible();
    await expect(page.getByText("192.0.2.44")).toHaveCount(0);
    await shoot(page, "a10-loc-ip-cidr-1440");
  });

  test("A-11 bằng chứng ghi mốc theo dòng nhật ký quyết định", async ({ page }) => {
    await page.goto(`/admin/tich-hop?trang_thai=all&loi=${ERR(6)}`);
    await page.getByRole("button", { name: "Xem bằng chứng ghi mốc" }).click();
    await expect(page.getByText("Mã băm bản ghi")).toBeVisible();
    await shoot(page, "a11-bang-chung-ghi-moc-1440");
  });

  test("A-11 không tìm thấy GCN: ba hành động, chọn không xử lý thì đang chờ ghi mốc", async ({ page }) => {
    await page.goto(`/admin/tich-hop?ma_loi=e_cert_not_found&loi=${ERR(8)}&msw_role=verification_officer`);
    await expect(page.locator('input[name="resolution_action"]')).toHaveCount(3);
    await page.getByLabel(/Không cần sửa ở đâu/).check();
    await page.getByLabel(/Ghi chú căn cứ/).fill("Đợt đồng bộ sau đã khớp số Giấy chứng nhận.");
    await page.getByRole("button", { name: "Ghi quyết định xử lý" }).click();
    await expect(page.getByText("Đã ghi quyết định xử lý")).toBeVisible();
    await expect(page.getByRole("status").getByText("Đang chờ ghi mốc")).toBeVisible();
    await shoot(page, "a11-khong-xu-ly-ket-qua-1440");
  });
});

test.describe("T2.13b axe", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const s of SCREENS) {
    test(`axe ${s.file}`, async ({ page }) => {
      await page.goto(s.path);
      await s.ready(page);
      const r = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa"]).analyze();
      expect(r.violations.map((v) => `${v.id}: ${v.nodes.length}`)).toEqual([]);
    });
  }
});
