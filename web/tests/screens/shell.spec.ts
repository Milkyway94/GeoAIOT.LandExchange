import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";

const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T1.5");
mkdirSync(OUT, { recursive: true });

const VIEWPORTS = [
  { name: "1440", width: 1440, height: 900 },
  { name: "375", width: 375, height: 812 },
] as const;

interface Shot {
  file: string;
  path: string;
  /** Phần tử chờ có mặt trước khi chụp (dữ liệu đã nạp). */
  ready: (page: Page) => Promise<void>;
}

const SHOTS: readonly Shot[] = [
  {
    file: "cong-dan-trang-chu",
    path: "/",
    ready: async (p) => {
      await expect(p.getByText("Đất nông nghiệp, xã Nhơn Ái")).toBeVisible();
    },
  },
  {
    file: "cong-dan-trang-chu-loi",
    path: "/?msw=error",
    ready: async (p) => {
      await expect(p.getByText("Không tải được khối “Thông tin giao dịch công khai”")).toBeVisible();
    },
  },
  {
    file: "cong-dan-trang-chu-rong",
    path: "/?msw=empty",
    ready: async (p) => {
      await expect(p.getByText("Chưa có tin rao bán nào được công bố")).toBeVisible();
    },
  },
  {
    file: "cong-dan-trang-chu-dang-tai",
    path: "/?msw=loading",
    ready: async (p) => {
      await expect(p.getByRole("status").first()).toBeAttached();
    },
  },
  {
    file: "cong-dan-trang-chu-khong-co-quyen",
    path: "/?msw=forbidden",
    ready: async (p) => {
      await expect(p.getByText(/Bạn không có quyền/).first()).toBeVisible();
    },
  },
  {
    file: "cong-dan-dang-nhap",
    path: "/dang-nhap",
    ready: async (p) => {
      await expect(p.getByRole("button", { name: /Đăng nhập bằng VNeID/ })).toBeVisible();
    },
  },
  {
    file: "quan-tri-tong-quan",
    path: "/admin",
    ready: async (p) => {
      await expect(p.getByText("VNPT iLIS")).toBeVisible();
    },
  },
  {
    file: "quan-tri-tong-quan-loi",
    path: "/admin?msw=error",
    ready: async (p) => {
      await expect(p.getByText("Không tải được khối “Trạng thái hệ thống”")).toBeVisible();
    },
  },
  {
    file: "quan-tri-tong-quan-khong-co-quyen",
    path: "/admin?msw=forbidden",
    ready: async (p) => {
      await expect(p.getByText("Bạn không có quyền xem trạng thái đầu nối")).toBeVisible();
    },
  },
  {
    file: "quan-tri-chua-dang-nhap",
    path: "/admin?msw=unauthorized",
    ready: async (p) => {
      await expect(p.getByText("Cần đăng nhập bằng tài khoản cán bộ")).toBeVisible();
    },
  },
  {
    file: "quan-tri-man-chua-dung",
    // /admin/ho-so đã dựng ở T2.9; dùng một màn còn chưa dựng.
    path: "/admin/tai-chinh",
    ready: async (p) => {
      await expect(p.getByText("Màn hình này chưa được dựng")).toBeVisible();
    },
  },
  {
    file: "quan-tri-he-thong-bi-chan",
    path: "/admin/ho-so?msw_role=system_admin",
    ready: async (p) => {
      await expect(p.getByText(/Bạn không có quyền vào màn/)).toBeVisible();
    },
  },
];

for (const vp of VIEWPORTS) {
  test.describe(`khung ${vp.name}px`, () => {
    test.use({ viewport: { width: vp.width, height: vp.height } });
    for (const shot of SHOTS) {
      test(`${shot.file} @${vp.name}`, async ({ page }) => {
        await page.goto(shot.path);
        await shot.ready(page);
        await page.evaluate(() => document.fonts.ready);
        await page.screenshot({ path: resolve(OUT, `${shot.file}-${vp.name}.png`), fullPage: true });
      });
    }
  });
}

test("cổng công dân không có ô mật khẩu và chỉ có đường VNeID", async ({ page }) => {
  await page.goto("/dang-nhap");
  await expect(page.locator('input[type="password"]')).toHaveCount(0);
  // Chỉ hai nút: chuyển chế độ sáng/tối và đăng nhập VNeID.
  await expect(page.getByRole("button", { name: /Đăng nhập bằng VNeID/ })).toHaveCount(1);
  await expect(page.getByRole("button", { name: /chế độ/ })).toHaveCount(1);
  await expect(page.getByRole("button")).toHaveCount(2);
});

test("route cần phiên chuyển sang đăng nhập kèm tham số quay lại", async ({ page }) => {
  await page.goto("/thua-dat-cua-toi");
  await expect(page).toHaveURL(/\/dang-nhap\?quay_lai=%2Fthua-dat-cua-toi/);
});
