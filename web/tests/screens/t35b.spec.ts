import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T3.5b: các route cổng công dân không được tràn ngang ở bề rộng điện thoại và máy tính bảng
// (docs/08 mục 8.7: khung điện thoại 390px; docs/07 mục 6.2: < 768px điện thoại). Dữ liệu giả lập (MSW).
// Chạy: pnpm exec playwright test -c tests/screens/t35b.config.ts — ảnh vào reports/screens/T3.5b/.
const PHASE = process.env.SCREENS_PHASE === "truoc" ? "truoc" : "sau";
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T3.5b");
mkdirSync(OUT, { recursive: true });

const WIDTHS = [320, 375, 390, 768] as const;
/** Bề rộng chụp ảnh trước/sau cho verifier (lỗi gốc báo ở 390px). */
const SHOT_WIDTHS: readonly number[] = [320, 390];
const T = 30_000;

interface Route {
  file: string;
  path: string;
  session?: boolean;
  ready: (page: Page) => Promise<void>;
}

const visible = (text: string | RegExp) => async (p: Page) => {
  await expect(p.getByText(text).first()).toBeVisible({ timeout: T });
};
/** Màn có phiên: chờ khối người dùng nạp xong tên công dân (nguồn lỗi tràn ngang ở T3.5). */
const signedIn = (text: string | RegExp) => async (p: Page) => {
  await expect(p.locator(".ct-user__name")).toHaveText("Nguyễn Văn A", { timeout: T });
  await visible(text)(p);
};

const ROUTES: readonly Route[] = [
  { file: "c01-trang-chu", path: "/", ready: async (p) => expect(p.locator("main").first()).toBeVisible({ timeout: T }) },
  { file: "c02-tra-cuu", path: "/tra-cuu", ready: async (p) => expect(p.locator("main").first()).toBeVisible({ timeout: T }) },
  { file: "c05-dang-nhap", path: "/dang-nhap", ready: async (p) => expect(p.getByRole("button", { name: /Đăng nhập bằng VNeID/ })).toBeVisible({ timeout: T }) },
  { file: "c21-tra-cuu-ma", path: "/tra-cuu-ma-xac-minh?ma=GLxacminh0001hopLe-gia-lap", ready: visible("Mã xác minh hợp lệ") },
  { file: "c06-hoan-thien-ho-so", path: "/hoan-thien-ho-so", session: true, ready: visible("Bạn tham gia với tư cách") }, // khung riêng, không có khối người dùng
  { file: "c07-tong-quan", path: "/tong-quan", session: true, ready: signedIn("Giao dịch gần đây") },
  { file: "c08-thua-dat-cua-toi", path: "/thua-dat-cua-toi", session: true, ready: signedIn("032-GL-2025") },
  { file: "c09-chon-hinh-thuc", path: "/ho-so/chon-hinh-thuc", session: true, ready: signedIn(/./) },
  { file: "c09-nop-ho-so", path: "/ho-so/tao?thua=032-GL-2025", session: true, ready: signedIn("Tạo hồ sơ nháp và tiếp tục") },
  { file: "c10-ho-so-cua-toi", path: "/ho-so", session: true, ready: signedIn("GL-HS-0001") },
  { file: "c10-chi-tiet-ho-so", path: "/ho-so/GL-HS-0001", session: true, ready: signedIn("Diễn biến xử lý") },
  { file: "c15-tai-khoan", path: "/tai-khoan", session: true, ready: signedIn("Thông tin định danh") },
  { file: "c16-phan-anh", path: "/phan-anh", session: true, ready: signedIn(/./) },
];

async function overflow(page: Page): Promise<{ scrollWidth: number; innerWidth: number }> {
  return page.evaluate(() => ({ scrollWidth: document.documentElement.scrollWidth, innerWidth: window.innerWidth }));
}

for (const width of WIDTHS) {
  test.describe(`không tràn ngang @${width}`, () => {
    for (const r of ROUTES) {
      test(`${r.file} ${r.path}`, async ({ page }) => {
        await page.setViewportSize({ width, height: 844 });
        if (r.session) await addCitizenSession(page);
        await page.goto(r.path);
        await r.ready(page);
        await page.evaluate(() => document.fonts.ready);
        if (SHOT_WIDTHS.includes(width)) {
          await page.screenshot({ path: resolve(OUT, `${PHASE}-${r.file}-${width}.png`) });
        }
        const m = await overflow(page);
        expect(m.scrollWidth, `scrollWidth ${m.scrollWidth} > innerWidth ${m.innerWidth}`).toBeLessThanOrEqual(m.innerWidth);
      });
    }
  });
}
