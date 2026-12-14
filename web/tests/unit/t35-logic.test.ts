import { describe, expect, it } from "vitest";
import { validateHeirs, heirTotal, type HeirRow } from "@/features/citizen/submit-types/heirs";
import {
  FEE_PLACEHOLDER,
  PCT_DECIMALS,
  PCT_TOTAL,
  appliedSteps,
  compatCell,
  draftHref,
  formatPctUnits,
  handlingAgencies,
  leaseTermProblem,
  monthsBetween,
  mortgageTermProblem,
  parseScaled,
  shareMessage,
  shareTotal,
  submitHref,
  toApiNumber,
  validateScope,
} from "@/features/citizen/submit-types/typeView";
import { MOCK_COMPATIBILITY, mockProcedure, typedAllowed } from "@/mocks/fixtures-submit-types";

describe("số thập phân chính xác của phần nhận", () => {
  it("đọc theo dấu phẩy hoặc chấm, từ chối thừa chữ số thập phân", () => {
    expect(parseScaled("40", PCT_DECIMALS)).toBe(400_000);
    expect(parseScaled("33,3333", PCT_DECIMALS)).toBe(333_333);
    expect(parseScaled("33.33334", PCT_DECIMALS)).toBeNull();
    expect(parseScaled("abc", PCT_DECIMALS)).toBeNull();
    expect(parseScaled("180,5", 2)).toBe(18_050);
  });

  it("ba phần 33,3333 + 33,3333 + 33,3334 đúng tuyệt đối 100%, không sai số thực", () => {
    const t = shareTotal("percentage", [333_333, 333_333, 333_334], 18_600);
    expect(t.total).toBe(PCT_TOTAL);
    expect(t.ok).toBe(true);
    // 0.1 + 0.2 kiểu số thực sẽ lệch; số nguyên thì không.
    expect(shareTotal("percentage", [100_000, 200_000, 700_000], 100).ok).toBe(true);
  });

  it("thiếu, thừa nêu rõ bao nhiêu phần trăm và bao nhiêu mét vuông", () => {
    const short = shareTotal("percentage", [400_000, 300_000, 200_000], 18_600);
    expect(short.ok).toBe(false);
    expect(shareMessage(short)).toBe("Còn thiếu 10,0% (18,6 m²) so với diện tích thửa đất.");
    const over = shareTotal("percentage", [600_000, 500_000], 18_600);
    expect(shareMessage(over)).toBe("Đang thừa 10,0% (18,6 m²) so với diện tích thửa đất.");
    expect(shareTotal("percentage", [], 18_600).ok).toBe(false);
  });

  it("chia theo diện tích: tổng phải bằng đúng diện tích thửa", () => {
    expect(shareTotal("area", [10_000, 8_600], 18_600).ok).toBe(true);
    expect(shareTotal("area", [10_000, 8_599], 18_600).ok).toBe(false);
  });

  it("số gửi lên API dựng từ chuỗi, đúng bội 0,0001", () => {
    expect(toApiNumber(333_333, 4)).toBe(33.3333);
    expect(toApiNumber(400_000, 4)).toBe(40);
    expect(toApiNumber(5, 4)).toBe(0.0005);
    expect(formatPctUnits(333_333)).toBe("33,3333%");
  });
});

describe("người nhận thừa kế", () => {
  const row = (over: Partial<HeirRow>): HeirRow => ({ key: "k", nationalId: "", masked: null, fullName: null, relation: "", share: "", ...over });

  it("dòng đã lưu chỉ còn số đã che phải nhập lại số định danh đầy đủ", () => {
    const v = validateHeirs([row({ key: "a", masked: "0920•••••133", share: "40" })], "percentage");
    expect(v.parties).toBeNull();
    expect(v.rowErrors.a?.nationalId).toMatch(/Nhập lại số định danh đầy đủ/);
  });

  it("dựng vai heir với share_pct, không gửi share_area_m2; trùng người thì báo", () => {
    const ok = validateHeirs([row({ key: "a", nationalId: "092012345133", share: "60", relation: "Vợ" })], "percentage");
    expect(ok.parties).toEqual([{ role: "heir", party_kind: "citizen", national_id: "092012345133", relation_to_subject: "Vợ", share_pct: 60 }]);
    const dup = validateHeirs(
      [row({ key: "a", nationalId: "092012345133", share: "50" }), row({ key: "b", nationalId: "092012345133", share: "50" })],
      "percentage",
    );
    expect(dup.rowErrors.b?.nationalId).toBe("Người nhận này đã có trong danh sách.");
  });

  it("tổng tính cả phần của người khai", () => {
    const t = heirTotal([row({ share: "70" })], 300_000, true, "percentage", 18_600);
    expect(t.ok).toBe(true);
  });
});

describe("ma trận tương thích và thủ tục", () => {
  it("ô không tương thích là không, ô tương thích chưa duyệt là chờ duyệt (không giống ô mở được)", () => {
    const ml = MOCK_COMPATIBILITY.find((c) => c.type_a === "mortgage" && c.type_b === "lease");
    const tt = MOCK_COMPATIBILITY.find((c) => c.type_a === "transfer" && c.type_b === "transfer");
    expect(compatCell(tt)).toBe("blocked");
    expect(compatCell(ml)).toBe("pending");
    expect(compatCell(ml && { ...ml, approved_at: "2027-01-05" })).toBe("allowed");
    expect(MOCK_COMPATIBILITY).toHaveLength(25);
  });

  it("bốn hình thức không phải chuyển nhượng còn 6 bước, chuyển nhượng 8 bước", () => {
    expect(appliedSteps(mockProcedure("mortgage"))).toHaveLength(6);
    expect(appliedSteps(mockProcedure("transfer"))).toHaveLength(8);
    expect(appliedSteps(mockProcedure("lease")).map((s) => s.n)).toEqual([1, 2, 3, 4, 5, 6]);
    expect(handlingAgencies(mockProcedure("inheritance"))[0]).toMatch(/Uỷ ban nhân dân cấp xã/);
  });

  it("route theo docs/07: chuyển nhượng, tặng cho sang C-09; ba hình thức có route riêng", () => {
    expect(submitHref("gift", "032-GL-2025")).toBe("/ho-so/tao?thua=032-GL-2025&hinh_thuc=gift");
    expect(submitHref("mortgage", "032-GL-2025")).toBe("/ho-so/tao/the-chap?thua=032-GL-2025");
    expect(submitHref("inheritance", "119-GL-2018")).toBe("/ho-so/tao/thua-ke?thua=119-GL-2018");
    expect(draftHref("lease", "abc")).toBe("/ho-so/tao/cho-thue?ho_so=abc");
  });

  it("thừa kế không áp dụng với thửa đang đứng tên người khai", () => {
    const a = typedAllowed("032-GL-2025");
    expect(a?.allowed?.find((r) => r.case_type === "inheritance")?.allowed).toBe(false);
    expect(typedAllowed("119-GL-2018")?.allowed?.find((r) => r.case_type === "inheritance")?.allowed).toBe(true);
  });
});

describe("thời hạn và phạm vi", () => {
  it("thời hạn thuê không vượt thời hạn sử dụng đất", () => {
    expect(leaseTermProblem("2027-02-01", "2032-01-31", "fixed_term", "2043-10-15")).toBeNull();
    expect(leaseTermProblem("2027-02-01", "2044-01-31", "fixed_term", "2043-10-15")).toMatch(/vượt thời hạn sử dụng đất/);
    expect(leaseTermProblem("2027-02-01", "2027-01-31", "indefinite", null)).toBe("Ngày kết thúc thuê phải sau ngày bắt đầu.");
    expect(monthsBetween("2027-02-01", "2032-01-31")).toBe(59);
  });

  it("thế chấp theo nghĩa vụ được bảo đảm thì bắt ghi chú", () => {
    expect(mortgageTermProblem("2027-02-01", "", true, "")).toMatch(/Ghi rõ/);
    expect(mortgageTermProblem("2027-02-01", "", true, "Đến khi trả hết nợ")).toBeNull();
    expect(mortgageTermProblem("2027-02-01", "2027-01-01", false, "")).toBe("Ngày kết thúc phải sau ngày bắt đầu.");
  });

  it("phần diện tích không vượt phần còn trống", () => {
    expect(validateScope({ isPartial: true, area: "1000,01", description: "Phía Bắc" }, 100_000).errors.area).toMatch(/vượt phần còn trống/);
    const ok = validateScope({ isPartial: true, area: "180", description: "Phía sau" }, 100_000);
    expect(ok.errors).toEqual({});
    expect(ok.fields).toEqual({ is_partial: true, partial_area_m2: 180, partial_description: "Phía sau" });
  });
});

describe("phí khi chưa có số tạm tính (T3.2-FEE-OTHER-TYPES)", () => {
  it("không khoản nào hiện số 0", () => {
    for (const p of Object.values(FEE_PLACEHOLDER)) {
      for (const l of p.lines) expect(l.value).not.toMatch(/\d/);
    }
    expect(FEE_PLACEHOLDER.mortgage.lines.find((l) => l.name === "Thuế thu nhập cá nhân")?.value).toBe("Không phát sinh");
  });
});
