import { describe, expect, it } from "vitest";
import { ApiError } from "@/api/errors";
import { accountSection, canWithdrawConsent, privacyDueView, withRequiredTopics } from "@/features/citizen/account/accountView";
import { canWithdraw, caseAnchorView, closureView, visibleTimeline } from "@/features/citizen/case/caseDetailView";
import { buildTodos } from "@/features/citizen/dashboard/dashboardView";
import { toOnboardingRequest, validateOnboarding, type OnboardingForm } from "@/features/citizen/onboarding/onboardingView";
import { ilisSyncNotice, parcelChecks, submitGate } from "@/features/citizen/parcels/parcelView";
import { classifyCallbackError } from "@/features/citizen/session/LoginCallback";
import { checkSession, readJwtExp, safeReturnPath } from "@/features/citizen/session/session";
import { documentTypesFor, validateFile } from "@/features/citizen/shared/documents";
import { MOCK_DOCUMENT_TYPES } from "@/mocks/fixtures-documents";
import { documentRows, missingRequired, parsePriceInput, parseStep, precheckGate } from "@/features/citizen/submit/submitView";
import { isCodeFormat, maskCode, normalizeCode, verifyOutcome } from "@/features/citizen/verify/verifyView";
import {
  CITIZEN_CASES,
  MOCK_PARCELS,
  MOCK_PRECHECK,
  MOCK_PRIVACY_REQUESTS,
  MOCK_TIMELINES,
  mockJwt,
} from "@/mocks/fixtures-citizen";

const IDENTITY_PATTERN = /căn cước|cccd|cmnd|chứng minh nhân dân|hộ khẩu/i;

describe("phiên công dân", () => {
  it("đọc exp từ JWT và phân loại phiên", () => {
    const token = mockJwt(600);
    const exp = readJwtExp(token);
    expect(exp).not.toBeNull();
    expect(checkSession(token, (exp ?? 0) - 10)).toBe("valid");
    expect(checkSession(token, (exp ?? 0) + 1)).toBe("expired");
    expect(checkSession(undefined, 0)).toBe("missing");
    // Token không đọc được exp coi như chưa có phiên: về trang đăng nhập.
    expect(checkSession("khong-phai-jwt", 0)).toBe("missing");
  });
  it("đường quay lại chỉ nhận đường dẫn nội bộ", () => {
    expect(safeReturnPath("/ho-so/GL-HS-0001")).toBe("/ho-so/GL-HS-0001");
    expect(safeReturnPath("https://ngoai.vn")).toBe("/tong-quan");
    expect(safeReturnPath("//ngoai.vn")).toBe("/tong-quan");
    expect(safeReturnPath("/\\ngoai.vn")).toBe("/tong-quan");
    expect(safeReturnPath(null)).toBe("/tong-quan");
  });
  it("lỗi bước quay về: mức định danh chưa đủ tách riêng, còn lại là lỗi hệ thống định danh", () => {
    expect(classifyCallbackError(new ApiError(403, "x", "AUTH_IDENTITY_LEVEL_INSUFFICIENT"))).toBe("level_insufficient");
    expect(classifyCallbackError(new ApiError(502, "x", "UPSTREAM"))).toBe("idp_unavailable");
    expect(classifyCallbackError(new Error("mạng"))).toBe("idp_unavailable");
  });
});

describe("C-10 rejected khác returned", () => {
  it("rejected lấy lý do mẫu và căn cứ pháp lý từ reject_reason", () => {
    const v = closureView("rejected", MOCK_TIMELINES["GL-HS-0003"] ?? []);
    expect(v?.kind).toBe("rejected");
    if (v?.kind !== "rejected") throw new Error("sai loại");
    expect(v.reasonName).toMatch(/tranh chấp/);
    expect(v.legalBasis).toMatch(/Luật Đất đai/);
  });
  it("returned không mang lý do từ chối, chỉ ghi chú quá hạn bổ sung", () => {
    const v = closureView("returned", MOCK_TIMELINES["GL-HS-0004"] ?? []);
    expect(v?.kind).toBe("returned");
    expect(v).not.toHaveProperty("legalBasis");
  });
  it("trạng thái luồng chính không có khối đóng", () => {
    expect(closureView("verifying", [])).toBeNull();
  });
  it("chỉ rút được hồ sơ khi draft hoặc submitted", () => {
    expect(canWithdraw("draft")).toBe(true);
    expect(canWithdraw("submitted")).toBe(true);
    expect(canWithdraw("verifying")).toBe(false);
    expect(canWithdraw("rejected")).toBe(false);
  });
  it("diễn biến bỏ ghi chú nội bộ, mới nhất lên đầu", () => {
    const tl = visibleTimeline([
      { id: "a", to_state: "submitted", occurred_at: "2026-01-01T00:00:00+07:00" },
      { id: "b", to_state: "received", occurred_at: "2026-01-02T00:00:00+07:00", is_internal_note: true },
      { id: "c", to_state: "verifying", occurred_at: "2026-01-03T00:00:00+07:00" },
    ]);
    expect(tl.map((e) => e.id)).toEqual(["c", "a"]);
  });
});

describe("mã xác minh không bao giờ là mã giả", () => {
  it("confirmed nhưng chưa có mã thì là đang chờ ghi mốc, không có mã", () => {
    const v = caseAnchorView({ status: "confirmed", verification_code: null, anchored_at: null });
    expect(v.anchored).toBe(false);
    expect(v.verificationCode).toBeNull();
    expect(v.label).toBe("Đang chờ ghi mốc");
  });
  it("mã rỗng hoặc toàn khoảng trắng không được coi là mã", () => {
    expect(caseAnchorView({ status: "confirmed", verification_code: "   ", anchored_at: null }).verificationCode).toBeNull();
  });
  it("chưa có mốc thì nói rõ chưa có mã", () => {
    expect(caseAnchorView(null).label).toBe("Chưa có mã xác minh cho hồ sơ này");
    expect(caseAnchorView(null).verificationCode).toBeNull();
  });
  it("tra cứu: sai lệch không bao giờ hiện là đã xác minh; không tìm thấy là một nhánh", () => {
    expect(verifyOutcome({ is_valid: true, integrity_status: "confirmed" })).toBe("verified");
    expect(verifyOutcome({ is_valid: true, integrity_status: "failed" })).toBe("mismatch");
    expect(verifyOutcome({ is_valid: true, integrity_status: "pending" })).toBe("pending");
    expect(verifyOutcome({ is_valid: true, integrity_status: null })).toBe("pending");
    expect(verifyOutcome({ is_valid: false, integrity_status: "confirmed" })).toBe("not_found");
    expect(verifyOutcome(undefined)).toBe("not_found");
  });
  it("chuẩn hoá và kiểm định dạng mã", () => {
    expect(normalizeCode("  GLxacminh 0001hopLe-gia-lap ")).toBe("GLxacminh0001hopLe-gia-lap");
    expect(isCodeFormat("ngan")).toBe(false);
    expect(isCodeFormat("GLxacminh0001hopLe-gia-lap")).toBe(true);
    expect(isCodeFormat("GLxacminh0001hopLe/gia-lap")).toBe(false);
    expect(maskCode("GLxacminh0001hopLe-gia-lap")).not.toContain("0001hopLe");
  });
});

describe("giấy tờ: không có ô tải giấy tờ nhân thân", () => {
  it("danh mục theo hình thức không chứa căn cước, hộ khẩu", () => {
    for (const t of ["transfer", "gift", "mortgage", "inheritance", "lease"] as const) {
      expect(documentTypesFor(t, MOCK_DOCUMENT_TYPES).some((d) => IDENTITY_PATTERN.test(d.name))).toBe(false);
    }
    const leaked = { ...MOCK_DOCUMENT_TYPES[0]!, code: "id_card", name: "Bản sao căn cước công dân" };
    expect(documentTypesFor("transfer", [leaked]).map((d) => d.code)).toEqual([]);
  });
  it("bỏ loại ngừng dùng và loại không áp cho hình thức", () => {
    const inactive = { ...MOCK_DOCUMENT_TYPES[0]!, code: "x", is_active: false };
    const codes = documentTypesFor("mortgage", [...MOCK_DOCUMENT_TYPES, inactive]).map((d) => d.code);
    expect(codes).not.toContain("x");
    expect(codes).not.toContain("inheritance_document");
    expect(codes).toContain("certificate_scan");
  });
  it("kiểm tệp: định dạng và dung lượng", () => {
    expect(validateFile({ size: 1000, type: "application/pdf" })).toBeNull();
    expect(validateFile({ size: 1000, type: "application/zip" })).toMatch(/định dạng/);
    expect(validateFile({ size: 11 * 1024 * 1024, type: "image/png" })).toMatch(/dung lượng/);
  });
  it("kiểm tệp theo giới hạn riêng của loại giấy tờ", () => {
    const pdfOnly = { allowed_mime_types: ["application/pdf"], max_file_size_mb: 2 };
    expect(validateFile({ size: 1000, type: "image/png" }, pdfOnly)).toMatch(/Chỉ nhận tệp PDF/);
    expect(validateFile({ size: 3 * 1024 * 1024, type: "application/pdf" }, pdfOnly)).toMatch(/Tối đa 2 MB/);
    expect(validateFile({ size: 1000, type: "application/pdf" }, pdfOnly)).toBeNull();
  });
  it("thiếu giấy tờ bắt buộc thì chặn tiếp tục", () => {
    const rows = documentRows("transfer", [], MOCK_DOCUMENT_TYPES);
    expect(missingRequired(rows).length).toBeGreaterThan(0);
    const all = rows.map((r) => ({ document_type: { code: r.code }, file_name: "a.pdf" }));
    expect(missingRequired(documentRows("transfer", all, MOCK_DOCUMENT_TYPES))).toHaveLength(0);
  });
});

describe("C-09 nộp hồ sơ", () => {
  it("giá nhập giữ số nguyên đồng", () => {
    expect(parsePriceInput("2.450.000.000")).toBe(2_450_000_000);
    expect(parsePriceInput("abc")).toBeNull();
  });
  it("chưa có hồ sơ nháp thì luôn ở bước 1", () => {
    expect(parseStep("4", false)).toBe(1);
    expect(parseStep("4", true)).toBe(4);
    expect(parseStep("9", true)).toBe(2);
  });
  it("kiểm sơ bộ: manual_check không tính là đạt và không chặn; fail chặn", () => {
    const g = precheckGate(MOCK_PRECHECK);
    expect(g.passed).toBe(3);
    expect(g.blocked).toBe(false);
    expect(g.undetermined).toBe(1);
    const failed = precheckGate({ ...MOCK_PRECHECK, supplementary_checks: [{ check_code: "no_right_restriction", result: "fail" }] });
    expect(failed.blocked).toBe(true);
  });
});

describe("C-08 thửa đất", () => {
  it("thửa hạn chế không nộp được và nêu lý do; thửa đủ điều kiện nộp được", () => {
    const [tradable, restricted] = MOCK_PARCELS;
    if (!tradable || !restricted) throw new Error("thiếu dữ liệu giả lập");
    expect(submitGate(tradable).allowed).toBe(true);
    const g = submitGate(restricted);
    expect(g.allowed).toBe(false);
    expect(g.reason).toBeTruthy();
    expect(parcelChecks(restricted).some((l) => l.ok === false)).toBe(true);
  });
  it("dữ liệu chưa khớp iLIS thì không cho nộp", () => {
    const [p] = MOCK_PARCELS;
    if (!p) throw new Error("thiếu dữ liệu giả lập");
    expect(submitGate({ ...p, sync_status: "mismatched_owner" }).allowed).toBe(false);
  });
});

describe("C-07 việc cần làm", () => {
  it("gộp hồ sơ cần thao tác và yêu cầu dữ liệu đang mở, sắp theo hạn", () => {
    const todos = buildTodos(CITIZEN_CASES, [], MOCK_PRIVACY_REQUESTS);
    expect(todos.some((t) => t.kind === "case")).toBe(true);
    expect(todos.some((t) => t.kind === "privacy")).toBe(true);
    const dues = todos.map((t) => (t.dueAt ? Date.parse(t.dueAt) : Number.POSITIVE_INFINITY));
    expect([...dues].sort((a, b) => a - b)).toEqual(dues);
  });
});

describe("C-15 và C-06", () => {
  it("không rút được đồng ý bắt buộc", () => {
    expect(canWithdrawConsent("case_processing", false)).toBe(false);
    expect(canWithdrawConsent("policy_newsletter", true)).toBe(false);
    expect(canWithdrawConsent("policy_newsletter", false)).toBe(true);
  });
  it("hạn 72 giờ do máy chủ tính, giao diện chỉ đếm ngược", () => {
    const [r] = MOCK_PRIVACY_REQUESTS;
    if (!r) throw new Error("thiếu dữ liệu giả lập");
    expect(privacyDueView(r, new Date("2026-12-13T16:00:00+07:00"))?.text).toBe("Còn 24 giờ");
    expect(privacyDueView(r, new Date("2026-12-15T00:00:00+07:00"))?.overdue).toBe(true);
    expect(privacyDueView({ ...r, status: "answered" }, new Date())).toBeNull();
  });
  it("chủ đề yêu cầu bổ sung luôn bật", () => {
    expect(withRequiredTopics(["case_state"])).toContain("supplement");
  });
  it("mục tài khoản lạ quay về thông tin tài khoản", () => {
    expect(accountSection("xyz")).toBe("thong-tin");
    expect(accountSection("du-lieu")).toBe("du-lieu");
  });
  it("hoàn thiện hồ sơ: bắt buộc số điện thoại, điều khoản và đồng ý case_processing", () => {
    const base: OnboardingForm = {
      phone: "",
      email: "",
      channels: ["in_app"],
      topics: [],
      actingAs: "individual",
      organizationId: null,
      acceptTerms: false,
      consentCaseProcessing: false,
      consentNotification: true,
      consentNewsletter: false,
    };
    const e = validateOnboarding(base);
    expect(Object.keys(e).sort()).toEqual(["caseProcessing", "phone", "terms"]);
    const ok = { ...base, phone: "0912345678", acceptTerms: true, consentCaseProcessing: true };
    expect(validateOnboarding(ok)).toEqual({});
    const req = toOnboardingRequest(ok);
    expect(req.consents.find((c) => c.purpose === "case_processing")?.granted).toBe(true);
    expect(req.notification_topics).toContain("supplement");
    expect(req.organization_id).toBeNull();
  });
});

describe("C-08 trạng thái đồng bộ iLIS (docs/04 QT-P6, T2.C9)", () => {
  it("ilis_synced_at vắng mặt xử lý giống null", () => {
    expect(ilisSyncNotice({ ilis_available: false })).toEqual(ilisSyncNotice({ ilis_available: false, ilis_synced_at: null }));
    expect(ilisSyncNotice({ ilis_available: false })).toEqual({ kind: "stale", syncedAt: null });
    expect(ilisSyncNotice({ ilis_available: true })).toEqual(ilisSyncNotice({ ilis_available: true, ilis_synced_at: null }));
    expect(ilisSyncNotice({ ilis_available: true })).toBeNull();
    expect(ilisSyncNotice({})).toBeNull();
  });
  it("có mốc đồng bộ: dòng Đồng bộ lúc khi đầu nối khả dụng, cảnh báo kèm mốc khi không", () => {
    const at = "2026-12-08T14:00:00+07:00";
    expect(ilisSyncNotice({ ilis_available: true, ilis_synced_at: at })).toEqual({ kind: "synced", syncedAt: at });
    expect(ilisSyncNotice({ ilis_available: false, ilis_synced_at: at })).toEqual({ kind: "stale", syncedAt: at });
    expect(ilisSyncNotice(undefined)).toBeNull();
  });
});
