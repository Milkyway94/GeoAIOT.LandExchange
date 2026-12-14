import { describe, expect, it } from "vitest";
import { heirRowsFromParties, heirTotal, inheritanceParties, reviewFlags, validateHeirs, type HeirRow } from "@/features/citizen/submit-types/heirs";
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
  const row = (over: Partial<HeirRow>): HeirRow => ({
    key: "k",
    id: null,
    isMe: false,
    nationalId: "",
    masked: null,
    fullName: null,
    relation: "",
    share: "",
    residesAbroad: false,
    isMinor: null,
    ...over,
  });

  it("dòng đã lưu gửi lại bằng id, không gửi lại số định danh (QT-C9f)", () => {
    const v = validateHeirs([row({ key: "a", id: "p-1", masked: "0920•••••133", share: "40", residesAbroad: true })], "percentage");
    expect(v.rowErrors).toEqual({});
    expect(v.parties).toEqual([{ id: "p-1", role: "heir", party_kind: "citizen", relation_to_subject: null, resides_abroad: true, share_pct: 40 }]);
  });

  it("dòng mới bắt buộc số định danh; dựng vai heir với share_pct; trùng người thì báo", () => {
    const missing = validateHeirs([row({ key: "a", share: "40" })], "percentage");
    expect(missing.rowErrors.a?.nationalId).toBe("Số định danh cá nhân gồm 12 chữ số.");
    const ok = validateHeirs([row({ key: "a", nationalId: "092012345133", share: "60", relation: "Vợ" })], "percentage");
    expect(ok.parties).toEqual([{ national_id: "092012345133", role: "heir", party_kind: "citizen", relation_to_subject: "Vợ", resides_abroad: false, share_pct: 60 }]);
    const dup = validateHeirs(
      [row({ key: "a", nationalId: "092012345133", share: "50" }), row({ key: "b", nationalId: "092012345133", share: "50" })],
      "percentage",
    );
    expect(dup.rowErrors.b?.nationalId).toBe("Người nhận này đã có trong danh sách.");
  });

  it("dòng của người khai nhận bằng is_me, lên đầu và tính vào tổng", () => {
    const rows = heirRowsFromParties(
      [
        { id: "x", role: "heir", party_kind: "citizen", full_name: "B", share_pct: 70, is_me: false },
        { id: "me", role: "heir", party_kind: "citizen", full_name: "A", share_pct: 30, is_me: true, is_minor: null },
        { id: "d", role: "decedent", party_kind: "citizen", full_name: "C" },
      ],
      "percentage",
    );
    expect(rows.map((r) => [r.id, r.isMe])).toEqual([
      ["me", true],
      ["x", false],
    ]);
    expect(heirTotal(rows, "percentage", 18_600).ok).toBe(true);
  });

  it("không gửi dòng decedent (chỉ đọc, QT-C2a); giữ bên khác bằng id khi gửi danh sách người nhận", () => {
    const saved = [
      { id: "d", role: "decedent" as const, party_kind: "citizen" as const },
      { id: "co", role: "co_owner" as const, party_kind: "citizen" as const },
      { id: "me", role: "heir" as const, party_kind: "citizen" as const },
    ];
    expect(inheritanceParties(saved, [{ id: "me", role: "heir", party_kind: "citizen", share_pct: 100 }])).toEqual([
      { id: "co", role: "co_owner", party_kind: "citizen" },
      { id: "me", role: "heir", party_kind: "citizen", share_pct: 100 },
    ]);
  });

  it("dòng heir đã lưu chỉ gửi các trường sửa được (QT-C9f), không gửi số định danh, họ tên", () => {
    const v = validateHeirs([row({ id: "me", isMe: true, fullName: "A", masked: "0920****01", share: "100", relation: " Con ", residesAbroad: true })], "percentage");
    expect(v.parties).toEqual([{ id: "me", role: "heir", party_kind: "citizen", relation_to_subject: "Con", resides_abroad: true, share_pct: 100 }]);
  });

  it("người nhận chưa đủ 18 tuổi hoặc ở nước ngoài thì cần xét riêng, không chặn", () => {
    const flags = reviewFlags([row({ fullName: "Khoa", isMinor: true }), row({ residesAbroad: true }), row({ fullName: "An" })]);
    expect(flags).toEqual([
      { name: "Khoa", minor: true, abroad: false },
      { name: "Người nhận 2", minor: false, abroad: true },
    ]);
  });
});

describe("ma trận tương thích và thủ tục", () => {
  it("ba trạng thái ô theo docs/01 mục 3.4 (T3.C4): được khi tương thích, chờ duyệt chỉ hai cặp suy ra, còn lại không", () => {
    const at = (a: string, b: string) => MOCK_COMPATIBILITY.find((c) => c.type_a === a && c.type_b === b);
    expect(compatCell(at("transfer", "transfer"))).toBe("blocked");
    // Ba ô "Được" của artboard dù approved_at rỗng.
    expect(compatCell(at("mortgage", "lease"))).toBe("allowed");
    expect(compatCell(at("lease", "mortgage"))).toBe("allowed");
    expect(compatCell(at("lease", "lease"))).toBe("allowed");
    // Hai cặp tài liệu suy ra: chờ duyệt khi approved_at rỗng.
    expect(compatCell(at("transfer", "lease"))).toBe("pending");
    expect(compatCell(at("lease", "transfer"))).toBe("pending");
    expect(compatCell(at("mortgage", "mortgage"))).toBe("pending");
    // Đã duyệt thì theo is_compatible.
    const mm = at("mortgage", "mortgage");
    expect(compatCell(mm && { ...mm, approved_at: "2027-01-05" })).toBe("blocked");
    expect(compatCell(undefined)).toBe("blocked");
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
