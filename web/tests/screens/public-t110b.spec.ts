import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";

// T1.10b: các màn công khai đổi theo hợp đồng T1.C6 (C-02, C-03, C-04, C-12, C-16, C-22). Dữ liệu giả lập (MSW).
// Chạy riêng: pnpm screens tests/screens/public-t110b.spec.ts — ảnh vào reports/screens/T1.10b/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T1.10b");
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
  ready: (page: Page) => Promise<void>;
}

const visible = (text: string | RegExp) => async (p: Page) => {
  await expect(p.getByText(text).first()).toBeVisible();
};

const priceForm = (p: Page) => p.getByRole("region", { name: "Chọn khu vực tra giá đất" });

/** Trạng thái bình thường của các màn bị đổi: ba bề rộng và axe. */
const NORMAL: readonly Shot[] = [
  {
    file: "c02-tra-cuu-bo-loc-danh-muc",
    path: "/tra-cuu",
    ready: async (p) => {
      await visible("5 kết quả")(p);
      await expect(p.getByLabel("Phường, xã").locator("option", { hasText: "Phường Tân An" })).toHaveCount(1);
      await expect(p.getByLabel("Loại đất").locator("option", { hasText: "(ODT)" })).toHaveCount(1);
    },
  },
  {
    file: "c03-ban-do-ghim-trang-thai",
    path: "/ban-do",
    ready: async (p) => {
      await expect(p.getByText(/thửa trong khung nhìn/).first()).toBeVisible();
      await expect(p.locator(".mp-pin--e").first()).toBeVisible({ timeout: 30_000 });
    },
  },
  { file: "c04-chi-tiet-tin-cho-ma-xac-minh", path: `/tin/${PUBLISHED_ID}`, ready: visible("Đủ 4/4 khoản Điều 55 và kiểm bổ sung") },
  { file: "c04-chi-tiet-tin-chua-kiem-bo-sung", path: `/tin/${PENDING_ID}`, ready: visible("Chưa kiểm") },
  {
    file: "c12-gia-dat-theo-khu-vuc",
    path: "/gia-dat",
    ready: async (p) => {
      await visible("Đường giả lập số 1 — Phường Tân An")(p);
      await visible("— đang xem")(p);
    },
  },
  { file: "c16-dieu-khoan-phien-ban", path: "/dieu-khoan", ready: visible(/chưa công bố ngày hiệu lực/) },
  { file: "c22-tin-tuc-so-theo-chuyen-muc", path: "/tin-tuc", ready: async (p) => expect(p.getByRole("tab").first()).toHaveText(/Tất cả\s*5/) },
];

/** Trạng thái riêng và bốn trạng thái chung của các màn bị đổi, chụp ở 1440. */
const STATES: readonly Shot[] = [
  { file: "c12-gia-dat-rong", path: "/gia-dat?msw=empty", ready: visible("Tuyến đường chưa có trong bảng giá") },
  { file: "c12-gia-dat-loi", path: "/gia-dat?msw=error", ready: visible("Không tải được khối “Bảng giá đất”") },
  { file: "c12-gia-dat-khong-co-quyen", path: "/gia-dat?msw=forbidden", ready: visible(/Bạn không có quyền/) },
  {
    file: "c12-gia-dat-dang-tai",
    path: "/gia-dat?msw=loading",
    ready: async (p) => expect(p.getByRole("status").first()).toBeAttached(),
  },
  { file: "c16-dieu-khoan-phien-ban-cu", path: "/dieu-khoan?phien-ban=1", ready: visible(/Bạn đang xem phiên bản 1/) },
  { file: "c22-tin-da-thu-hoi-nguoi-quyet-dinh", path: "/tin-tuc/gia-lap-tin-da-thu-hoi", ready: visible(/Người quyết định:/) },
  { file: "c02-tra-cuu-loc-phuong-rong", path: "/tra-cuu?phuong-xa=GL-ST", ready: visible(/Đang áp: Phường Sóc Trăng/) },
];

async function open(page: Page, shot: Shot): Promise<void> {
  await page.goto(shot.path);
  await shot.ready(page);
  await page.evaluate(() => document.fonts.ready);
}

for (const vp of VIEWPORTS) {
  test.describe(`T1.10b ${vp.name}px`, () => {
    test.use({ viewport: { width: vp.width, height: vp.height } });
    for (const shot of NORMAL) {
      test(`${shot.file} @${vp.name}`, async ({ page }) => {
        await open(page, shot);
        await page.screenshot({ path: resolve(OUT, `${shot.file}-${vp.name}.png`), fullPage: true });
      });
    }
  });
}

test.describe("T1.10b trạng thái 1440px", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const shot of STATES) {
    test(shot.file, async ({ page }) => {
      await open(page, shot);
      await page.screenshot({ path: resolve(OUT, `${shot.file}-1440.png`), fullPage: true });
    });
  }

  test("c12 tra theo thửa: PRICE_REFERENCE_UNAVAILABLE và giá tham chiếu", async ({ page }) => {
    await page.goto("/gia-dat");
    await visible("Đường giả lập số 1 — Phường Tân An")(page);
    const input = page.getByLabel("Hoặc tra theo thửa đất:");
    await input.fill("312-GL-2026");
    await page.getByRole("button", { name: "Tra giá thửa" }).click();
    await visible("Chưa xác định được giá tham chiếu theo bảng giá đất cho thửa đất này.")(page);
    await page.screenshot({ path: resolve(OUT, "c12-gia-tham-chieu-chua-xac-dinh-1440.png"), fullPage: true });
    await input.fill("148-GL-2026");
    await page.getByRole("button", { name: "Tra giá thửa" }).click();
    await visible("1.159.200.000 đồng")(page);
    await page.screenshot({ path: resolve(OUT, "c12-gia-tham-chieu-thua-1440.png"), fullPage: true });
  });

  test("c12 vùng chưa có hệ số K: không hiển thị số", async ({ page }) => {
    await page.goto("/gia-dat");
    await visible("Đường giả lập số 1 — Phường Tân An")(page);
    const form = priceForm(page);
    await form.getByLabel(/Phường \/ Xã/).selectOption("GL-NK");
    await expect(form.getByLabel(/Đường \/ Khu vực/).locator("option", { hasText: "chưa có hệ số K" })).toHaveCount(1);
    await form.getByLabel(/Đường \/ Khu vực/).selectOption("GL-NK-02");
    await form.getByRole("button", { name: "Tra cứu" }).click();
    await visible("Chưa có hệ số K, vùng giá hoặc vị trí hiệu lực")(page);
    await expect(page.getByText("Vị trí 1")).toHaveCount(0);
    await page.screenshot({ path: resolve(OUT, "c12-gia-dat-chua-co-he-so-k-1440.png"), fullPage: true });
  });

  test("c03 tìm địa chỉ: ứng viên geocode", async ({ page }) => {
    await page.goto("/ban-do");
    await page.getByLabel("Tìm địa chỉ, số thửa").fill("Tân An");
    await page.getByRole("button", { name: "Áp dụng bộ lọc" }).click();
    await expect(page.getByRole("button", { name: "Phường Tân An", exact: true })).toBeVisible();
    await page.screenshot({ path: resolve(OUT, "c03-ban-do-tim-dia-chi-1440.png"), fullPage: true });
  });
});

test.describe("T1.10b axe — không có lỗi mức serious, critical", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const shot of [...NORMAL, ...STATES]) {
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

test("T1.10b: cổng công dân không hiển thị mã băm, số khối, validator, tên lớp sổ cái hay ô mật khẩu", async ({ page }) => {
  for (const id of [PUBLISHED_ID, PENDING_ID]) {
    await page.goto(`/tin/${id}`);
    await expect(page.getByText("Ghi mốc trên sổ cái điện tử")).toBeVisible();
    await expect(page.getByText("Đang chờ ghi mốc").first()).toBeVisible();
    const text = await page.locator("main").innerText();
    expect(text).not.toMatch(/0x[0-9a-f]{8}|số khối|validator|Besu|NDAChain|local_hash_chain|cơ quan cùng xác nhận/i);
    await expect(page.locator('input[type="password"]')).toHaveCount(0);
  }
});
