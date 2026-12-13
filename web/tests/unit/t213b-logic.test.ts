import { describe, expect, it } from "vitest";
import { ApiError, fieldErrors } from "@/api/errors";
import { auditTextQuery, clientIpError, isIpOrCidr } from "@/features/admin/audit/auditFilters";
import { buildPreviewBody, hasUnplacedError, placeholderErrors } from "@/features/admin/templates/preview";
import {
  buildCloseBody,
  buildMarkBody,
  canMarkOfficer,
  closeNoteRequired,
  closeReviewError,
  reviewedInReview,
  reviewForOfficer,
  reviewOpenedDate,
  type AccessReview,
} from "@/features/admin/users/accessReview";

const BR = { id: "b-1", branch_code: "KV-1", name: "Chi nhánh 1" };
const review = (p: Partial<AccessReview>): AccessReview => ({
  id: "r", scope_kind: "city", status: "open", opened_at: "2026-12-01T09:00:00+07:00", due_date: "2026-12-31", account_count: 3, reviewed_count: 1, ...p,
});

describe("đã rà soát trong đợt theo last_access_review_at (T2.C8, docs/04 mục 3.15)", () => {
  it("ngày mở đợt tính theo Asia/Ho_Chi_Minh, không theo UTC", () => {
    // 17:30 UTC ngày 30/11 là 00:30 ngày 01/12 giờ Việt Nam.
    expect(reviewOpenedDate({ opened_at: "2026-11-30T17:30:00Z" })).toBe("2026-12-01");
    expect(reviewOpenedDate({ opened_at: "không phải ngày" })).toBeNull();
  });
  it("ngày rà soát không trước ngày mở đợt thì đã rà soát; trước hoặc null thì chưa", () => {
    const r = review({ opened_at: "2026-11-30T17:30:00Z" });
    expect(reviewedInReview({ last_access_review_at: "2026-12-01" }, r)).toBe(true);
    expect(reviewedInReview({ last_access_review_at: "2026-12-05" }, r)).toBe(true);
    expect(reviewedInReview({ last_access_review_at: "2026-11-30" }, r)).toBe(false);
    expect(reviewedInReview({ last_access_review_at: null }, r)).toBe(false);
    expect(reviewedInReview({}, r)).toBe(false);
  });
});

describe("rà soát quyền A-08 (T2.C5)", () => {
  it("chọn đợt chi nhánh của tài khoản trước, rồi đợt toàn thành phố; bỏ đợt đã đóng", () => {
    const city = review({ id: "city" });
    const branch = review({ id: "br", scope_kind: "branch", registry_branch: BR });
    const closed = review({ id: "old", scope_kind: "branch", registry_branch: BR, status: "closed" });
    expect(reviewForOfficer({ registry_branch: BR }, [city, branch])?.id).toBe("br");
    expect(reviewForOfficer({ registry_branch: { id: "b-2" } }, [city, branch])?.id).toBe("city");
    expect(reviewForOfficer({ registry_branch: BR }, [closed])).toBeNull();
  });
  it("không tự rà soát chính mình", () => {
    expect(canMarkOfficer("a", "a")).toBe(false);
    expect(canMarkOfficer("a", "b")).toBe(true);
    expect(canMarkOfficer(undefined, "b")).toBe(false);
  });
  it("thân đánh dấu và đóng đợt đúng lược đồ", () => {
    expect(buildMarkBody("r", "confirmed", "  ")).toEqual({ access_review_id: "r", outcome: "confirmed" });
    expect(buildMarkBody("r", "adjusted", " đã bỏ vai trò ")).toEqual({ access_review_id: "r", outcome: "adjusted", note: "đã bỏ vai trò" });
    expect(buildCloseBody("")).toEqual({ note: null });
  });
  it("còn tài khoản chưa rà soát thì ghi chú đóng đợt bắt buộc", () => {
    expect(closeNoteRequired({ account_count: 3, reviewed_count: 1 })).toBe(true);
    expect(closeReviewError({ account_count: 3, reviewed_count: 1 }, " ")).toMatch(/lý do đóng đợt/);
    expect(closeReviewError({ account_count: 3, reviewed_count: 1 }, "Hai cán bộ nghỉ phép")).toBeNull();
    expect(closeReviewError({ account_count: 3, reviewed_count: 3 }, "")).toBeNull();
  });
});

describe("lọc nhật ký A-10 theo IP, đối tượng, người thực hiện", () => {
  it("nhận IPv4, IPv6, CIDR; từ chối dạng sai", () => {
    for (const ok of ["10.80.12.5", "10.80.12.0/24", "0.0.0.0/0", "2001:db8::1", "2001:db8::/32", "::1", "::ffff:10.0.0.1", "fe80:0:0:0:0:0:0:1/128"]) {
      expect(isIpOrCidr(ok), ok).toBe(true);
    }
    for (const bad of ["1", "10.80.12", "10.80.12.256", "10.80.12.0/33", "2001:db8::/129", "2001:::1", "1:2:3:4:5:6:7:8:9", "abc", "10.0.0.1/24/1", "10.0.0.1/"]) {
      expect(isIpOrCidr(bad), bad).toBe(false);
    }
    expect(clientIpError("")).toBeNull();
    expect(clientIpError("10.0.0.300")).toMatch(/dải CIDR/);
  });
  it("tham số gửi đi bỏ ô trống và IP sai dạng", () => {
    expect(auditTextQuery({ target: " GL-HS-1 ", actor: "officer", ip: "10.0.0.0/8" })).toEqual({ target_label: "GL-HS-1", actor_kind: "officer", client_ip: "10.0.0.0/8" });
    expect(auditTextQuery({ target: "", actor: "", ip: "10.0.0" })).toEqual({});
  });
});

describe("xem thử mẫu thông báo: lỗi thiếu placeholder (T2.C5)", () => {
  const err = new ApiError(400, "Dữ liệu đầu vào không hợp lệ.", "VALIDATION_FAILED", "x", [
    { field: "sample_data.case_code", issue: "Thiếu giá trị." },
    { field: "channel", issue: "Sai kênh." },
  ]);
  it("tách lỗi theo trường sample_data.<placeholder>", () => {
    expect(placeholderErrors(err)).toEqual({ case_code: "Thiếu giá trị." });
    expect(fieldErrors(err)).toEqual({ "sample_data.case_code": "Thiếu giá trị.", channel: "Sai kênh." });
    expect(placeholderErrors(new ApiError(503, "x"))).toEqual({});
  });
  it("lỗi gắn đủ vào ô thì không hiện lỗi chung", () => {
    expect(hasUnplacedError(err, ["case_code"])).toBe(false);
    expect(hasUnplacedError(new ApiError(503, "x"), ["case_code"])).toBe(true);
    expect(hasUnplacedError(null, ["case_code"])).toBe(false);
  });
  it("ô trống không gửi để máy chủ báo thiếu", () => {
    expect(buildPreviewBody(["a", "b"], { a: " x ", b: "" }, "sms")).toEqual({ sample_data: { a: "x" }, channel: "sms" });
  });
});
