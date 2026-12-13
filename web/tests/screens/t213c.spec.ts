import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T2.13c (hợp đồng T2.C8, T2.C9): A-08 trạng thái đã/chưa rà soát theo last_access_review_at; A-11 nhãn
// "Công dân khai" theo reconcile_request_id và quyền xem bằng chứng ghi mốc (audit.read hoặc audit.read_own
// với quyết định của chính mình, CC-187); C-08 meta.ilis_synced_at vắng mặt xử lý như null (QT-P6).
// Dữ liệu giả lập (MSW). Chạy: pnpm exec playwright test -c tests/screens/t213c.config.ts — ảnh vào reports/screens/T2.13c/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T2.13c");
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

const SCREENS: readonly { file: string; path: string; session?: boolean; ready: (p: Page) => Promise<void> }[] = [
  { file: "a08-trang-thai-ra-soat", path: "/admin/nguoi-dung?msw_role=system_admin", ready: text("Đã rà soát") },
  { file: "a11-cong-dan-khai", path: `/admin/tich-hop?ma_loi=e_cert_not_found&loi=${ERR(9)}`, ready: text("Công dân khai") },
  {
    file: "a11-bang-chung-cua-nguoi-khac",
    path: `/admin/tich-hop?trang_thai=all&loi=${ERR(6)}&msw_role=verification_officer`,
    ready: text("Không có quyền xem bằng chứng ghi mốc của quyết định này."),
  },
  {
    file: "c08-chua-co-moc-dong-bo",
    path: "/thua-dat-cua-toi?msw_ilis=unreachable",
    session: true,
    ready: text("Chưa đọc được hệ thống đăng ký đất đai lúc này"),
  },
];

async function open(page: Page, s: (typeof SCREENS)[number]): Promise<void> {
  if (s.session) await addCitizenSession(page);
  await page.goto(s.path);
  await s.ready(page);
}

for (const vp of VIEWPORTS) {
  test.describe(`T2.13c ${vp.name}px`, () => {
    test.use({ viewport: { width: vp.width, height: vp.height } });
    for (const s of SCREENS) {
      test(`${s.file} @${vp.name}`, async ({ page }) => {
        await open(page, s);
        await shoot(page, `${s.file}-${vp.name}`);
      });
    }
  });
}

test.describe("T2.13c thao tác @1440", () => {
  test.use({ viewport: { width: 1440, height: 900 } });

  test("A-08 ghi nhận xong thì tài khoản hiện đã rà soát, không còn nút", async ({ page }) => {
    await page.goto("/admin/nguoi-dung?msw_role=system_admin");
    const row = page.getByRole("row", { name: /Cán bộ giả lập số 2/ });
    await expect(row.getByText("Chưa rà soát")).toBeVisible();
    await row.getByRole("button", { name: "Ghi nhận rà soát" }).click();
    const dialog = page.getByRole("dialog");
    await dialog.getByLabel(/Giữ nguyên quyền/).check();
    await dialog.getByRole("button", { name: "Ghi nhận đã rà soát" }).click();
    await expect(dialog).toHaveCount(0);
    await expect(row.getByText("Đã rà soát")).toBeVisible();
    await expect(row.getByRole("button", { name: "Ghi nhận rà soát" })).toHaveCount(0);
    await shoot(page, "a08-sau-ghi-nhan-1440");
  });

  test("A-11 cán bộ xác thực mở bằng chứng quyết định của chính mình", async ({ page }) => {
    await page.goto(`/admin/tich-hop?ma_loi=e_cert_not_found&loi=${ERR(8)}&msw_role=verification_officer`);
    await page.getByLabel(/Không cần sửa ở đâu/).check();
    await page.getByLabel(/Ghi chú căn cứ/).fill("Đợt đồng bộ sau đã khớp số Giấy chứng nhận.");
    await page.getByRole("button", { name: "Ghi quyết định xử lý" }).click();
    await page.getByRole("button", { name: "Xem bằng chứng ghi mốc" }).click();
    await expect(page.getByText(/đã nối chuỗi băm nội bộ/)).toBeVisible();
    await shoot(page, "a11-bang-chung-cua-minh-1440");
  });
});

test.describe("T2.13c axe", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const s of SCREENS) {
    test(`axe ${s.file}`, async ({ page }) => {
      await open(page, s);
      const r = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa"]).analyze();
      expect(r.violations.map((v) => `${v.id}: ${v.nodes.length}`)).toEqual([]);
    });
  }
});
