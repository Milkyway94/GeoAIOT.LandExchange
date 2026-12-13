import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { mkdirSync } from "node:fs";
import { resolve } from "node:path";
import { addCitizenSession } from "./citizen-session";

// T2.13e (hợp đồng T2.C12; lỗi L6, L7, L8 và ghi nhận của V2 lần 3): redirect_uri công dân và đích quay lại (C-05),
// "Tiếp nhận hồ sơ" (A-03), kết luận thủ công khoản Điều 55 rồi duyệt (A-04), từ chối với mẫu ngừng dùng, không hiện
// giấy tờ nhân thân (A-04), giấy tiếp nhận chưa phát hành (C-10), thông điệp chữ ký công dân (C-09). Dữ liệu giả lập
// MSW. Chạy: pnpm exec playwright test -c tests/screens/t213e.config.ts — ảnh vào reports/screens/T2.13e/.
const OUT = resolve(__dirname, "..", "..", "..", "reports", "screens", "T2.13e");
mkdirSync(OUT, { recursive: true });

const T = 30_000;

async function shoot(page: Page, file: string): Promise<void> {
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: resolve(OUT, `${file}.png`), fullPage: true });
}

async function assertAxe(page: Page): Promise<void> {
  const result = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
  const bad = result.violations
    .filter((v) => v.impact === "serious" || v.impact === "critical")
    .map((v) => `${v.id} (${v.impact}): ${v.nodes.map((n) => n.target.join(" ")).slice(0, 3).join(" | ")}`);
  expect(bad, bad.join("\n")).toEqual([]);
}

test.describe("T2.13e C-05 đăng nhập VNeID (QT-VR1–QT-VR4)", () => {
  test("redirect_uri đúng /dang-nhap/xu-ly, đích quay lại ở sessionStorage @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    let authorizeUrl = "";
    await page.route("http://localhost:8180/**", async (route) => {
      authorizeUrl = route.request().url();
      await route.fulfill({ status: 200, contentType: "text/html; charset=utf-8", body: "<!doctype html><title>Keycloak giả lập</title><p>Keycloak giả lập</p>" });
    });
    await page.goto("/dang-nhap?quay_lai=%2Fho-so%2FGL-HS-0001");
    await shoot(page, "c05-dang-nhap-1440");
    await page.getByRole("button", { name: /Đăng nhập bằng VNeID/ }).click();
    await page.waitForURL("http://localhost:8180/**", { timeout: T });
    const redirect = new URL(authorizeUrl).searchParams.get("redirect_uri");
    expect(redirect).toBe("http://localhost:3217/dang-nhap/xu-ly");
    await page.goto("/dang-nhap");
    const stored = await page.evaluate(() => sessionStorage.getItem("san_vneid_login"));
    expect(JSON.parse(stored ?? "{}")).toEqual({ state: "gia-lap-state", returnTo: "/ho-so/GL-HS-0001" });
  });

  test("đích quay lại bị sửa trong sessionStorage thì về /tong-quan", async ({ page }) => {
    await page.goto("/dang-nhap/xu-ly");
    await expect(page.getByText("Bạn chưa hoàn tất đăng nhập trên VNeID")).toBeVisible({ timeout: T });
    await page.goto("/dang-nhap");
    await page.evaluate(() =>
      sessionStorage.setItem("san_vneid_login", JSON.stringify({ state: "gia-lap-state", returnTo: "//evil.example/x" })),
    );
    await page.goto("/dang-nhap/xu-ly?code=hop-le&state=gia-lap-state");
    await page.waitForURL("**/tong-quan", { timeout: T });
    expect(await page.evaluate(() => sessionStorage.getItem("san_vneid_login"))).toBeNull();
  });
});

test.describe("T2.13e A-03 tiếp nhận hồ sơ (L7)", () => {
  for (const vp of [
    { name: "1440", width: 1440, height: 900 },
    { name: "1024", width: 1024, height: 900 },
  ] as const) {
    test(`hồ sơ đã gửi: nút Tiếp nhận hồ sơ, bấm thì đã tiếp nhận @${vp.name}`, async ({ page }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height });
      await page.goto("/admin/ho-so/GL-HS-2026-0006?msw_role=receiving_officer");
      const receive = page.getByRole("button", { name: "Tiếp nhận hồ sơ" });
      await expect(receive).toBeVisible({ timeout: T });
      await assertAxe(page);
      await shoot(page, `a03-cho-tiep-nhan-${vp.name}`);
      await receive.click();
      await expect(page.getByText("Đã tiếp nhận hồ sơ GL-HS-2026-0006")).toBeVisible({ timeout: T });
      await expect(receive).toHaveCount(0);
      await shoot(page, `a03-da-tiep-nhan-${vp.name}`);
    });
  }

  test("cán bộ không có case.intake: không có nút @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto("/admin/ho-so/GL-HS-2026-0006?msw_role=verification_officer");
    await expect(page.getByRole("button", { name: "Yêu cầu bổ sung hồ sơ" })).toBeVisible({ timeout: T });
    await expect(page.getByRole("button", { name: "Tiếp nhận hồ sơ" })).toHaveCount(0);
    await shoot(page, "a03-khong-co-quyen-tiep-nhan-1440");
  });

  test("hồ sơ vừa thay đổi (409) @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto("/admin/ho-so/GL-HS-2026-0006?msw_role=receiving_officer&msw_receive=stale");
    await page.getByRole("button", { name: "Tiếp nhận hồ sơ" }).click({ timeout: T });
    await expect(page.getByText(/Hồ sơ vừa được thay đổi ở nơi khác/)).toBeVisible({ timeout: T });
    await shoot(page, "a03-tiep-nhan-409-1440");
  });
});

const VERIFY = "/admin/xac-thuc/GL-HS-2026-0001?msw_role=verification_officer";

test.describe("T2.13e A-04 kết luận thủ công Điều 55 (L8) và duyệt", () => {
  for (const vp of [
    { name: "1440", width: 1440, height: 900 },
    { name: "1024", width: 1024, height: 900 },
    { name: "768", width: 768, height: 1024 },
  ] as const) {
    test(`kết luận khoản 2 và kiểm bổ sung, nút Duyệt bật @${vp.name}`, async ({ page }) => {
      await page.setViewportSize({ width: vp.width, height: vp.height });
      await page.goto(VERIFY);
      await expect(page.getByText("3/4 đạt")).toBeVisible({ timeout: T });
      await expect(page.getByRole("button", { name: "Duyệt hồ sơ" })).toBeDisabled();
      await expect(page.getByText(/CMND|căn cước/i)).toHaveCount(0);
      await shoot(page, `a04-cho-ket-luan-${vp.name}`);

      await page.getByRole("button", { name: "Kết luận khoản 2 Điều 55" }).click();
      const dialog = page.getByRole("dialog");
      await dialog.getByRole("button", { name: "Ghi kết luận" }).click();
      await expect(dialog.getByText(/Ghi căn cứ đã tra cứu/)).toBeVisible();
      await shoot(page, `a04-ket-luan-thieu-can-cu-${vp.name}`);
      await dialog.getByLabel(/Căn cứ đã tra cứu/).fill("Văn bản xác nhận của UBND phường giả lập số 12, ngày 12/12");
      await dialog.getByLabel(/Ghi chú chứng cứ/).fill("Đã đối chiếu sổ thụ lý tranh chấp");
      await assertAxe(page);
      await shoot(page, `a04-ket-luan-khoan-2-${vp.name}`);
      await dialog.getByRole("button", { name: "Ghi kết luận" }).click();
      await expect(page.getByText(/Đã ghi kết luận khoản 2 Điều 55/)).toBeVisible({ timeout: T });
      await expect(page.getByText("4/4 đạt")).toBeVisible({ timeout: T });

      await page.getByRole("button", { name: "Kết luận kiểm bổ sung Không bị hạn chế quyền" }).click();
      await dialog.getByLabel(/Căn cứ đã tra cứu/).fill("Tra cứu lớp quy hoạch giả lập ngày 13/12");
      await dialog.getByRole("button", { name: "Lưu kết luận để duyệt" }).click();
      await expect(page.getByText(/Kết luận của bạn/)).toBeVisible({ timeout: T });
      await expect(page.getByRole("button", { name: "Duyệt hồ sơ" })).toBeEnabled();
      await shoot(page, `a04-du-ket-luan-duyet-bat-${vp.name}`);
    });
  }

  test("duyệt sau khi kết luận: thân duyệt giữ evidence_note @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto(VERIFY);
    await page.getByRole("button", { name: "Kết luận khoản 2 Điều 55" }).click({ timeout: T });
    const dialog = page.getByRole("dialog");
    await dialog.getByLabel(/Căn cứ đã tra cứu/).fill("Văn bản xác nhận của UBND phường giả lập số 12");
    await dialog.getByLabel(/Ghi chú chứng cứ/).fill("Đã đối chiếu sổ thụ lý tranh chấp");
    await dialog.getByRole("button", { name: "Ghi kết luận" }).click();
    await expect(page.getByText("4/4 đạt")).toBeVisible({ timeout: T });
    await page.getByRole("button", { name: "Kết luận kiểm bổ sung Không bị hạn chế quyền" }).click();
    await dialog.getByLabel(/Căn cứ đã tra cứu/).fill("Tra cứu lớp quy hoạch giả lập ngày 13/12");
    await dialog.getByRole("button", { name: "Lưu kết luận để duyệt" }).click();
    const approveReq = page.waitForRequest((r) => r.method() === "POST" && r.url().endsWith("/approve"));
    await page.getByRole("button", { name: "Duyệt hồ sơ" }).click();
    await dialog.getByRole("button", { name: /Ký số và duyệt hồ sơ/ }).click();
    const body = (await approveReq).postDataJSON() as { verification_results: { condition_code: string; evidence_note?: string }[] };
    expect(body.verification_results.find((r) => r.condition_code === "no_dispute")?.evidence_note).toBe("Đã đối chiếu sổ thụ lý tranh chấp");
    await expect(page.getByText("Đã duyệt hồ sơ GL-HS-2026-0001")).toBeVisible({ timeout: T });
    await shoot(page, "a04-duyet-sau-ket-luan-1440");
  });

  test("từ chối với mẫu vừa ngừng dùng (422 inactive) @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await page.goto(`${VERIFY}&msw_reject=inactive`);
    await page.getByRole("button", { name: "Từ chối", exact: true }).click({ timeout: T });
    const dialog = page.getByRole("dialog");
    await expect(dialog.getByText("Quá hạn bổ sung hồ sơ")).toHaveCount(0);
    await dialog.getByLabel(/Đất đang có tranh chấp/).check({ timeout: T });
    await dialog.getByRole("button", { name: /Ký số và từ chối/ }).click();
    await expect(dialog.getByText(/Mẫu lý do vừa chọn đã ngừng sử dụng/)).toBeVisible({ timeout: T });
    await shoot(page, "a04-tu-choi-mau-ngung-dung-1440");
  });
});

/** Đi từ bước 1 tới bước 5 của C-09 (hồ sơ nháp nằm trong bộ nhớ MSW của trang nên phải đi trong cùng trang). */
async function walkToSign(page: Page, sign: string): Promise<void> {
  await addCitizenSession(page);
  await page.goto(`/ho-so/tao?thua=032-GL-2025&msw_sign=${sign}`);
  await page.getByRole("radio", { name: /Chuyển nhượng/ }).check();
  await page.getByRole("button", { name: "Tạo hồ sơ nháp và tiếp tục" }).click();
  await expect(page.getByText("Giá và điều kiện").first()).toBeVisible({ timeout: T });
  await page.getByLabel(/Giá chuyển nhượng theo hợp đồng/).fill("1000000000");
  const nid = page.getByLabel(/bên nhận chuyển nhượng/);
  if ((await nid.count()) > 0) await nid.fill("089123456789");
  await page.getByRole("button", { name: "Lưu và kiểm tra điều kiện" }).click();
  await expect(page.getByText(/Kiểm tra sơ bộ điều kiện Điều 55/).first()).toBeVisible({ timeout: T });
  await page.getByRole("button", { name: "Tiếp tục" }).click();
  const inputs = page.locator('input[type="file"]');
  await expect(inputs.first()).toBeAttached({ timeout: T });
  const count = await inputs.count();
  for (let i = 0; i < count; i += 1) {
    await inputs.nth(i).setInputFiles({ name: `giay-to-${i}.pdf`, mimeType: "application/pdf", buffer: Buffer.from("%PDF-1.4 gia lap") });
    await expect(page.getByText(`giay-to-${i}.pdf`)).toBeVisible({ timeout: T });
  }
  await expect(page.getByText("Còn thiếu")).toHaveCount(0);
  await page.getByRole("button", { name: "Tiếp tục" }).click();
  await expect(page.getByRole("heading", { name: "Kiểm tra và phí", level: 2 })).toBeVisible({ timeout: T });
  await page.getByRole("button", { name: "Tiếp tục" }).click();
  await expect(page.getByRole("heading", { name: "Ký số và gửi", level: 2 })).toBeVisible({ timeout: T });
  await expect(page.getByRole("button", { name: /Ký số và gửi hồ sơ/ })).toBeVisible({ timeout: T });
}

async function signAndSubmit(page: Page): Promise<void> {
  await page.getByLabel(/Tôi cam đoan/).check();
  await page.getByRole("button", { name: /Ký số và gửi hồ sơ/ }).click();
}

test.describe("T2.13e cổng công dân", () => {
  for (const [sign, file, expected] of [
    ["signer_unverifiable", "chung-thu-khong-mang-so-dinh-danh", /không mang số định danh cá nhân/],
    ["signer_mismatch", "chung-thu-khong-phai-cua-cong-dan", /không phải của bạn/],
  ] as const) {
    test(`C-09 ${file} @1440`, async ({ page }) => {
      await page.setViewportSize({ width: 1440, height: 900 });
      await walkToSign(page, sign);
      await signAndSubmit(page);
      await expect(page.getByText(expected).first()).toBeVisible({ timeout: T });
      await expect(page.getByRole("button", { name: /Ký lại và gửi/ })).toBeVisible();
      await shoot(page, `c09-buoc-5-${file}-1440`);
    });
  }


  test("C-10 giấy tiếp nhận chưa phát hành @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await addCitizenSession(page);
    await page.goto("/ho-so/GL-HS-0002");
    await expect(page.getByText(/Giấy tiếp nhận điện tử chưa phát hành/)).toBeVisible({ timeout: T });
    await expect(page.getByRole("button", { name: "Tải giấy tiếp nhận" })).toHaveCount(0);
    await assertAxe(page);
    await shoot(page, "c10-giay-tiep-nhan-chua-phat-hanh-1440");
  });

  test("C-10 giấy tiếp nhận đã phát hành @1440", async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 });
    await addCitizenSession(page);
    await page.goto("/ho-so/GL-HS-0001");
    await expect(page.getByRole("button", { name: "Tải giấy tiếp nhận" })).toBeVisible({ timeout: T });
    await shoot(page, "c10-giay-tiep-nhan-da-phat-hanh-1440");
  });
});
