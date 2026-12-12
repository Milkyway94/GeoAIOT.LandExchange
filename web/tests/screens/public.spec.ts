import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";

// T1.10: tám màn công khai và /ho-so, chụp ở ba bề rộng cho verifier so với artboard. Dữ liệu là giả lập (MSW).
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T1.10");
mkdirSync(OUT, { recursive: true });

const VIEWPORTS = [
  { name: "1440", width: 1440, height: 900 },
  { name: "768", width: 768, height: 1024 },
  { name: "375", width: 375, height: 812 },
] as const;

const PUBLISHED_ID = "0b6f4c1e-0000-4000-8000-000000000001";
const PENDING_ID = "0b6f4c1e-0000-4000-8000-000000000003";

interface Shot {
  file: string;
  path: string;
  /** Cần cookie phiên công dân (route có middleware chặn). */
  session?: boolean;
  ready: (page: Page) => Promise<void>;
}

const visible = (text: string | RegExp) => async (p: Page) => {
  await expect(p.getByText(text).first()).toBeVisible();
};

/** Trạng thái bình thường của từng màn: chụp ở cả ba bề rộng và kiểm axe. */
const NORMAL: readonly Shot[] = [
  { file: "c01-trang-chu", path: "/", ready: visible("Phạm vi triển khai") },
  { file: "c02-tra-cuu", path: "/tra-cuu", ready: visible("5 kết quả") },
  {
    file: "c03-ban-do",
    path: "/ban-do",
    ready: async (p) => {
      await expect(p.getByText(/thửa trong khung nhìn/).first()).toBeVisible();
      // Ghim giá là phần tử DOM do MapLibre gắn sau khi bản đồ nạp xong.
      await expect(p.locator(".mp-pin").first()).toBeVisible({ timeout: 30_000 });
    },
  },
  { file: "c04-chi-tiet-tin", path: `/tin/${PUBLISHED_ID}`, ready: visible("Đủ 4/4 khoản Điều 55 và kiểm bổ sung") },
  { file: "c04-chi-tiet-tin-dang-cho", path: `/tin/${PENDING_ID}`, ready: visible("Đang chờ ghi mốc") },
  { file: "c12-gia-dat", path: "/gia-dat", ready: visible("Vị trí 1") },
  { file: "c13-huong-dan", path: "/huong-dan?tab=huong-dan", ready: visible(/hướng dẫn$/) },
  { file: "c16-dieu-khoan", path: "/dieu-khoan", ready: visible("Mục lục") },
  { file: "c22-tin-tuc", path: "/tin-tuc", ready: visible(/\d+ tin$/) },
  { file: "c22-chi-tiet-tin", path: "/tin-tuc/gia-lap-trien-khai-san", ready: visible("Triển khai Sàn giao dịch đất đai điện tử (tin giả lập)") },
  { file: "c07-ho-so", path: "/ho-so", session: true, ready: visible("Bị từ chối") },
];

const forbidden = visible(/Bạn không có quyền/);
const loading = async (p: Page) => {
  await expect(p.getByRole("status").first()).toBeAttached();
};

/** Bốn trạng thái còn lại của từng màn, chụp ở 1440. */
const STATES: readonly Shot[] = [
  { file: "c02-tra-cuu-rong", path: "/tra-cuu?msw=empty", ready: visible("Chưa có tin rao bán nào được công bố") },
  { file: "c02-tra-cuu-loi", path: "/tra-cuu?msw=error", ready: visible("Không tải được khối “Kết quả tra cứu”") },
  { file: "c02-tra-cuu-khong-co-quyen", path: "/tra-cuu?msw=forbidden", ready: forbidden },
  { file: "c02-tra-cuu-dang-tai", path: "/tra-cuu?msw=loading", ready: loading },
  { file: "c03-ban-do-rong", path: "/ban-do?msw=empty", ready: visible("Không có thửa đất nào trong khung nhìn") },
  { file: "c03-ban-do-loi", path: "/ban-do?msw=error", ready: visible("Không tải được khối “Thửa đất trong khung nhìn”") },
  { file: "c03-ban-do-khong-co-quyen", path: "/ban-do?msw=forbidden", ready: forbidden },
  { file: "c03-ban-do-dang-tai", path: "/ban-do?msw=loading", ready: loading },
  { file: "c04-chi-tiet-tin-khong-tim-thay", path: "/tin/khong-ton-tai", ready: visible("Không tìm thấy tin rao bán") },
  { file: "c04-chi-tiet-tin-loi", path: `/tin/${PUBLISHED_ID}?msw=error`, ready: visible("Không tải được khối “Chi tiết tin rao bán”") },
  { file: "c04-chi-tiet-tin-khong-co-quyen", path: `/tin/${PUBLISHED_ID}?msw=forbidden`, ready: forbidden },
  { file: "c04-chi-tiet-tin-dang-tai", path: `/tin/${PUBLISHED_ID}?msw=loading`, ready: loading },
  { file: "c12-gia-dat-rong", path: "/gia-dat?msw=empty", ready: visible("Tuyến đường chưa có trong bảng giá") },
  { file: "c12-gia-dat-loi", path: "/gia-dat?msw=error", ready: visible("Không tải được khối “Bảng giá đất”") },
  { file: "c12-gia-dat-khong-co-quyen", path: "/gia-dat?msw=forbidden", ready: forbidden },
  { file: "c12-gia-dat-dang-tai", path: "/gia-dat?msw=loading", ready: loading },
  { file: "c13-huong-dan-thu-tuc-rong", path: "/huong-dan", ready: visible("Danh mục thủ tục hành chính chưa được công bố trên sàn") },
  { file: "c13-huong-dan-rong", path: "/huong-dan?tab=huong-dan&msw=empty", ready: visible("Chưa có hướng dẫn nào được công bố") },
  { file: "c13-huong-dan-loi", path: "/huong-dan?tab=huong-dan&msw=error", ready: visible("Không tải được khối “Hướng dẫn sử dụng sàn”") },
  { file: "c13-huong-dan-khong-co-quyen", path: "/huong-dan?tab=huong-dan&msw=forbidden", ready: forbidden },
  { file: "c13-huong-dan-dang-tai", path: "/huong-dan?tab=huong-dan&msw=loading", ready: loading },
  { file: "c16-dieu-khoan-chua-cong-bo", path: "/dieu-khoan?van-ban=chinh-sach-bao-mat", ready: visible("Chính sách bảo mật chưa được công bố") },
  { file: "c16-dieu-khoan-loi", path: "/dieu-khoan?msw=error", ready: visible("Không tải được khối “Điều khoản sử dụng”") },
  { file: "c16-dieu-khoan-khong-co-quyen", path: "/dieu-khoan?msw=forbidden", ready: forbidden },
  { file: "c16-dieu-khoan-dang-tai", path: "/dieu-khoan?msw=loading", ready: loading },
  { file: "c22-tin-tuc-rong", path: "/tin-tuc?msw=empty", ready: visible("Chưa có tin trong chuyên mục này") },
  { file: "c22-tin-tuc-loi", path: "/tin-tuc?msw=error", ready: visible("Không tải được khối “Tin tức”") },
  { file: "c22-tin-tuc-khong-co-quyen", path: "/tin-tuc?msw=forbidden", ready: forbidden },
  { file: "c22-tin-tuc-dang-tai", path: "/tin-tuc?msw=loading", ready: loading },
  { file: "c22-tin-da-thu-hoi", path: "/tin-tuc/gia-lap-tin-da-thu-hoi", ready: visible("Tin đã thu hồi") },
  { file: "c07-ho-so-rong", path: "/ho-so?msw=empty", session: true, ready: visible("Bạn chưa có hồ sơ nào") },
  { file: "c07-ho-so-loi", path: "/ho-so?msw=error", session: true, ready: visible("Không tải được khối “Hồ sơ của tôi”") },
  { file: "c07-ho-so-khong-co-quyen", path: "/ho-so?msw=forbidden", session: true, ready: forbidden },
  { file: "c07-ho-so-dang-tai", path: "/ho-so?msw=loading", session: true, ready: loading },
];

async function open(page: Page, shot: Shot): Promise<void> {
  if (shot.session) {
    // CẦN CHỐT: T2.1 — tên cookie phiên công dân; ở đây chỉ để qua middleware khi chụp ảnh.
    await page.context().addCookies([{ name: "san_citizen_session", value: "gia-lap", domain: "localhost", path: "/" }]);
  }
  await page.goto(shot.path);
  await shot.ready(page);
  await page.evaluate(() => document.fonts.ready);
}

for (const vp of VIEWPORTS) {
  test.describe(`công khai ${vp.name}px`, () => {
    test.use({ viewport: { width: vp.width, height: vp.height } });
    for (const shot of NORMAL) {
      test(`${shot.file} @${vp.name}`, async ({ page }) => {
        await open(page, shot);
        await page.screenshot({ path: resolve(OUT, `${shot.file}-${vp.name}.png`), fullPage: true });
      });
    }
  });
}

test.describe("trạng thái 1440px", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const shot of STATES) {
    test(`${shot.file}`, async ({ page }) => {
      await open(page, shot);
      await page.screenshot({ path: resolve(OUT, `${shot.file}-1440.png`), fullPage: true });
    });
  }
});

test.describe("axe — không có lỗi mức serious, critical", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const shot of NORMAL) {
    test(`axe ${shot.file}`, async ({ page }) => {
      await open(page, shot);
      const result = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
      const bad = result.violations
        .filter((v) => v.impact === "serious" || v.impact === "critical")
        .map((v) => `${v.id} (${v.impact}): ${v.nodes.map((n) => n.target.join(" ")).slice(0, 3).join(" | ")}`);
      expect(bad, bad.join("\n")).toEqual([]);
    });
  }
});

test("cổng công dân không hiển thị mã băm, số khối, validator hay tên lớp sổ cái", async ({ page }) => {
  await page.goto(`/tin/${PUBLISHED_ID}`);
  await expect(page.getByText("Đủ 4/4 khoản Điều 55 và kiểm bổ sung")).toBeVisible();
  const text = await page.locator("main").innerText();
  expect(text).not.toMatch(/0x[0-9a-f]{8}|số khối|validator|Besu|NDAChain|local_hash_chain/i);
  await expect(page.locator('input[type="password"]')).toHaveCount(0);
});
