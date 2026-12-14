import { describe, expect, it } from "vitest";
import { actorDisplay, isRawActorLabel } from "@/features/admin/common/actor";
import { toAdminUnit, unitLabel } from "@/features/admin/common/adminUnits";
import { latencyText, p95, statsByConnector, type ApiCall } from "@/features/admin/integrations/apiCalls";
import { mismatchSummary, resolveActionsFor, treasuryUnavailable, validateResolve } from "@/features/admin/finance/financeView";
import { documentLabel } from "@/features/citizen/case/CaseSections";
import {
  canPay,
  defaultSelection,
  dueText,
  isMine,
  isSelectable,
  otherPartyItems,
  otherPartyTitle,
  selectedTotal,
  type FeeItem,
} from "@/features/citizen/payment/paymentView";
import { deviationOrNull, knownReference } from "@/lib/referencePrice";

const fmt = (iso: string) => iso.slice(0, 10);

const ME = "6f0e0000-0000-4000-8000-0000000000a1";
const OTHER = "6f0e0000-0000-4000-8000-0000000000a2";

const ITEMS: FeeItem[] = [
  { id: "a", payer_role: "transferor", payer_party_id: ME, is_mine: true, status: "unpaid", amount_vnd: 57_000_000 },
  { id: "b", payer_role: "transferor", payer_party_id: ME, is_mine: true, status: "unpaid", amount_vnd: 350_000 },
  { id: "c", payer_role: "transferor", payer_party_id: ME, is_mine: true, status: "paid", amount_vnd: 500_000 },
  { id: "d", payer_role: "transferee", payer_party_id: OTHER, is_mine: false, status: "unpaid", amount_vnd: 14_250_000 },
  { id: "e", payer_role: "transferor", payer_party_id: ME, is_mine: true, status: "pending_settlement", amount_vnd: 1_000 },
];

describe("C-11 logic nộp nghĩa vụ tài chính", () => {
  it("khoản của tôi theo cờ is_mine của server, không so số định danh đã che", () => {
    expect(isMine(ITEMS[0] as FeeItem)).toBe(true);
    expect(isMine(ITEMS[3] as FeeItem)).toBe(false);
    // Khoản chưa gán bên cụ thể hoặc phản hồi thiếu cờ: không tự gán cho ai.
    expect(isMine({ id: "x", payer_party_id: null, is_mine: false, status: "unpaid" })).toBeNull();
    expect(isMine({ id: "y", payer_party_id: ME, status: "unpaid" })).toBeNull();
    expect(isSelectable({ id: "x", payer_party_id: null, is_mine: false, status: "unpaid" })).toBe(true);
  });

  it("chỉ chọn được khoản của mình còn chưa nộp; khoản đang chờ xác nhận không nộp lại", () => {
    expect(defaultSelection(ITEMS)).toEqual(["a", "b"]);
    expect(isSelectable(ITEMS[4] as FeeItem)).toBe(false);
    expect(isSelectable(ITEMS[3] as FeeItem)).toBe(false);
    expect(selectedTotal(ITEMS, ["a", "b"])).toBe(57_350_000);
  });

  it("khối bên kia đặt tên theo vai trò nộp của khoản bên kia", () => {
    const others = otherPartyItems(ITEMS);
    expect(others.map((i) => i.id)).toEqual(["d"]);
    expect(otherPartyTitle(others)).toBe("Tình trạng bên nhận");
    expect(otherPartyTitle([{ payer_role: "transferor", is_mine: false, payer_party_id: OTHER }])).toBe("Tình trạng bên chuyển nhượng");
  });

  it("chưa có thông báo thuế thì không nộp được", () => {
    expect(canPay({ tax_notice: null })).toBe(false);
    expect(canPay({ tax_notice: { tax_notice_no: "x", determined_at: "2026-12-06T00:00:00+07:00", determined_by: "tax_office" } })).toBe(true);
  });

  it("hạn nộp: còn ngày, hôm nay, quá hạn", () => {
    const now = new Date("2026-12-08T10:00:00+07:00");
    expect(dueText("2026-12-18T23:59:59+07:00", now, fmt)?.title).toMatch(/còn 11 ngày/);
    expect(dueText("2026-12-01T23:59:59+07:00", now, fmt)?.overdue).toBe(true);
    expect(dueText(null, now, fmt)).toBeNull();
  });
});

describe("A-07 logic đối soát", () => {
  it("lệch số tiền chỉ được ghi nhận, không gán thủ công", () => {
    expect(resolveActionsFor("amount_mismatch")).toEqual(["no_action"]);
    expect(resolveActionsFor("unmatched_reference")).toContain("manual_assign");
    expect(resolveActionsFor("matched")).toEqual([]);
  });

  it("kiểm ghi chú tối thiểu 10 ký tự và mã hồ sơ khi gán thủ công", () => {
    expect(validateResolve({ action: "manual_assign", caseCode: "", note: "ngắn" })).toHaveLength(2);
    expect(validateResolve({ action: "no_action", caseCode: "", note: "Đã chuyển cơ quan thuế xử lý" })).toEqual([]);
  });

  it("tóm tắt các dòng lệch theo loại", () => {
    const s = mismatchSummary([{ status: "unmatched_reference" }, { status: "unmatched_reference" }, { status: "amount_mismatch" }, { status: "matched" }]);
    expect(s).toBe("2 trường hợp người nộp ghi sai nội dung chuyển khoản nên không khớp được mã hồ sơ · 1 trường hợp số tiền lệch giữa sàn và Kho bạc");
  });

  it("đầu nối Kho bạc down hoặc chưa kết nối thì khoá nút chạy đối soát", () => {
    expect(treasuryUnavailable("down")).toBe(true);
    expect(treasuryUnavailable("not_connected")).toBe(true);
    expect(treasuryUnavailable("degraded")).toBe(false);
  });
});

describe("A-14 logic nhật ký gọi kết nối", () => {
  const calls: ApiCall[] = [
    { id: "1", endpoint_code: "ilis", http_status: 200, latency_ms: 100, occurred_at: "2026-12-08T15:00:00+07:00" },
    { id: "2", endpoint_code: "ilis", http_status: 409, latency_ms: 300, occurred_at: "2026-12-08T14:00:00+07:00" },
    { id: "3", endpoint_code: "court", http_status: 403, latency_ms: 0, occurred_at: "2026-12-07T23:30:00+07:00" },
  ];

  it("403 hiện dấu gạch ở độ trễ, không 0 ms", () => {
    expect(latencyText(calls[2] as ApiCall, String)).toBe("—");
    expect(latencyText(calls[0] as ApiCall, String)).toBe("100 ms");
  });

  it("đầu nối chỉ trả 403 có tỷ lệ thành công 0 và p95 không xác định", () => {
    const [ilis, court] = statsByConnector(calls, ["ilis", "court"]);
    expect(ilis?.successPct).toBe(50);
    expect(court).toEqual({ code: "court", calls: 1, successPct: 0, p95: null });
    expect(p95([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 100])).toBe(19);
  });

  // Lọc trên trang và đọc phòng thủ phản hồi kết xuất đã thay bằng lọc ở máy chủ và lược đồ IntegrationCallExport (T3.3b,
  // kiểm ở tests/unit/t33b-logic.test.ts).
});

describe("G của V2 lần 5", () => {
  it("G-ACTOR-LABEL: không hiện officer:<uuid>, thay bằng vai trò hoặc loại người thực hiện", () => {
    const raw = "officer:00000000-0000-4000-8000-0000000b0001";
    expect(isRawActorLabel(raw)).toBe(true);
    expect(actorDisplay({ actor_label: raw, actor_kind: "officer", actor_role_code: "verification_officer" })).toBe("Cán bộ xác thực");
    expect(actorDisplay({ actor_label: raw, actor_kind: "officer" })).toBe("Cán bộ");
    expect(actorDisplay({ actor_label: "Nguyễn Văn B", actor_kind: "officer" })).toBe("Nguyễn Văn B");
    expect(actorDisplay({ actor_kind: "system" })).toBe("Hệ thống");
  });

  it("G-REFPRICE: chưa có giá tham chiếu thì không có tỉ lệ lệch", () => {
    expect(knownReference(null, 0, undefined)).toBeNull();
    expect(knownReference(null, 1_000_000_000)).toBe(1_000_000_000);
    expect(deviationOrNull(null, 0)).toBeNull();
    expect(deviationOrNull(1_000_000_000, 0)).toBe(0);
    expect(deviationOrNull(1_000_000_000, null)).toBeNull();
  });

  it("G-ADMIN-UNITS: tên phường, xã tra danh mục quản trị khi bản ghi chỉ có mã", () => {
    const units = [toAdminUnit({ code: "GL00001", name: "Phường Giả Lập Một (giả lập)", level: "ward", status: "active", valid_from: "2025-07-01", version: 1 })];
    expect(unitLabel({ code: "GL00001", name: null }, units)).toBe("Phường Giả Lập Một (giả lập)");
    expect(unitLabel({ code: "GL00002", name: null }, units)).toBe("GL00002");
    expect(unitLabel({ code: "X", name: "Có tên" }, units)).toBe("Có tên");
    expect(unitLabel(null, units)).toBe("—");
  });

  it("G-DOC-LABEL: tên tiếng Việt từ danh mục thay mã loại giấy tờ thô", () => {
    const catalog = [{ code: "cadastral_extract", name: "Trích lục bản đồ địa chính", applies_to_case_types: [], allowed_mime_types: [] }];
    expect(documentLabel({ code: "cadastral_extract", name: null }, catalog as never)).toBe("Trích lục bản đồ địa chính");
    expect(documentLabel({ code: "la_chua_co", name: null }, catalog as never)).toBe("Giấy tờ khác");
    expect(documentLabel({ code: "x", name: "Có tên" }, catalog as never)).toBe("Có tên");
  });
});
