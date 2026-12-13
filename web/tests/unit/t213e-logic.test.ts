import { describe, expect, it } from "vitest";
import { ApiError } from "@/api/errors";
import {
  approveGate,
  buildApproveBody,
  buildConclusionBody,
  conclusionError,
  needsConclusion,
  parseRejectReasons,
  receiveErrorText,
  rejectReasonErrorText,
  type ManualConclusion,
  type VerificationDetail,
} from "@/features/admin/common/decisions";
import { isIdentityPaper, visibleCaseDocuments } from "@/features/admin/common/documents";
import { intakeReceiptStatus } from "@/features/citizen/case/CaseSide";
import { MAX_RETURN_PATH_LENGTH, safeReturnPath } from "@/features/citizen/session/session";
import { citizenRedirectUri } from "@/features/login/VneidLoginButton";
import { signatureInvalidText } from "@/features/signing/remoteSigning";
import { isAllowedCitizenRedirect } from "@/mocks/handlers";

const ORIGIN = "http://localhost:3000";

describe("QT-VR4: đích quay lại chống chuyển hướng mở", () => {
  it("nhận đường dẫn nội bộ, giữ chuỗi truy vấn và phân đoạn", () => {
    expect(safeReturnPath("/ho-so/GL-HS-0001", ORIGIN)).toBe("/ho-so/GL-HS-0001");
    expect(safeReturnPath("/tin/abc?tab=gia#khoi", ORIGIN)).toBe("/tin/abc?tab=gia#khoi");
    expect(safeReturnPath("/thua-dat-cua-toi")).toBe("/thua-dat-cua-toi");
  });

  it.each([
    ["rỗng", ""],
    ["null", null],
    ["không bắt đầu bằng /", "ho-so"],
    ["hai gạch chéo", "//evil.example"],
    ["gạch chéo ngược sau /", "/\\evil.example"],
    ["có gạch chéo ngược ở giữa", "/ho-so\\..\\x"],
    ["lược đồ https", "https://evil.example/x"],
    ["lược đồ javascript", "javascript:alert(1)"],
    ["ký tự xuống dòng", "/ho-so\n//evil"],
    ["ký tự tab", "/ho\tso"],
    ["ký tự NUL", "/ho-so\u0000"],
    ["ký tự điều khiển C1", "/ho-so\u0085"],
    ["trỏ tới /dang-nhap", "/dang-nhap"],
    ["route con của /dang-nhap", "/dang-nhap/xu-ly?code=a&state=b"],
    ["/dang-nhap viết hoa", "/DANG-NHAP"],
    ["/dang-nhap mã hoá phần trăm", "/%64ang-nhap"],
    ["/dang-nhap qua dấu chấm", "/./dang-nhap/phien"],
    ["mã hoá phần trăm hỏng", "/%E0%A4%A"],
  ])("từ chối: %s", (_name, value) => {
    expect(safeReturnPath(value as string | null, ORIGIN)).toBe("/tong-quan");
  });

  it("dài quá 512 ký tự thì dùng /tong-quan; đúng 512 thì nhận", () => {
    const ok = `/${"a".repeat(MAX_RETURN_PATH_LENGTH - 1)}`;
    expect(safeReturnPath(ok, ORIGIN)).toBe(ok);
    expect(safeReturnPath(`${ok}a`, ORIGIN)).toBe("/tong-quan");
  });

  it("không nhầm route có tiền tố giống /dang-nhap", () => {
    expect(safeReturnPath("/dang-nhap-khac", ORIGIN)).toBe("/dang-nhap-khac");
  });
});

describe("QT-VR1, QT-VR2: redirect_uri đúng một giá trị", () => {
  it("luôn là <origin>/dang-nhap/xu-ly, không chuỗi truy vấn", () => {
    expect(citizenRedirectUri(ORIGIN)).toBe("http://localhost:3000/dang-nhap/xu-ly");
    expect(citizenRedirectUri("https://san.cantho.gov.vn/tin/1?quay_lai=/x#y")).toBe("https://san.cantho.gov.vn/dang-nhap/xu-ly");
  });

  it("MSW so khớp tuyệt đối như identity-service", () => {
    expect(isAllowedCitizenRedirect("http://localhost:3000/dang-nhap/xu-ly")).toBe(true);
    expect(isAllowedCitizenRedirect("http://localhost:3000/dang-nhap/xu-ly?quay_lai=%2Ftong-quan")).toBe(false);
    expect(isAllowedCitizenRedirect("http://localhost:3000/auth/callback")).toBe(false);
    expect(isAllowedCitizenRedirect("http://localhost:3000/dang-nhap/xu-ly#x")).toBe(false);
  });
});

const pass = (code: "has_certificate" | "no_dispute" | "no_seizure" | "within_term") => ({ condition_code: code, result: "pass" as const, data_source: "ilis" as const });

function verification(over: Partial<VerificationDetail> = {}): VerificationDetail {
  return {
    conditions: [pass("has_certificate"), pass("no_dispute"), pass("no_seizure"), pass("within_term")],
    supplementary_checks: [{ check_code: "no_right_restriction", result: "pass", data_source: "ilis" }],
    active_restrictions: [],
    ...over,
  };
}

const DRAFT: ManualConclusion = { result: "pass", dataSource: "planning_db", sourceReference: "Tra cứu lớp quy hoạch giả lập 13/12", evidenceNote: "Không thuộc diện thu hồi" };

describe("G-APPROVE-NOTE và kết luận thủ công (L8)", () => {
  it("thân duyệt giữ evidence_note và source_reference đã ghi khi kết luận", () => {
    const v = verification({
      conditions: [
        pass("has_certificate"),
        { condition_code: "no_dispute", result: "pass", data_source: "ward_committee", source_reference: "Văn bản UBND giả lập", evidence_note: "Đã gọi điện xác nhận" },
        pass("no_seizure"),
        pass("within_term"),
      ],
      supplementary_checks: [{ check_code: "no_right_restriction", result: "pass", data_source: "planning_db", evidence_note: "Ghi chú kiểm bổ sung" }],
    });
    const body = buildApproveBody(v, "");
    expect(body.verification_results[1]).toEqual({
      condition_code: "no_dispute",
      result: "pass",
      data_source: "ward_committee",
      source_reference: "Văn bản UBND giả lập",
      evidence_note: "Đã gọi điện xác nhận",
    });
    expect(body.supplementary_check_results[0]).toMatchObject({ evidence_note: "Ghi chú kiểm bổ sung" });
  });

  it("khoản còn chờ: cần kết luận; kết luận xong đủ bốn khoản thì duyệt được", () => {
    expect(needsConclusion("manual_check")).toBe(true);
    expect(needsConclusion("pending")).toBe(true);
    expect(needsConclusion(undefined)).toBe(true);
    expect(needsConclusion("pass")).toBe(false);
    const pending = verification({ conditions: [pass("has_certificate"), { condition_code: "no_dispute", result: "manual_check" }, pass("no_seizure"), pass("within_term")] });
    expect(approveGate(pending, false).allowed).toBe(false);
    expect(approveGate(verification(), false).allowed).toBe(true);
  });

  it("kiểm bổ sung còn chờ thì chặn; có kết luận của cán bộ thì cho duyệt và gửi kết luận đó", () => {
    const v = verification({ supplementary_checks: [{ check_code: "no_right_restriction", result: "manual_check", data_source: "officer_manual" }] });
    expect(approveGate(v, false).allowed).toBe(false);
    expect(approveGate(v, false, DRAFT).allowed).toBe(true);
    const body = buildApproveBody(v, "", DRAFT);
    expect(body.supplementary_check_results).toEqual([
      { check_code: "no_right_restriction", result: "pass", data_source: "planning_db", source_reference: "Tra cứu lớp quy hoạch giả lập 13/12", evidence_note: "Không thuộc diện thu hồi" },
    ]);
    expect(body.verification_results).toHaveLength(4);
  });

  it("thân PATCH kết luận: bắt buộc căn cứ, bỏ ghi chú rỗng", () => {
    expect(conclusionError({ sourceReference: "  " })).toMatch(/căn cứ/);
    expect(conclusionError({ sourceReference: "Văn bản số 12" })).toBeNull();
    expect(buildConclusionBody({ ...DRAFT, evidenceNote: "  " })).toEqual({ result: "pass", data_source: "planning_db", source_reference: "Tra cứu lớp quy hoạch giả lập 13/12" });
  });
});

describe("L7, L10 và thông điệp lỗi", () => {
  it("tiếp nhận: 409 báo hồ sơ vừa đổi, 403 CASE_TYPE_NOT_ASSIGNED nêu rõ hình thức", () => {
    expect(receiveErrorText(new ApiError(409, "x", "CONFLICT_STALE_VERSION"))).toMatch(/vừa được thay đổi/);
    expect(receiveErrorText(new ApiError(403, "x", "CASE_TYPE_NOT_ASSIGNED"))).toMatch(/Hình thức giao dịch/);
  });

  it("từ chối: 422 CASE_REJECT_REASON_REQUIRED phân biệt inactive và unknown", () => {
    const inactive = new ApiError(422, "x", "CASE_REJECT_REASON_REQUIRED", undefined, [{ field: "reject_reason_code", issue: "inactive" }]);
    const unknown = new ApiError(422, "x", "CASE_REJECT_REASON_REQUIRED", undefined, [{ field: "reject_reason_code", issue: "unknown" }]);
    expect(rejectReasonErrorText(inactive)).toMatch(/ngừng sử dụng/);
    expect(rejectReasonErrorText(unknown)).toMatch(/không có trong danh mục/);
    expect(rejectReasonErrorText(new ApiError(403, "x", "PERMISSION_DENIED"))).toBeNull();
  });

  it("danh mục từ chối không bao giờ có mẫu quá hạn bổ sung (trả lại, không phải từ chối)", () => {
    const base = { name: "Quá hạn bổ sung hồ sơ", legal_basis: "x", is_appealable: true, appeal_days: 30, is_active: true };
    expect(parseRejectReasons([{ ...base, code: "supplement_expired" }])).toEqual([]);
  });

  it("C-09: thông điệp riêng cho signer_identity_unverifiable và signer_mismatch", () => {
    const err = (issue: string) => new ApiError(403, "x", "AUTH_SIGNATURE_INVALID", undefined, [{ field: "signature", issue }]);
    expect(signatureInvalidText(err("signer_identity_unverifiable"), "citizen")).toMatch(/không mang số định danh/);
    expect(signatureInvalidText(err("signer_identity_unverifiable"), "citizen")).toMatch(/tại quầy/);
    expect(signatureInvalidText(err("signer_mismatch"), "citizen")).toMatch(/không phải của bạn/);
    expect(signatureInvalidText(err("signer_mismatch"), "officer")).toMatch(/chứng thư đang khai/);
    expect(signatureInvalidText(err("digest_mismatch"), "citizen")).toBeNull();
  });
});

describe("ràng buộc 8 và G2", () => {
  it("không hiển thị giấy tờ nhân thân trong danh sách đính kèm", () => {
    expect(isIdentityPaper({ file_name: "CMND_chu_so_huu.pdf" })).toBe(true);
    expect(isIdentityPaper({ document_type: { code: "x", name: "Căn cước công dân" } })).toBe(true);
    expect(isIdentityPaper({ file_name: "so-ho-khau.pdf" })).toBe(true);
    expect(isIdentityPaper({ file_name: "hop-dong-gia-lap.pdf", document_type: { code: "notarized_contract", name: "Hợp đồng đã công chứng" } })).toBe(false);
    expect(visibleCaseDocuments([{ file_name: "CMND_chu_so_huu.pdf" }, { file_name: "gcn-gia-lap.pdf" }])).toEqual([{ file_name: "gcn-gia-lap.pdf" }]);
  });

  it("giấy tiếp nhận: 404 not_generated là chưa phát hành, không phải lỗi tải", () => {
    expect(intakeReceiptStatus(null)).toBe("ready");
    expect(intakeReceiptStatus(new ApiError(404, "x", "NOT_FOUND", undefined, [{ field: "intake_receipt", issue: "not_generated" }]))).toBe("not_generated");
    expect(intakeReceiptStatus(new ApiError(404, "x", "NOT_FOUND", undefined, [{ field: "case", issue: "not_received" }]))).toBe("not_received");
    expect(intakeReceiptStatus(new ApiError(502, "x", "INTEGRATION_UNAVAILABLE"))).toBe("error");
  });
});
