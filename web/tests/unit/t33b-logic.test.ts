import { describe, expect, it } from "vitest";
import { ApiError } from "@/api/errors";
import {
  registrationActionOf,
  registrationBlocker,
  completeRegistrationBody,
  completeRegistrationError,
  issuesNewCertificate,
  registrationErrorText,
  selectableCertificates,
} from "@/features/admin/cases/registration";
import { transactionValueLine } from "@/features/admin/verify/approveValue";
import { exportCreatedText, exportDraftError } from "@/features/admin/exports/exportRequest";
import {
  EMPTY_ESCROW_FILTERS,
  countOf,
  defaultRevenuePeriod,
  disputeActionOf,
  disputeCloseBody,
  disputeCloseErrors,
  disputeOpenError,
  escrowFilterError,
  escrowQuery,
  periodError,
  runResultText,
  type DisputeCloseDraft,
} from "@/features/admin/finance/financeView";
import {
  EMPTY_FILTERS,
  apiCallFilterError,
  callsToCsv,
  needsExportApproval,
  toCallFilter,
  totals24h,
} from "@/features/admin/integrations/apiCalls";
import { sha256Hex } from "@/lib/sha256";

describe("A-07 lọc tiền cọc và kỳ thu ngân sách (QT-F24)", () => {
  it("gửi đúng tên tham số, mã hồ sơ viết hoa, bỏ tham số rỗng", () => {
    expect(escrowQuery({ status: "disputed", caseCode: " gl-hs-2026 ", from: "2026-11-01", to: "2026-11-30" })).toEqual({
      status: ["disputed"],
      case_code: "GL-HS-2026",
      deposited_from: "2026-11-01",
      deposited_to: "2026-11-30",
    });
    expect(escrowQuery(EMPTY_ESCROW_FILTERS)).toEqual({});
    expect(escrowQuery({ ...EMPTY_ESCROW_FILTERS, status: "holding" }, ["refunded"])).toEqual({ status: ["refunded"] });
  });

  it("ngày đến trước ngày từ, mã quá 32 ký tự thì báo lỗi", () => {
    expect(escrowFilterError({ ...EMPTY_ESCROW_FILTERS, from: "2026-12-10", to: "2026-12-01" })).toMatch(/sau hoặc bằng/);
    expect(escrowFilterError({ ...EMPTY_ESCROW_FILTERS, caseCode: "X".repeat(33) })).toMatch(/32/);
    expect(escrowFilterError(EMPTY_ESCROW_FILTERS)).toBeNull();
  });

  it("kỳ mặc định từ đầu tháng đến hôm nay theo giờ Việt Nam", () => {
    // 2026-11-30T18:00Z là 01/12/2026 01:00 giờ Việt Nam.
    expect(defaultRevenuePeriod(new Date("2026-11-30T18:00:00Z"))).toEqual({ from: "2026-12-01", to: "2026-12-01" });
    expect(periodError({ from: "2026-12-10", to: "2026-12-01" })).not.toBeNull();
  });

  it("số khoản theo trạng thái không có thì null, không 0", () => {
    expect(countOf(undefined, "holding")).toBeNull();
    const s = {
      escrow_by_status: { holding: { count: 2, total_vnd: 1 } },
      holding_total_vnd: 1,
      revenue_period: { from: "2026-12-01", to: "2026-12-14", collected_vnd: 0 },
      pending_reconciliation_count: 0,
      mismatch_count: 0,
      last_reconciled_at: null,
      treasury_account_masked: null,
    };
    expect(countOf(s, "holding")).toBe(2);
    expect(countOf(s, "overdue")).toBeNull();
  });

  it("câu kết quả chạy đối soát theo ReconciliationRunResult (QT-F20)", () => {
    const text = runResultText({
      statement_from: "2026-12-05",
      statement_to: "2026-12-08",
      line_count: 12,
      already_reconciled_count: 3,
      matched_count: 6,
      mismatch_count: 2,
      missing_in_treasury_count: 1,
    });
    expect(text).toBe(
      "Đã đối soát sao kê 05/12/2026–08/12/2026: 12 dòng sao kê, 6 khớp, 2 lệch, 1 Kho bạc chưa ghi nhận; 3 dòng đã đối soát trước đó, bỏ qua.",
    );
  });
});

describe("A-07 ghi nhận tranh chấp tiền cọc (QT-F16, QT-F17)", () => {
  it("mở ở holding, overdue; đóng ở disputed; không có thao tác ở trạng thái khác", () => {
    expect(disputeActionOf("holding")).toBe("open");
    expect(disputeActionOf("overdue")).toBe("open");
    expect(disputeActionOf("disputed")).toBe("close");
    expect(disputeActionOf("released")).toBeNull();
    expect(disputeActionOf("refunded")).toBeNull();
  });

  it("nội dung mở tranh chấp bắt buộc, tối đa 2000 ký tự", () => {
    expect(disputeOpenError("   ")).not.toBeNull();
    expect(disputeOpenError("x".repeat(2001))).not.toBeNull();
    expect(disputeOpenError("Hai bên không thống nhất về thời điểm ký")).toBeNull();
  });

  it("đóng tranh chấp cần đủ loại căn cứ, số, ngày không sau hôm nay, tóm tắt và SHA-256", () => {
    const empty: DisputeCloseDraft = { kind: "", basis: "", documentNo: "", documentDate: "", sha256: "" };
    expect(disputeCloseErrors(empty, "2026-12-14")).toHaveLength(5);
    const ok: DisputeCloseDraft = { kind: "court_judgment", basis: " Bản án sơ thẩm ", documentNo: " 12/2026/DS-ST ", documentDate: "2026-12-01", sha256: "a".repeat(64) };
    expect(disputeCloseErrors(ok, "2026-12-14")).toEqual([]);
    expect(disputeCloseErrors({ ...ok, documentDate: "2026-12-15" }, "2026-12-14")).toEqual(["Ngày văn bản không được sau hôm nay."]);
    expect(disputeCloseBody(ok)).toEqual({
      resolution_kind: "court_judgment",
      resolution_basis: "Bản án sơ thẩm",
      document_no: "12/2026/DS-ST",
      document_date: "2026-12-01",
      document_sha256: "a".repeat(64),
    });
  });

  it("SHA-256 tính tại trình duyệt, hệ 16 chữ thường", async () => {
    expect(await sha256Hex(new Blob(["abc"]))).toBe("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad");
  });
});

describe("Kết xuất qua /admin/exports", () => {
  it("mục đích tối thiểu 10 ký tự; câu kết quả theo trạng thái", () => {
    expect(exportDraftError({ format: "xlsx", purpose: "ngắn" })).not.toBeNull();
    expect(exportDraftError({ format: "csv", purpose: "Đối chiếu cuối tháng với Kho bạc" })).toBeNull();
    expect(exportCreatedText({ status: "pending_approval", export_code: "KX-1" })).toMatch(/chờ lãnh đạo phê duyệt.*KX-1/);
    expect(exportCreatedText({ status: "approved", export_code: "KX-2" })).toMatch(/Đã tạo yêu cầu/);
  });
});

describe("A-03 bước 7 (QT-F14, QT-F15)", () => {
  it("chỉ hiện nút ở contract_signing và registering", () => {
    expect(registrationActionOf("contract_signing")).toBe("start");
    expect(registrationActionOf("registering")).toBe("complete");
    for (const s of ["verifying", "published", "deposit_held", "completed", "suspended", "rejected", "returned"] as const) {
      expect(registrationActionOf(s)).toBeNull();
    }
  });

  it("địa chỉ cũ chưa xác nhận chặn bước 7; hoàn tất cần mọi khoản đã nộp, miễn hoặc huỷ", () => {
    expect(registrationBlocker("start", { addressNeedsUnit: true, fees: [] })).toMatch(/đơn vị hành chính/);
    expect(registrationBlocker("start", { addressNeedsUnit: false, fees: [{ status: "unpaid" }] })).toBeNull();
    expect(registrationBlocker("complete", { addressNeedsUnit: false, fees: [{ status: "unpaid" }, { status: "paid" }] })).toMatch(/Còn 1 khoản/);
    expect(registrationBlocker("complete", { addressNeedsUnit: false, fees: [{ status: "paid" }, { status: "waived" }, { status: "cancelled" }] })).toBeNull();
  });

  it("Giấy chứng nhận mới bắt buộc với chuyển nhượng, tặng cho, thừa kế; số đăng ký bắt buộc với thế chấp (QT-F15, T3.C2)", () => {
    expect(issuesNewCertificate("transfer")).toBe(true);
    expect(issuesNewCertificate("lease")).toBe(false);
    expect(completeRegistrationError("gift", { certId: "", registrationNo: "" })).toMatch(/Chọn Giấy chứng nhận mới/);
    expect(completeRegistrationError("lease", { certId: "", registrationNo: "" })).toBeNull();
    expect(completeRegistrationError("mortgage", { certId: "", registrationNo: " " })).toMatch(/số đăng ký thế chấp/);
    expect(completeRegistrationError("mortgage", { certId: "", registrationNo: "x".repeat(101) })).toMatch(/tối đa 100/);
    const id = "7c1a0000-0000-4000-8000-000000000999";
    expect(completeRegistrationBody("inheritance", { certId: id, registrationNo: "", note: "" })).toEqual({ new_certificate_id: id });
    expect(completeRegistrationBody("lease", { certId: id, registrationNo: "", note: " Đã đăng ký " })).toEqual({ note: "Đã đăng ký" });
    expect(completeRegistrationBody("mortgage", { certId: "", registrationNo: " DK-01/2026 ", note: "" })).toEqual({ registration_no: "DK-01/2026" });
  });

  it("chỉ chọn được Giấy chứng nhận đã cấp; lỗi new_certificate_id nêu rõ lý do (QT-F15a)", () => {
    expect(selectableCertificates([{ id: "a", status: "issued" }, { id: "b", status: "replaced" }, { status: "issued" }]).map((c) => c.id)).toEqual(["a"]);
    const e = new ApiError(422, "x", "CASE_INVALID_TRANSITION", undefined, [{ field: "new_certificate_id", issue: "same_as_current" }]);
    expect(registrationErrorText(e)).toMatch(/đang có lúc lập hồ sơ/);
  });

  it("căn cứ giá trị so ngưỡng duyệt hai cấp theo hình thức (QT-AC14)", () => {
    expect(transactionValueLine({ transaction_value_vnd: 1_500_000_000, transaction_value_basis: "secured_amount", threshold_vnd: 5_000_000_000 })).toBe(
      "Giá trị giao dịch so ngưỡng: 1.500.000.000 đ (căn cứ số tiền nghĩa vụ được bảo đảm). Ngưỡng duyệt hai cấp: 5.000.000.000 đ.",
    );
    expect(transactionValueLine({ transaction_value_vnd: null, transaction_value_basis: "none" })).toMatch(/không coi là vượt ngưỡng/);
    expect(transactionValueLine({})).toBeNull();
  });
});

describe("A-14 lọc ở máy chủ và kết xuất (QT-IL7, QT-IL8)", () => {
  it("bộ lọc thành tham số IntegrationCallFilter, ngày theo giờ Việt Nam", () => {
    expect(
      toCallFilter({ endpoint: "tax", status: "timeout", from: "2026-12-01", to: "2026-12-08", caseCode: " ct-nk-025-148 ", minLatency: "1000" }),
    ).toEqual({
      endpoint_code: "tax",
      result_code: "timeout",
      occurred_from: "2026-12-01T00:00:00+07:00",
      occurred_to: "2026-12-08T23:59:59+07:00",
      min_latency_ms: 1000,
      case_code: "CT-NK-025-148",
    });
    expect(toCallFilter(EMPTY_FILTERS)).toEqual({});
  });

  it("mã hồ sơ sai mẫu, độ trễ âm hoặc không nguyên thì báo lỗi", () => {
    expect(apiCallFilterError({ ...EMPTY_FILTERS, caseCode: "GD-2026-1247" })).toMatch(/XX-XX-000-0000/);
    expect(apiCallFilterError({ ...EMPTY_FILTERS, minLatency: "-5" })).not.toBeNull();
    expect(apiCallFilterError({ ...EMPTY_FILTERS, minLatency: "1.5" })).not.toBeNull();
    expect(apiCallFilterError({ ...EMPTY_FILTERS, caseCode: "CT-NK-025-1480" })).toBeNull();
  });

  it("tổng 24 giờ từ đầu nối: cộng lượt gọi, lượt bị từ chối; p95 lấy mức cao nhất", () => {
    const t = totals24h([
      { code: "ilis", calls_24h: 10, p95_latency_ms_24h: 540, rejected_24h: 1 },
      { code: "tax", calls_24h: 5, p95_latency_ms_24h: 4180, rejected_24h: 2 },
      { code: "court", calls_24h: 3, p95_latency_ms_24h: null, rejected_24h: 3 },
    ]);
    expect(t).toEqual({ calls: 18, rejected: 6, worstP95: { code: "tax", ms: 4180 } });
    expect(totals24h([{ code: "x" }])).toEqual({ calls: null, rejected: null, worstP95: null });
  });

  it("422 EXPORT_APPROVAL_REQUIRED chuyển sang luồng phê duyệt; CSV chặn công thức bảng tính", () => {
    expect(needsExportApproval({ code: "EXPORT_APPROVAL_REQUIRED" })).toBe(true);
    expect(needsExportApproval({ code: "VALIDATION_FAILED" })).toBe(false);
    const csv = callsToCsv([{ occurred_at: "2026-12-08T15:00:00+07:00", endpoint_code: "tax", operation: "=SUM(A1)", case_code: null, http_status: 504, result_code: "timeout", latency_ms: 30000, retry_count: 2, trace_id: "t,1" }]);
    const [head, row] = csv.split("\r\n");
    expect(head).toBe("occurred_at,endpoint_code,operation,direction,case_code,http_status,result_code,latency_ms,retry_count,trace_id");
    expect(row).toBe(`2026-12-08T15:00:00+07:00,tax,'=SUM(A1),,,504,timeout,30000,2,"t,1"`);
  });
});
