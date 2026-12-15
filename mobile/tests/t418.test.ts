// T4.18: liên kết sâu quay về (QT-VR7, QT-F28), số điện thoại cơ quan xử lý, khiếu nại quá thời hiệu (BR-074).
import { agencyTelUrl } from "@/features/caseDetail/caseDetailView";
import { lateFilingNote } from "@/features/complaints/complaintView";
import { isLoginCallback, isOrderId, parsePaymentReturn, PAYMENT_RETURN_PREFIX, paymentReturnUrl, rewriteIncomingPath } from "@/lib/deepLink";
import { MOBILE_REDIRECT_URI } from "@/lib/env";
import { isAllowedReturnUrl } from "@/mocks/handlers-payment";

const ORDER = "6f0e0000-0000-4000-8000-000000000101";

describe("địa chỉ quay về sau Cổng thanh toán (QT-F28)", () => {
  test("return_url bắt đầu bằng tiền tố sangddcantho://ho-so/ và mang mã đơn nộp", () => {
    const url = paymentReturnUrl("GL-HS-0001", ORDER);
    expect(PAYMENT_RETURN_PREFIX).toBe("sangddcantho://ho-so/");
    expect(url).toBe(`sangddcantho://ho-so/GL-HS-0001/thanh-toan?don=${ORDER}`);
    expect(isAllowedReturnUrl(url)).toBe(true);
  });
  test("giả lập Payment:AllowedReturnUrlPrefixes chặn địa chỉ ngoài danh sách", () => {
    expect(isAllowedReturnUrl("https://ke-gia.vn/ho-so/x")).toBe(false);
    expect(isAllowedReturnUrl("sangddcantho://tai-khoan")).toBe(false);
    expect(isAllowedReturnUrl(`sangddcantho://ho-so/${"x".repeat(600)}`)).toBe(false);
  });
  test("đọc lại chỉ mã hồ sơ và mã đơn nộp, bỏ tham số của Cổng thanh toán", () => {
    expect(parsePaymentReturn(`sangddcantho://ho-so/GL-HS-0001/thanh-toan?don=${ORDER}&status=success&amount=1`)).toEqual({ caseCode: "GL-HS-0001", orderId: ORDER });
    expect(parsePaymentReturn("sangddcantho://ho-so/GL-HS-0001/thanh-toan?don=khong-hop-le")).toEqual({ caseCode: "GL-HS-0001", orderId: null });
  });
  test.each(["sangddcantho://ho-so/../tai-khoan/thanh-toan", "sangddcantho://ho-so/a%2Fb/thanh-toan", "sangddcantho://ho-so/GL/khac", "https://ke-gia.vn/ho-so/GL/thanh-toan"])("không khớp mẫu: %s", (p) => {
    expect(parsePaymentReturn(p)).toBeNull();
  });
  test("viết lại liên kết quay về thành route nội bộ sạch", () => {
    expect(rewriteIncomingPath(`sangddcantho://ho-so/GL-HS-0001/thanh-toan?don=${ORDER}&status=success`, false)).toBe(`/ho-so/GL-HS-0001/thanh-toan?don=${ORDER}`);
    expect(rewriteIncomingPath("/tra-cuu", false)).toBe("/tra-cuu");
  });
  test("isOrderId chỉ nhận UUID", () => {
    expect(isOrderId(ORDER)).toBe(true);
    expect(isOrderId("1; drop")).toBe(false);
    expect(isOrderId(undefined)).toBe(false);
  });
});

describe("redirect_uri VNeID của ứng dụng (QT-VR7)", () => {
  test("mặc định sangddcantho://dang-nhap/xu-ly", () => {
    expect(MOBILE_REDIRECT_URI).toBe("sangddcantho://dang-nhap/xu-ly");
  });
  test("địa chỉ quay về VNeID không mở route nào mang code", () => {
    expect(isLoginCallback("sangddcantho://dang-nhap/xu-ly?code=abc&state=xyz")).toBe(true);
    expect(rewriteIncomingPath("sangddcantho://dang-nhap/xu-ly?code=abc&state=xyz", false)).toBeNull();
    expect(rewriteIncomingPath("sangddcantho://dang-nhap/xu-ly?code=abc&state=xyz", true)).toBe("/dang-nhap");
  });
});

describe("agencyTelUrl", () => {
  test("số có dấu cách thành tel:", () => {
    expect(agencyTelUrl("0292 000 0000")).toBe("tel:02920000000");
  });
  test.each([null, undefined, "", "gọi tổng đài", "12"])("không có số hợp lệ thì không có nút: %s", (v) => {
    expect(agencyTelUrl(v)).toBeNull();
  });
});

describe("lateFilingNote", () => {
  const fmt = (iso: string) => iso.slice(0, 10);
  test("chỉ hiện khi API trả filed_after_deadline = true", () => {
    expect(lateFilingNote({ filed_after_deadline: true, appeal_deadline_at: "2026-12-10T23:59:59+07:00" }, fmt)).toMatch(/sau thời hiệu khiếu nại \(hạn 2026-12-10\)/);
    expect(lateFilingNote({ filed_after_deadline: false }, fmt)).toBeNull();
    expect(lateFilingNote({}, fmt)).toBeNull();
  });
});
