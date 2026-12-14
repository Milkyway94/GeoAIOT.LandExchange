// Kiểm phần logic thêm ở T2.13 (lược đồ mới từ T2.C3).
import { describe, expect, it } from "vitest";
import { validatorView } from "@/features/admin/common/anchor";
import { ALERT_NOTE_MIN, acknowledgeError } from "@/features/admin/audit/SecurityAlerts";
import { NOTE_MAX, noteError } from "@/features/admin/cases/AssignDialogs";
import { resolutionCount } from "@/features/admin/parcels/ParcelsPage";
import { EMPTY_OFFICER_DRAFT, buildOfficerCreate, officerDraftErrors } from "@/features/admin/users/UserDialogs";
import { officerQuery } from "@/features/admin/users/UsersPage";
import { groupCounts } from "@/features/cases/caseListView";
import { caseAnchorView, closureView } from "@/features/citizen/case/caseDetailView";
import { hasIntakeReceipt } from "@/features/citizen/case/CaseSide";
import { buildReconcileBody } from "@/features/citizen/parcels/MyParcelsPage";
import { MOCK_TIMELINES } from "@/mocks/fixtures-citizen";

describe("A-10 validator trực tuyến (validators_online)", () => {
  it("bốn validator cần ba để đồng thuận IBFT 2.0", () => {
    expect(validatorView({ validator_count: 4, validators_online: 3 })).toEqual({ kind: "known", online: 3, total: 4, quorum: 3, belowQuorum: false });
    expect(validatorView({ validator_count: 4, validators_online: 2 })).toMatchObject({ belowQuorum: true });
  });
  it("null là chưa đọc được, không suy từ validator_count", () => {
    expect(validatorView({ validator_count: 4, validators_online: null })).toEqual({ kind: "unknown", total: 4 });
    expect(validatorView({ validator_count: null, validators_online: null })).toEqual({ kind: "none" });
  });
});

describe("A-08 tài khoản cán bộ", () => {
  const draft = {
    ...EMPTY_OFFICER_DRAFT,
    username: " canbo.moi ",
    fullName: "Cán bộ giả lập mới",
    email: "canbo.moi@gialap.vn",
    unitName: "Chi nhánh giả lập",
    role: "verification_officer",
    scopeKind: "branch" as const,
    branchId: "b1",
    reason: "Quyết định điều động giả lập",
  };
  it("thiếu trường bắt buộc thì báo lỗi", () => {
    expect(officerDraftErrors(EMPTY_OFFICER_DRAFT).length).toBeGreaterThan(0);
    expect(officerDraftErrors(draft)).toEqual([]);
    expect(officerDraftErrors({ ...draft, branchId: "" })).toContain("Chọn chi nhánh cho phạm vi dữ liệu.");
  });
  it("thân tạo tài khoản không có mật khẩu, phạm vi theo chi nhánh", () => {
    const body = buildOfficerCreate(draft);
    expect(body.username).toBe("canbo.moi");
    expect(body.data_scopes).toEqual([{ scope_kind: "branch", registry_branch_id: "b1", allow_personal_data: true }]);
    expect(Object.keys(body)).not.toContain("password");
  });
  it("bộ lọc danh sách: trường trống không gửi", () => {
    expect(officerQuery({ q: " ", status: "", role: "", overdue: false }, 1)).toEqual({ page: 1, page_size: expect.any(Number) });
    expect(officerQuery({ q: "an", status: "locked", role: "unit_leader", overdue: true }, 2)).toMatchObject({
      q: "an",
      account_status: ["locked"],
      role_code: ["unit_leader"],
      access_review_overdue: true,
    });
  });
});

describe("ghi chú hồ sơ và ghi nhận cảnh báo", () => {
  it("ghi chú không rỗng, không quá giới hạn", () => {
    expect(noteError("  ")).toMatch(/Nhập nội dung/);
    expect(noteError("a".repeat(NOTE_MAX + 1))).toMatch(/tối đa/);
    expect(noteError("Đã gọi điện cho công dân")).toBeNull();
  });
  it("ghi nhận cảnh báo cần ghi chú đủ dài", () => {
    expect(acknowledgeError("ngắn")).toMatch(String(ALERT_NOTE_MIN));
    expect(acknowledgeError("Đã kiểm tra nhật ký đăng nhập")).toBeNull();
  });
});

describe("A-07 đối soát địa chỉ cũ", () => {
  it("trạng thái vắng mặt là 0; chưa có số liệu là null", () => {
    expect(resolutionCount({ needs_manual: 2 }, "unresolved")).toBe(0);
    expect(resolutionCount({ needs_manual: 2 }, "needs_manual")).toBe(2);
    expect(resolutionCount(undefined, "needs_manual")).toBeNull();
  });
});

describe("cổng công dân: lược đồ mới", () => {
  it("state_counts gộp theo nhóm; không có thì null", () => {
    const c = groupCounts({ verifying: 2, received: 1, completed: 1, rejected: 1, returned: 1, draft: 1 });
    expect(c).toEqual({ all: 7, processing: 3, action: 1, done: 1, closed: 2 });
    expect(groupCounts(undefined)).toBeNull();
  });
  it("từ chối: lý do và hạn khiếu nại lấy từ reject_reason của hồ sơ", () => {
    const v = closureView("rejected", [], { code: "x", name: "Tên lý do", legal_basis: "Căn cứ", appeal_deadline_at: "2026-12-10T23:59:59+07:00" });
    expect(v).toMatchObject({ kind: "rejected", reasonName: "Tên lý do", legalBasis: "Căn cứ", appealDeadlineAt: "2026-12-10T23:59:59+07:00" });
    const fallback = closureView("rejected", MOCK_TIMELINES["GL-HS-0003"] ?? [], null);
    expect(fallback).toMatchObject({ kind: "rejected", appealDeadlineAt: null });
    expect(fallback && "reasonName" in fallback ? fallback.reasonName : null).toMatch(/tranh chấp/);
  });
  it("mốc quyết định: chờ ghi mốc thì không có mã", () => {
    expect(caseAnchorView({ status: "pending", verification_code: null, anchored_at: null }).verificationCode).toBeNull();
    expect(caseAnchorView({ status: "confirmed", verification_code: "GLma", anchored_at: "2026-09-30T10:20:00+07:00" }).verificationCode).toBe("GLma");
  });
  it("giấy tiếp nhận chỉ có sau bước tiếp nhận", () => {
    expect(hasIntakeReceipt({ state: "verifying", timeline: [...(MOCK_TIMELINES["GL-HS-0001"] ?? [])] })).toBe(true);
    expect(hasIntakeReceipt({ state: "submitted", timeline: [] })).toBe(false);
    expect(hasIntakeReceipt({ state: "rejected", timeline: [...(MOCK_TIMELINES["GL-HS-0003"] ?? [])] })).toBe(false);
  });
  it("đối chiếu GCN: chỉ gửi trường đã nhập, số GCN bắt buộc", () => {
    expect(buildReconcileBody({ certificateNo: " CS 01 ", mapSheetNo: "", parcelNo: "12", note: " " })).toEqual({ certificate_no: "CS 01", parcel_no: "12" });
  });
});
