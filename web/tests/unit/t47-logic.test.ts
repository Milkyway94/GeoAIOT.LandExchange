// T4.7 — logic thuần của các màn quản trị còn lại và C-14.
import { describe, expect, it } from "vitest";
import { actionLabel, multipleIssuedWarning, responsibleOfficer } from "@/features/admin/cases/caseFinance";
import { groupIssues, impactOf } from "@/features/admin/data-quality/DataQualityPage";
import { mappingKind, oneToManyGroups, type Mapping } from "@/features/admin/address-mapping/mappingModel";
import { countNews, isOwnDraft } from "@/features/admin/news/newsModel";
import { canPrepare, countReports, isClosed } from "@/features/admin/periodic/periodicModel";
import { countByType, ILIS_GROUP, scopeError, scopeResponseText } from "@/features/admin/privacy/privacyModel";
import { growth, monthLabel, previousPeriod, toBillion } from "@/features/admin/reports/reportModel";
import { canConfirmDestruction, retentionText } from "@/features/admin/retention/retentionModel";
import {
  cutoverBlockers,
  formatSettingValue,
  isInlineEditable,
  normalizeSettings,
  parseSettingInput,
  type SystemSetting,
} from "@/features/admin/settings/settingsModel";
import { placeholdersIn } from "@/features/admin/templates/templateModel";
import { draftErrors, fileError, reporterText } from "@/features/complaints/complaintModel";
import { waiveReasonText } from "@/lib/feeWaive";
import { MOCK_DQ_ISSUES, MOCK_MAPPINGS, mockAdminNews, mockPeriodicReports, mockPrivacyRequests, MOCK_SCHEDULES } from "@/mocks/fixtures-t47";

const setting = (over: Partial<SystemSetting>): SystemSetting =>
  ({ key: "k", group_code: "sla", name: "Khoá", version: 1, value: 1, value_type: "integer", is_editable: true, ...over }) as SystemSetting;

describe("A-12 cấu hình", () => {
  it("chuẩn hoá GET /admin/settings dạng nhóm (T4.C2), mảng và một khoá", () => {
    const a = setting({ key: "a" });
    const b = setting({ key: "b", group_code: "automation" });
    expect(normalizeSettings({ sla: [a], automation: [b] }).map((s) => s.key)).toEqual(["a", "b"]);
    expect(normalizeSettings([a]).length).toBe(1);
    expect(normalizeSettings(a).length).toBe(1);
    expect(normalizeSettings(null)).toEqual([]);
  });

  it("lớp chưa kết nối, chưa ổn định hoặc còn bản ghi chờ thì nêu lý do không chọn được", () => {
    expect(cutoverBlockers({ network: "ndachain", status: "not_connected", pending_count: 0 })).toEqual(["Lớp chưa kết nối."]);
    expect(cutoverBlockers({ network: "besu", status: "degraded", pending_count: 2 })).toHaveLength(2);
    expect(cutoverBlockers({ network: "besu", status: "healthy", pending_count: 0 })).toEqual([]);
  });

  it("giá trị hiển thị kèm đơn vị; không có giá trị thì dấu gạch", () => {
    expect(formatSettingValue({ value: 3, value_type: "integer", unit: "ngày làm việc" })).toBe("3 ngày làm việc");
    expect(formatSettingValue({ value: true, value_type: "boolean", unit: null })).toBe("Bật");
    expect(formatSettingValue({ value: null, value_type: "integer", unit: null })).toBe("—");
  });

  it("kiểm khoảng min/max và số nguyên trước khi gửi", () => {
    const s = setting({ min_value: 1, max_value: 10 });
    expect(parseSettingInput(s, "11")).toEqual({ error: "Giá trị tối đa là 10." });
    expect(parseSettingInput(s, "2,5")).toEqual({ error: "Giá trị phải là số nguyên." });
    expect(parseSettingInput(s, "5")).toEqual({ value: 5 });
  });

  it("hai khoá lớp sổ cái, điều kiện Điều 55 và anchor_immediate không sửa bằng hộp thoại chung (không có công tắc tắt)", () => {
    for (const key of ["ledger_primary_network", "ledger_secondary_network", "article55_enabled_conditions", "anchor_immediate"]) {
      expect(isInlineEditable(setting({ key, value_type: "array" }))).toBe(false);
    }
  });
});

describe("A-09, A-20 báo cáo", () => {
  it("kỳ trước cùng độ dài, tăng trưởng và tỷ đồng", () => {
    expect(previousPeriod("2026-12-01", "2026-12-10")).toEqual({ from: "2026-11-21", to: "2026-11-30" });
    expect(growth(110, 100)).toBe("+10,0%");
    expect(growth(5, 0)).toBeNull();
    expect(toBillion(1_500_000_000)).toBe("1,5");
    expect(toBillion(null)).toBe("—");
    expect(monthLabel("2026-03")).toBe("T3");
  });

  it("đếm kỳ theo trạng thái; kỳ đã nộp khoá chỉ đọc", () => {
    const c = countReports(mockPeriodicReports(), MOCK_SCHEDULES);
    expect(c).toMatchObject({ total: 4, finalized: 1, notStarted: 1, overdue: 1 });
    expect(c.byFrequency).toEqual({ monthly: 3, quarterly: 1 });
    expect(isClosed("finalized")).toBe(true);
    expect(canPrepare("finalized")).toBe(false);
    expect(canPrepare("overdue")).toBe(true);
  });
});

describe("A-19, A-13 dữ liệu địa chính", () => {
  it("mức ảnh hưởng và mọi mã đều có dòng kể cả khi 0", () => {
    expect(impactOf({ blocks_transaction: true, severity: "low" })).toBe("block");
    expect(impactOf({ blocks_transaction: false, severity: "low" })).toBe("record");
    const rows = groupIssues(MOCK_DQ_ISSUES);
    expect(rows).toHaveLength(6);
    expect(rows.find((r) => r.code === "e_treasury_ref")).toEqual({ code: "e_treasury_ref", count: 0, impact: null });
    expect(rows.find((r) => r.code === "e_mismatch_owner")?.impact).toBe("block");
  });

  it("đơn vị cũ tách nhiều nơi là một–nhiều, không tự gán", () => {
    const a = MOCK_MAPPINGS.find((x) => x.old_unit_code === "GL-OLD-03") as Mapping;
    expect(mappingKind(a, MOCK_MAPPINGS)).toBe("one_many");
    expect(mappingKind(MOCK_MAPPINGS[0] as Mapping, MOCK_MAPPINGS)).toBe("many_one");
    const g = oneToManyGroups(MOCK_MAPPINGS);
    expect(g).toHaveLength(1);
    expect(g[0]?.targets).toHaveLength(2);
  });
});

describe("A-21, A-15 nội dung", () => {
  it("người soạn không tự phát hành; đếm tin theo ba trạng thái của hợp đồng", () => {
    const news = mockAdminNews();
    expect(isOwnDraft(news[2]!, "2d8b6e3a-0000-4000-8000-000000000001")).toBe(true);
    expect(isOwnDraft(news[1]!, "2d8b6e3a-0000-4000-8000-000000000001")).toBe(false);
    expect(countNews(news)).toEqual({ published: 1, drafts: 2, withdrawn: 1 });
  });

  it("đọc biến thay thế trong mẫu", () => {
    expect(placeholdersIn("Kính gửi {{ho_ten}}, hồ sơ {{ ma_ho_so }} {{ho_ten}}")).toEqual(["ho_ten", "ma_ho_so"]);
  });
});

describe("A-18, A-17 dữ liệu cá nhân và lưu trữ", () => {
  it("thời hạn chưa có thì dấu gạch kèm chờ Sở, không tự đặt con số", () => {
    expect(retentionText({ retention_months: null, is_permanent: false })).toEqual({ value: "—", pending: true });
    expect(retentionText({ retention_months: 120, is_permanent: false })).toEqual({ value: "120 tháng", pending: false });
    expect(canConfirmDestruction({ status: "due", legal_hold: true })).toBe(false);
    expect(canConfirmDestruction({ status: "due", legal_hold: false })).toBe(true);
  });

  it("yêu cầu xoá phải tách từng nhóm kèm căn cứ (BR-028)", () => {
    const d = [
      { group: "Dữ liệu tra cứu", erasable: true, basis: "" },
      { group: ILIS_GROUP, erasable: false, basis: "Ngoài thẩm quyền" },
      { group: "Hồ sơ giao dịch", erasable: null, basis: "" },
    ];
    expect(scopeError(d)).toContain("Hồ sơ giao dịch");
    const ok = d.map((x) => (x.erasable === null ? { ...x, erasable: false, basis: "Tài liệu lưu trữ nhà nước" } : x));
    expect(scopeError(ok)).toBeNull();
    const text = scopeResponseText(ok, "");
    expect(text).toContain("Phần dữ liệu xoá được:\n- Dữ liệu tra cứu");
    expect(text).toContain("- Hồ sơ giao dịch: Tài liệu lưu trữ nhà nước");
  });

  it("đếm bốn loại yêu cầu kèm số quá hạn", () => {
    const c = countByType(mockPrivacyRequests());
    expect(c.map((x) => x.type)).toEqual(["access", "export", "consent_withdrawal", "deletion"]);
    expect(c.find((x) => x.type === "deletion")).toEqual({ type: "deletion", total: 2, overdue: 1 });
  });
});

describe("C-14 và khiếu nại phía cán bộ", () => {
  it("kiểm biểu mẫu gửi mới và tệp quá 10 MB", () => {
    expect(Object.keys(draftErrors({ type: null, caseId: "", title: "ab", content: "ngắn", confirmed: false }))).toEqual(["type", "title", "content", "confirmed"]);
    expect(fileError(11 * 1024 * 1024)).toMatch(/10 MB/);
    expect(fileError(1024)).toBeNull();
  });

  it("danh tính người tố cáo che khi API trả identity_hidden", () => {
    expect(reporterText({ identity_hidden: true, is_identity_protected: true, reporter_citizen_id: null })).toMatch(/được bảo vệ/);
    expect(reporterText({ identity_hidden: false, is_identity_protected: false })).toBe("Công dân đã xác thực VNeID");
  });
});

describe("A-03 còn treo từ V3", () => {
  it("G-17: có current_certificate_id thì không cảnh báo nhiều Giấy chứng nhận", () => {
    const two = [{ id: "c1", status: "issued" as const }, { id: "c2", status: "issued" as const }];
    expect(multipleIssuedWarning(two, "registering", "c1")).toBe(false);
    expect(multipleIssuedWarning(two, "registering", null)).toBe(true);
  });

  it("G-18: cán bộ phụ trách lấy theo nhật ký khi chưa có phân công; nhật ký ghi thao tác", () => {
    const h = [{ actor_kind: "officer" as const, action_code: "case.verify.claim", actor_label: "GL 01", occurred_at: "2026-12-02T08:00:00+07:00" }];
    expect(responsibleOfficer(null, h)).toEqual({ name: "GL 01", unit: null, fromHistory: true });
    expect(responsibleOfficer({ full_name: "Cán bộ A", unit_name: "KV I" }, h)?.fromHistory).toBe(false);
    expect(responsibleOfficer(null, [])).toBeNull();
    expect(actionLabel("case.reject")).toBe("Từ chối hồ sơ");
    expect(actionLabel("case.return")).toBe("Trả lại hồ sơ do quá hạn bổ sung");
  });

  it("khoản miễn hiển thị waive_reason của API", () => {
    expect(waiveReasonText({ amount_vnd: 2_000_000, status: "waived", waive_reason: "Miễn theo Điều giả lập" }, null)).toBe("Miễn theo Điều giả lập");
    expect(waiveReasonText({ amount_vnd: 2_000_000, status: "waived" }, null)).toBeNull();
  });
});
