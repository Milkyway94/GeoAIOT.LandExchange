import { describe, expect, it } from "vitest";
import { parseSyncErrorFilters, serializeSyncErrorFilters, syncErrorQuery } from "@/features/admin/integrations/filters";
import {
  actionPlan,
  buildResolveBody,
  compareRows,
  describeCron,
  displayErrorCode,
  formatLatency,
  resolveError,
  type ResolveDraft,
} from "@/features/admin/integrations/syncErrors";
import { groupAdminUnits } from "@/features/public/catalog/catalogs";
import { unitName } from "@/lib/format";

const TA = { code: "GL-TA", name: "Phường Tân An" };
const NK = { code: "GL-NK", name: "Phường Ninh Kiều" };
const draft = (p: Partial<ResolveDraft>): ResolveDraft => ({ action: "", adminUnitCode: "", note: "", unlockParcel: false, ...p });

describe("hành động theo mã lỗi (QT-I2, QT-I3)", () => {
  it("lệch chủ và lệch diện tích chỉ có confirm_external, confirm_platform", () => {
    expect(actionPlan("e_mismatch_owner")).toEqual({ kind: "compare", actions: ["confirm_external", "confirm_platform"] });
    expect(actionPlan("e_area_diff")).toEqual({ kind: "compare", actions: ["confirm_external", "confirm_platform"] });
  });
  it("địa chỉ chưa xác định thì chọn đơn vị; Kho bạc và mã khác không mở quyết định", () => {
    expect(actionPlan("e_addr_unresolved").kind).toBe("select_unit");
    expect(actionPlan("e_treasury_ref").kind).toBe("unavailable");
    expect(actionPlan("e_cert_not_found").kind).toBe("unavailable");
    expect(actionPlan("e_other").kind).toBe("unavailable");
  });
});

describe("kiểm thân quyết định", () => {
  const owner = { error_code: "e_mismatch_owner" as const, admin_unit_candidates: [] };
  const addr = { error_code: "e_addr_unresolved" as const, admin_unit_candidates: [TA, NK] };

  it("bắt buộc chọn cách xử lý và ghi chú tối thiểu 10 ký tự", () => {
    expect(resolveError(draft({}), owner)).toMatch(/Chọn cách xử lý/);
    expect(resolveError(draft({ action: "confirm_external", note: "ngắn" }), owner)).toMatch(/tối thiểu 10/);
    expect(resolveError(draft({ action: "confirm_external", note: "Đã đối chiếu hồ sơ gốc" }), owner)).toBeNull();
  });
  it("không cho select_admin_unit với lỗi lệch chủ", () => {
    expect(resolveError(draft({ action: "select_admin_unit", note: "Đã đối chiếu hồ sơ gốc" }), owner)).toMatch(/Chọn cách xử lý/);
  });
  it("đơn vị phải nằm trong danh sách ứng viên", () => {
    expect(resolveError(draft({ action: "select_admin_unit", adminUnitCode: "GL-KHAC", note: "Đã xác minh thực địa" }), addr)).toMatch(/danh sách ứng viên/);
    expect(resolveError(draft({ action: "select_admin_unit", adminUnitCode: "GL-NK", note: "Đã xác minh thực địa" }), addr)).toBeNull();
  });
  it("chỉ gửi admin_unit_code khi select_admin_unit, ghi chú bỏ khoảng trắng", () => {
    expect(buildResolveBody(draft({ action: "confirm_platform", adminUnitCode: "GL-NK", note: "  Giữ dữ liệu sàn vì đúng  " }))).toEqual({
      resolution_action: "confirm_platform",
      resolution_note: "Giữ dữ liệu sàn vì đúng",
      unlock_parcel: false,
    });
    expect(buildResolveBody(draft({ action: "select_admin_unit", adminUnitCode: "GL-NK", note: "Đã xác minh thực địa", unlockParcel: true }))).toEqual({
      resolution_action: "select_admin_unit",
      resolution_note: "Đã xác minh thực địa",
      unlock_parcel: true,
      admin_unit_code: "GL-NK",
    });
  });
});

describe("bảng đối chiếu hai cột (UI-06)", () => {
  it("hợp khoá hai phía, đánh dấu dòng lệch, định dạng diện tích", () => {
    const rows = compareRows({ area_m2: 312.4, map_sheet_no: "42" }, { area_m2: 318.9, map_sheet_no: "42" });
    expect(rows).toHaveLength(2);
    expect(rows[0]).toMatchObject({ label: "Diện tích", differs: true });
    expect(rows[0]?.platform).toContain("312,4");
    expect(rows[1]).toMatchObject({ key: "map_sheet_no", differs: false });
  });
  it("thiếu một phía thì dấu gạch", () => {
    const rows = compareRows(null, { owner_name: "A" });
    expect(rows[0]).toMatchObject({ platform: "—", external: "A", differs: true });
  });
});

describe("đầu nối và lịch", () => {
  it("chưa kết nối hoặc chưa đo thì dấu gạch, không 0 ms", () => {
    expect(formatLatency({ status: "not_connected", avg_latency_ms: 0 })).toBe("—");
    expect(formatLatency({ status: "healthy", avg_latency_ms: null })).toBe("—");
    expect(formatLatency({ status: "healthy", avg_latency_ms: 1840 })).toBe("1.840 ms");
  });
  it("diễn đạt cron thường gặp, dạng lạ giữ nguyên", () => {
    expect(describeCron("0 2 * * *")).toBe("02:00 hằng ngày");
    expect(describeCron("0 6,18 * * *")).toBe("06:00 và 18:00 hằng ngày");
    expect(describeCron("0 */2 * * *")).toBe("mỗi 2 giờ");
    expect(describeCron("0 22 * * 5")).toBe("22:00 thứ Sáu");
    expect(describeCron("0 0 1 * *")).toBe("0 0 1 * *");
    expect(describeCron(null)).toBeNull();
  });
  it("mã lỗi hiển thị kiểu artboard", () => {
    expect(displayErrorCode("e_mismatch_owner")).toBe("E-MISMATCH-OWNER");
  });
});

describe("bộ lọc hàng đợi trên URL", () => {
  it("đọc và ghi lại đúng, bỏ giá trị lạ", () => {
    const f = parseSyncErrorFilters(new URLSearchParams("ma_loi=e_area_diff&trang_thai=resolved&dau_noi=ilis&trang=2&loi=5e2b0000-0000-4000-8000-000000000003"));
    expect(f).toEqual({ code: "e_area_diff", status: "resolved", endpoint: "ilis", page: 2, selected: "5e2b0000-0000-4000-8000-000000000003" });
    expect(parseSyncErrorFilters(new URLSearchParams(serializeSyncErrorFilters(f)))).toEqual(f);
    const bad = parseSyncErrorFilters(new URLSearchParams("ma_loi=xoa&trang_thai=x&dau_noi=a;b&loi=1"));
    expect(bad).toEqual({ code: "", status: "", endpoint: "", page: 1, selected: "" });
  });
  it("mặc định chỉ lấy bản ghi chờ xử lý; 'all' bỏ lọc trạng thái", () => {
    const f = parseSyncErrorFilters(new URLSearchParams(""));
    expect(syncErrorQuery(f, 20)).toEqual({ status: ["open", "investigating"], page: 1, page_size: 20 });
    expect(syncErrorQuery({ ...f, status: "all" }, 20)).toEqual({ page: 1, page_size: 20 });
  });
});

describe("dọn theo T2.C2", () => {
  it("AdminUnitRef.name null thì hiện mã, không suy tên", () => {
    expect(unitName({ code: "GL-TA", name: null })).toBe("GL-TA");
    expect(unitName(null)).toBe("—");
    expect(unitName(TA)).toBe("Phường Tân An");
  });
  it("nhóm địa bàn cũ ưu tiên legacy_province_name của AdminUnitRef", () => {
    const groups = groupAdminUnits(
      [
        { code: "GL-A", name: "Phường A", level: "ward", legacy_province_code: "GL-HG", legacy_province_name: "Hậu Giang cũ" },
        { code: "GL-B", name: null, level: "ward", legacy_province_code: "GL-ST", legacy_province_name: null },
      ],
      { "GL-HG": "Tên khác", "GL-ST": "Sóc Trăng cũ" },
    );
    expect(groups.map((g) => g.label)).toEqual(["Hậu Giang cũ", "Sóc Trăng cũ"]);
  });
});
