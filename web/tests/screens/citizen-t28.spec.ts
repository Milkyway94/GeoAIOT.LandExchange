import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T2.8: tám màn cổng công dân (C-05, C-06, C-07, C-08, C-09, C-10, C-15, C-21). Dữ liệu giả lập (MSW).
// Chạy riêng: pnpm screens tests/screens/citizen-t28.spec.ts — ảnh vào reports/screens/T2.8/.
// SCREENS_OUT_DIR (cấu hình t213.config.ts) đổi thư mục ảnh để không ghi đè ảnh của task cũ.
const OUT = process.env.SCREENS_OUT_DIR ? resolve(process.env.SCREENS_OUT_DIR, "citizen-t28") : resolve(__dirname, "..", "..", "..", "reports", "screens", "T2.8");
mkdirSync(OUT, { recursive: true });

const VIEWPORTS = [
  { name: "1440", width: 1440, height: 900 },
  { name: "768", width: 768, height: 1024 },
  { name: "375", width: 375, height: 812 },
] as const;

const VALID_CODE = "GLxacminh0001hopLe-gia-lap";
const MISMATCH_CODE = "GLxacminh0002saiLech-gia-lap";

interface Shot {
  file: string;
  path: string;
  session?: boolean;
  ready: (page: Page) => Promise<void>;
}

const visible = (text: string | RegExp) => async (p: Page) => {
  await expect(p.getByText(text).first()).toBeVisible({ timeout: 30_000 });
};
const forbidden = visible(/Bạn không có quyền/);
const errorState = async (p: Page) => {
  await expect(p.getByRole("button", { name: "Thử lại" }).first()).toBeVisible({ timeout: 30_000 });
};
const loading = async (p: Page) => {
  await expect(p.locator(".state, .skeleton, [role='status']").first()).toBeAttached({ timeout: 30_000 });
};
const expired = visible("Đăng nhập lại bằng VNeID");

const NORMAL: readonly Shot[] = [
  { file: "c05-dang-nhap", path: "/dang-nhap", ready: async (p) => expect(p.getByRole("button", { name: /Đăng nhập bằng VNeID/ })).toBeVisible() },
  { file: "c06-hoan-thien-ho-so", path: "/hoan-thien-ho-so", session: true, ready: visible("Bạn tham gia với tư cách") },
  { file: "c07-tong-quan", path: "/tong-quan", session: true, ready: async (p) => {
    await visible("Xin chào, Nguyễn Văn A")(p);
    await visible("Giao dịch gần đây")(p);
  } },
  { file: "c08-thua-dat-cua-toi", path: "/thua-dat-cua-toi", session: true, ready: visible("032-GL-2025") },
  { file: "c09-nop-ho-so-buoc-1", path: "/ho-so/tao?thua=032-GL-2025", session: true, ready: visible("Tạo hồ sơ nháp và tiếp tục") },
  { file: "c10-chi-tiet-ho-so", path: "/ho-so/GL-HS-0001", session: true, ready: visible("Diễn biến xử lý") },
  { file: "c15-tai-khoan", path: "/tai-khoan", session: true, ready: visible("Thông tin định danh") },
  { file: "c21-tra-cuu-ma-hop-le", path: `/tra-cuu-ma-xac-minh?ma=${VALID_CODE}`, ready: visible("Mã xác minh hợp lệ") },
];

const STATES: readonly Shot[] = [
  { file: "c06-hoan-thien-loi", path: "/hoan-thien-ho-so?msw=error", session: true, ready: errorState },
  { file: "c07-tong-quan-dang-tai", path: "/tong-quan?msw=loading", session: true, ready: loading },
  { file: "c07-tong-quan-rong", path: "/tong-quan?msw=empty", session: true, ready: visible("Bạn chưa có hồ sơ giao dịch nào") },
  { file: "c07-tong-quan-loi", path: "/tong-quan?msw=error", session: true, ready: errorState },
  { file: "c07-tong-quan-khong-co-quyen", path: "/tong-quan?msw=forbidden", session: true, ready: forbidden },
  { file: "c07-tong-quan-het-phien", path: "/tong-quan?msw=unauthorized", session: true, ready: expired },
  { file: "c08-thua-dat-dang-tai", path: "/thua-dat-cua-toi?msw=loading", session: true, ready: loading },
  { file: "c08-thua-dat-rong", path: "/thua-dat-cua-toi?msw=empty", session: true, ready: visible("Chưa có thửa đất nào đứng tên bạn") },
  { file: "c08-thua-dat-loi", path: "/thua-dat-cua-toi?msw=error", session: true, ready: errorState },
  { file: "c08-thua-dat-khong-co-quyen", path: "/thua-dat-cua-toi?msw=forbidden", session: true, ready: forbidden },
  { file: "c09-nop-ho-so-chon-thua", path: "/ho-so/tao", session: true, ready: visible("Chọn thửa đất để tiếp tục") },
  { file: "c09-nop-ho-so-loi", path: "/ho-so/tao?msw=error", session: true, ready: errorState },
  { file: "c10-tu-choi", path: "/ho-so/GL-HS-0003", session: true, ready: visible("Gửi khiếu nại") },
  { file: "c10-tra-lai", path: "/ho-so/GL-HS-0004", session: true, ready: visible("Nộp hồ sơ mới") },
  { file: "c10-yeu-cau-bo-sung", path: "/ho-so/GL-HS-0002", session: true, ready: visible("Gửi giấy tờ bổ sung") },
  { file: "c10-hoan-tat", path: "/ho-so/GL-HS-0005", session: true, ready: visible("Diễn biến xử lý") },
  { file: "c10-khong-tim-thay", path: "/ho-so/GL-HS-9999", session: true, ready: visible(/Không tìm thấy hồ sơ/) },
  { file: "c10-loi", path: "/ho-so/GL-HS-0001?msw=error", session: true, ready: errorState },
  { file: "c10-khong-co-quyen", path: "/ho-so/GL-HS-0001?msw=forbidden", session: true, ready: forbidden },
  { file: "c10-dang-tai", path: "/ho-so/GL-HS-0001?msw=loading", session: true, ready: loading },
  { file: "c15-du-lieu-cua-toi", path: "/tai-khoan?muc=du-lieu", session: true, ready: visible("YC-CTDL-GL-0001") },
  { file: "c15-thong-bao", path: "/tai-khoan?muc=thong-bao", session: true, ready: visible("Kênh nhận thông báo") },
  { file: "c15-tin-da-luu", path: "/tai-khoan?muc=tin-da-luu", session: true, ready: async (p) => {
    await expect(p.locator(".ac-sec").first()).toBeVisible();
    await expect(p.getByRole("status")).toHaveCount(0, { timeout: 30_000 });
  } },
  { file: "c15-uy-quyen", path: "/tai-khoan?muc=uy-quyen", session: true, ready: visible("Nguyễn Thị L (giả lập)") },
  { file: "c15-uy-quyen-rong", path: "/tai-khoan?muc=uy-quyen&msw=empty", session: true, ready: visible("Chưa có uỷ quyền nào") },
  { file: "c15-bao-mat", path: "/tai-khoan?muc=bao-mat", session: true, ready: visible("Đăng xuất") },
  { file: "c15-loi", path: "/tai-khoan?msw=error", session: true, ready: errorState },
  { file: "c15-het-phien", path: "/tai-khoan?msw=unauthorized", session: true, ready: expired },
  { file: "c21-tra-cuu-ma-chua-nhap", path: "/tra-cuu-ma-xac-minh", ready: visible("Kết quả tra cứu cho biết gì") },
  { file: "c21-tra-cuu-ma-sai-lech", path: `/tra-cuu-ma-xac-minh?ma=${MISMATCH_CODE}`, ready: visible("Phát hiện sai lệch dữ liệu") },
  { file: "c21-tra-cuu-ma-khong-tim-thay", path: "/tra-cuu-ma-xac-minh?ma=GLkhongtontai0000000000", ready: visible(/Không tìm thấy mã/) },
  { file: "c21-tra-cuu-ma-loi", path: `/tra-cuu-ma-xac-minh?ma=${VALID_CODE}&msw=error`, ready: errorState },
];

async function open(page: Page, shot: Shot): Promise<void> {
  if (shot.session) await addCitizenSession(page);
  await page.goto(shot.path);
  await shot.ready(page);
  await page.evaluate(() => document.fonts.ready);
}

/** Không có ô mật khẩu; không có ô tải lên nào gắn với giấy tờ nhân thân (ràng buộc 4 và 8). */
async function assertNoPasswordNorIdentityUpload(page: Page): Promise<void> {
  await expect(page.locator('input[type="password"]')).toHaveCount(0);
  const labels = await page.locator('input[type="file"]').evaluateAll((inputs) =>
    inputs.map((i) => {
      const label = i.id ? document.querySelector(`label[for="${i.id}"]`) : null;
      return (label?.closest("li")?.textContent ?? label?.textContent ?? "").toLowerCase();
    }),
  );
  for (const text of labels) expect(text).not.toMatch(/căn cước|cccd|cmnd|chứng minh nhân dân|hộ khẩu/);
}

async function assertAxe(page: Page): Promise<void> {
  const result = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
  const bad = result.violations
    .filter((v) => v.impact === "serious" || v.impact === "critical")
    .map((v) => `${v.id} (${v.impact}): ${v.nodes.map((n) => n.target.join(" ")).slice(0, 3).join(" | ")}`);
  expect(bad, bad.join("\n")).toEqual([]);
}

for (const vp of VIEWPORTS) {
  test.describe(`T2.8 ${vp.name}px`, () => {
    test.use({ viewport: { width: vp.width, height: vp.height } });
    for (const shot of NORMAL) {
      test(`${shot.file} @${vp.name}`, async ({ page }) => {
        await open(page, shot);
        await assertNoPasswordNorIdentityUpload(page);
        await page.screenshot({ path: resolve(OUT, `${shot.file}-${vp.name}.png`), fullPage: true });
      });
    }
  });
}

test.describe("T2.8 trạng thái 1440px", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const shot of STATES) {
    test(shot.file, async ({ page }) => {
      await open(page, shot);
      await assertNoPasswordNorIdentityUpload(page);
      await page.screenshot({ path: resolve(OUT, `${shot.file}-1440.png`), fullPage: true });
    });
  }

  test("c05 quay về từ VNeID mức 1: báo cần mức 2, không gợi ý cách đăng nhập khác", async ({ page }) => {
    // Nạp trước route quay về: máy chủ phát triển biên dịch route lần đầu rồi nạp lại trang, làm chạy lại bước quay về.
    await page.goto("/dang-nhap/xu-ly");
    await visible("Bạn chưa hoàn tất đăng nhập trên VNeID")(page);
    await page.goto("/dang-nhap");
    await page.evaluate(() =>
      sessionStorage.setItem("san_vneid_login", JSON.stringify({ state: "gia-lap-state", returnTo: "/tong-quan" })),
    );
    await page.goto("/dang-nhap/xu-ly?code=muc-1&state=gia-lap-state");
    await visible("Cần tài khoản định danh điện tử VNeID mức 2")(page);
    await assertNoPasswordNorIdentityUpload(page);
    await page.screenshot({ path: resolve(OUT, "c05-quay-ve-muc-1-1440.png"), fullPage: true });
  });

  test("c05 quay về sai state: yêu cầu đăng nhập lại", async ({ page }) => {
    await page.goto("/dang-nhap/xu-ly?code=abc&state=khac");
    await visible("Lượt đăng nhập không còn hợp lệ")(page);
    await page.screenshot({ path: resolve(OUT, "c05-quay-ve-sai-state-1440.png"), fullPage: true });
  });

  test("c05 đăng nhập thành công: lưu phiên rồi vào bảng điều khiển", async ({ page }) => {
    await page.goto("/dang-nhap");
    await page.evaluate(() =>
      sessionStorage.setItem("san_vneid_login", JSON.stringify({ state: "gia-lap-state", returnTo: "/tong-quan" })),
    );
    await page.goto("/dang-nhap/xu-ly?code=hop-le&state=gia-lap-state");
    await page.waitForURL("**/tong-quan", { timeout: 30_000 });
    await visible("Xin chào, Nguyễn Văn A")(page);
  });

  test("c05 chưa đăng nhập vào vùng công dân: chuyển về đăng nhập kèm đường quay lại", async ({ page }) => {
    await page.goto("/thua-dat-cua-toi");
    await page.waitForURL(/\/dang-nhap\?quay_lai=%2Fthua-dat-cua-toi/);
  });

  test("c09 luồng chuyển nhượng: tạo nháp, khai giá, kiểm sơ bộ, giấy tờ, phí, ký số", async ({ page }) => {
    await addCitizenSession(page);
    await page.goto("/ho-so/tao?thua=032-GL-2025");
    await page.getByRole("radio", { name: /Chuyển nhượng/ }).check();
    await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
    await visible("Giá và điều kiện")(page);
    await page.getByRole("button", { name: "Lưu và kiểm tra điều kiện" }).click();
    await visible("Nhập giá chuyển nhượng ghi trên hợp đồng, đơn vị đồng.")(page);
    await page.screenshot({ path: resolve(OUT, "c09-buoc-2-loi-truong-1440.png"), fullPage: true });
    await page.getByLabel(/Giá chuyển nhượng theo hợp đồng/).fill("1000000000");
    // Hồ sơ nháp giả lập đã có bên nhận thì không hiện ô số định danh.
    const nid = page.getByLabel(/bên nhận chuyển nhượng/);
    if ((await nid.count()) > 0) await nid.fill("089123456789");
    await page.getByRole("button", { name: "Lưu và kiểm tra điều kiện" }).click();
    await visible(/Kiểm tra sơ bộ điều kiện Điều 55/)(page);
    await assertAxe(page);
    await page.screenshot({ path: resolve(OUT, "c09-buoc-2-kiem-so-bo-1440.png"), fullPage: true });
    await page.getByRole("button", { name: "Tiếp tục" }).click();
    await visible("Còn thiếu")(page);
    await page.locator('input[type="file"]').first().setInputFiles({ name: "sai.zip", mimeType: "application/zip", buffer: Buffer.from("x") });
    await visible("Sai định dạng. Chỉ nhận tệp PDF, JPG hoặc PNG.")(page);
    await assertNoPasswordNorIdentityUpload(page);
    await assertAxe(page);
    await page.screenshot({ path: resolve(OUT, "c09-buoc-3-giay-to-1440.png"), fullPage: true });
    // Tải đủ giấy tờ bắt buộc (tệp PDF giả lập) rồi đi tiếp trong cùng trang: hồ sơ nháp nằm trong bộ nhớ của MSW.
    const inputs = page.locator('input[type="file"]');
    const count = await inputs.count();
    for (let i = 0; i < count; i += 1) {
      await inputs.nth(i).setInputFiles({ name: `giay-to-${i}.pdf`, mimeType: "application/pdf", buffer: Buffer.from("%PDF-1.4 gia lap") });
      await expect(page.getByText(`giay-to-${i}.pdf`)).toBeVisible();
    }
    await expect(page.getByText("Còn thiếu")).toHaveCount(0);
    await page.getByRole("button", { name: "Tiếp tục" }).click();
    await visible("Phần bạn phải nộp")(page);
    await page.screenshot({ path: resolve(OUT, "c09-buoc-4-phi-1440.png"), fullPage: true });
    await page.getByRole("button", { name: "Tiếp tục" }).click();
    // Từ T2.13d bước 5 ký từ xa và gửi được (QT-SR9); chi tiết các trạng thái ký ở tests/screens/t213d.spec.ts.
    await expect(page.getByRole("button", { name: /Ký số và gửi hồ sơ/ })).toBeVisible();
    await expect(page.getByText("Chức năng ký số hồ sơ trên sàn chưa mở.")).toHaveCount(0);
    await page.screenshot({ path: resolve(OUT, "c09-buoc-5-ky-so-1440.png"), fullPage: true });
  });

  test("c21 mã sai định dạng: báo lỗi tại trường, không gọi tra cứu", async ({ page }) => {
    await page.goto("/tra-cuu-ma-xac-minh");
    await page.getByLabel("Mã xác minh", { exact: true }).fill("abc");
    await page.getByRole("button", { name: "Tra cứu" }).click();
    await visible(/Mã xác minh gồm 22 đến 64 ký tự/)(page);
    await page.screenshot({ path: resolve(OUT, "c21-tra-cuu-ma-sai-dinh-dang-1440.png"), fullPage: true });
  });
});

test.describe("T2.8 axe 1440px", () => {
  test.use({ viewport: { width: 1440, height: 900 } });
  for (const shot of [...NORMAL, ...STATES.filter((s) => /tu-choi|tra-lai|bo-sung|sai-lech|du-lieu/.test(s.file))]) {
    test(`axe ${shot.file}`, async ({ page }) => {
      await open(page, shot);
      await assertAxe(page);
    });
  }
});
