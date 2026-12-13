import { describe, expect, it } from "vitest";
import { ANCHOR_PENDING_TEXT, anchorDisplay, checkLedger, type LedgerStatus } from "@/features/admin/common/anchor";
import {
  approveGate,
  article55Score,
  buildApproveBody,
  buildRejectBody,
  orderedConditions,
  parseRejectReasons,
  rejectError,
  supplementError,
  type VerificationDetail,
} from "@/features/admin/common/decisions";
import { buildAuthorizeUrl, parseCallback, pkceChallenge, safeAdminReturn } from "@/features/admin/auth/oidc";
import { restrictionDraftErrors, type RestrictionDraft } from "@/features/admin/restrictions/RestrictionDialogs";
import { readFilters, stepCounts, toApiQuery } from "@/features/admin/cases/casesFilters";
import { slaLabel } from "@/features/admin/cases/queries";
import { dayRange } from "@/features/admin/audit/AuditLogPage";
import { matrixCell } from "@/features/admin/users/UsersPage";
import { findAdminScreen } from "@/layout/routes";
import { MOCK_LEDGER, MOCK_REJECT_REASONS, ROLE_PERMISSIONS, mockVerification } from "@/mocks/fixtures-admin";

const SIG = { signature_id: "s", certificate_serial: "c", signed_at: "2026-12-13T00:00:00+07:00" };
const pass = (code: "has_certificate" | "no_dispute" | "no_seizure" | "within_term") => ({ condition_code: code, result: "pass" as const, data_source: "ilis" as const });

function verification(over: Partial<VerificationDetail> = {}): VerificationDetail {
  return {
    conditions: [pass("has_certificate"), pass("no_dispute"), pass("no_seizure"), pass("within_term")],
    supplementary_checks: [{ check_code: "no_right_restriction", result: "pass", data_source: "ilis" }],
    active_restrictions: [],
    ...over,
  };
}

describe("từ chối theo mẫu (ràng buộc 7)", () => {
  const reasons = parseRejectReasons(MOCK_REJECT_REASONS);

  it("chỉ nhận mẫu có mã, tên và căn cứ pháp lý, bỏ mẫu ngừng dùng, xếp theo sort_order", () => {
    const base = { is_appealable: true, appeal_days: 30, is_active: true };
    const parsed = parseRejectReasons([
      { ...base, code: "z", name: "Z", legal_basis: "Khoản 2 Điều 55", sort_order: 20 },
      { ...base, code: "a", name: "A", legal_basis: "Khoản 1 Điều 55", sort_order: 10 },
      { ...base, code: "b", name: "B", legal_basis: "" },
      { ...base, code: "c", name: "C", legal_basis: "X", is_active: false },
    ]);
    expect(parsed.map((r) => r.code)).toEqual(["a", "z"]);
  });

  it("thân yêu cầu chỉ có mã lý do và chữ ký, không có lý do tự do", () => {
    const body = buildRejectBody({ reasonCode: "under_dispute" }, reasons, SIG);
    expect(Object.keys(body).sort()).toEqual(["reject_reason_code", "signature"]);
    expect(body).not.toHaveProperty("reason_text");
  });

  it("không cho từ chối khi chưa chọn mẫu hoặc mã lạ", () => {
    expect(rejectError({ reasonCode: "" }, reasons)).toMatch(/lý do theo mẫu/);
    expect(() => buildRejectBody({ reasonCode: "tu-nhap" }, reasons, SIG)).toThrow();
  });

  it("kiểm bổ sung thứ năm có căn cứ riêng, không gắn khoản Điều 55", () => {
    const r = reasons.find((x) => x.code === "restricted_by_planning");
    expect(r?.relatedCondition).toBeNull();
    expect(r?.legalBasis).not.toMatch(/Điều 55 Luật Kinh doanh/);
  });
});

describe("Điều 55: bốn khoản và kiểm bổ sung tách riêng", () => {
  it("luôn đủ bốn dòng theo thứ tự khoản 1..4", () => {
    const rows = orderedConditions([pass("within_term"), pass("has_certificate")]);
    expect(rows.map((r) => r.code)).toEqual(["has_certificate", "no_dispute", "no_seizure", "within_term"]);
    expect(rows.map((r) => r.check === null)).toEqual([false, true, true, false]);
  });

  it("số đạt tính trên 4, không cộng kiểm bổ sung, manual_check không tính đạt", () => {
    const v = mockVerification("7c1a0000-0000-4000-8000-000000000001");
    expect(article55Score(v.conditions)).toEqual({ passed: 3, total: 4 });
    expect(article55Score(verification().conditions)).toEqual({ passed: 4, total: 4 });
  });

  it("còn manual_check thì không duyệt được (BR-013)", () => {
    const g = approveGate(mockVerification("7c1a0000-0000-4000-8000-000000000001"), false);
    expect(g.allowed).toBe(false);
    if (!g.allowed) expect(g.reason).toMatch(/thủ công/);
  });

  it("đang bị ngăn chặn thì không duyệt được (BR-030)", () => {
    const g = approveGate(
      verification({
        active_restrictions: [
          { id: "r", document_no: "x", restriction_type: "seizure", issuing_authority: "y", effective_from: "2026-01-01", status: "active", impact: "block_all", source: "enforcement_agency" },
        ],
      }),
      false,
    );
    expect(g.allowed).toBe(false);
  });

  it("kiểm bổ sung chưa đạt cũng chặn duyệt; đủ thì cho duyệt; vượt ngưỡng đổi nhãn", () => {
    expect(approveGate(verification({ supplementary_checks: [{ check_code: "no_right_restriction", result: "pending" }] }), false).allowed).toBe(false);
    expect(approveGate(verification(), false)).toEqual({ allowed: true, label: "Duyệt hồ sơ" });
    expect(approveGate(verification(), true).label).toBe("Trình lãnh đạo duyệt");
  });

  it("thân duyệt có đúng bốn kết quả và mảng kiểm bổ sung riêng", () => {
    const body = buildApproveBody(verification(), SIG, "");
    expect(body.verification_results).toHaveLength(4);
    expect(body.verification_results.map((r) => r.condition_code)).not.toContain("no_right_restriction");
    expect(body.supplementary_check_results.map((r) => r.check_code)).toEqual(["no_right_restriction"]);
    expect(body).not.toHaveProperty("note");
  });

  it("yêu cầu bổ sung cần loại giấy tờ và nội dung tối thiểu 10 ký tự", () => {
    expect(supplementError([], "đủ dài rồi đấy")).toMatch(/giấy tờ/);
    expect(supplementError(["a"], "ngắn")).toMatch(/10/);
    expect(supplementError(["a"], "Bổ sung xác nhận")).toBeNull();
  });
});

describe("hiển thị ghi mốc (QT-L5)", () => {
  it("chờ ghi mốc thì không có mã, kể cả khi có tx_hash nhưng chưa xác nhận", () => {
    const v = anchorDisplay({ id: "a", network: "besu", status: "submitted", tx_hash: "0xabc" });
    expect(v.kind).toBe("pending");
    expect(v.text).toBe(ANCHOR_PENDING_TEXT);
    expect(JSON.stringify(v)).not.toContain("0xabc");
  });

  it("đã xác nhận nhưng thiếu mã vẫn là đang chờ, không sinh mã giả", () => {
    expect(anchorDisplay({ id: "a", network: "besu", status: "confirmed", tx_hash: null }).kind).toBe("pending");
    expect(anchorDisplay({ id: "a", network: "local_hash_chain", status: "confirmed", merkle_root: null }).kind).toBe("pending");
  });

  it("đã xác nhận và có mã thật thì hiện mã; chuỗi băm nội bộ không có số khối", () => {
    const besu = anchorDisplay({ id: "a", network: "besu", status: "confirmed", tx_hash: "0xabc", block_number: 7 });
    expect(besu.kind === "confirmed" && besu.code).toBe("0xabc");
    const local = anchorDisplay({ id: "a", network: "local_hash_chain", status: "confirmed", merkle_root: "ff", block_number: 9 });
    expect(local.kind === "confirmed" && local.blockNumber).toBeNull();
  });

  it("lỗi ghi thì vẫn đang chờ và báo đang thử lại", () => {
    const v = anchorDisplay({ id: "a", network: "besu", status: "failed" });
    expect(v.kind === "pending" && v.retrying).toBe(true);
  });

  it("không có mốc thì nói chưa phát sinh", () => {
    expect(anchorDisplay(undefined).kind).toBe("none");
  });

  it("trạng thái sổ cái: đúng một lớp chính, hai lớp chính là lỗi", () => {
    expect(checkLedger(MOCK_LEDGER).ok).toBe(true);
    const two: LedgerStatus = { ...MOCK_LEDGER, layers: MOCK_LEDGER.layers.map((l) => ({ ...l, role: "primary" as const })) };
    expect(checkLedger(two).ok).toBe(false);
    expect(checkLedger({ ...MOCK_LEDGER, layers: MOCK_LEDGER.layers.slice(0, 2) }).ok).toBe(false);
  });
});

describe("đăng nhập cán bộ OIDC PKCE", () => {
  it("challenge S256 là SHA-256 mã base64url không đệm", async () => {
    // SHA-256("abc") = ba7816bf…15ad (FIPS 180-2), mã base64url không dấu "=".
    expect(await pkceChallenge("abc")).toBe("ungWv48Bz-pBQUDeXa4iI7ADYaOWF3qctBD_YfIAFa0");
  });

  it("URL authorize có client, PKCE S256 và state", () => {
    const url = new URL(
      buildAuthorizeUrl({ issuer: "https://kc.example/realms/officers", clientId: "officer-portal", redirectUri: "https://a.example/admin" }, "st", "ch"),
    );
    expect(url.pathname).toBe("/realms/officers/protocol/openid-connect/auth");
    expect(url.searchParams.get("client_id")).toBe("officer-portal");
    expect(url.searchParams.get("code_challenge_method")).toBe("S256");
    expect(url.searchParams.get("state")).toBe("st");
  });

  it("đọc callback và chỉ quay về đường dẫn /admin nội bộ", () => {
    expect(parseCallback("?code=c&state=s")).toEqual({ kind: "code", code: "c", state: "s" });
    expect(parseCallback("?error=access_denied")).toMatchObject({ error: "access_denied" });
    expect(parseCallback("?q=1")).toBeNull();
    expect(safeAdminReturn("/admin/ho-so")).toBe("/admin/ho-so");
    expect(safeAdminReturn("//evil.example/admin")).toBe("/admin");
    expect(safeAdminReturn("https://evil.example")).toBe("/admin");
  });
});

describe("bộ lọc, phân quyền, ngăn chặn", () => {
  it("tab trên URL ánh xạ đúng tham số API", () => {
    const f = readFilters(new URLSearchParams("nhom=unassigned&buoc=3&trang=2"));
    expect(toApiQuery(f)).toMatchObject({ officer_id: "unassigned", step_no: [3], page: 2 });
    expect(toApiQuery(readFilters(new URLSearchParams("nhom=sla")))).toMatchObject({ sla_breached: true });
    expect(readFilters(new URLSearchParams("buoc=9")).step).toBeNull();
  });

  it("đếm theo bước từ facets; chưa có facets thì không đoán số", () => {
    expect(stepCounts({ submitted: 1, received: 2, verifying: 3, suspended: 4 }).slice(0, 3)).toEqual([0, 3, 3]);
    expect(stepCounts(undefined).every((x) => x === null)).toBe(true);
  });

  it("SLA: hồ sơ chờ bổ sung dừng đếm", () => {
    expect(slaLabel({ state: "awaiting_supplement", sla_breached: true }, new Date()).text).toBe("Đã dừng đếm");
    expect(slaLabel({ state: "verifying", sla_breached: true, sla_breach_days: 3 }, new Date()).text).toBe("Quá 3 ngày");
  });

  it("quản trị hệ thống không có quyền nào về hồ sơ nghiệp vụ (ràng buộc 9)", () => {
    expect(ROLE_PERMISSIONS.system_admin.some((p) => p.startsWith("case."))).toBe(false);
  });

  it("màn con nhận vai trò của màn cha; đường dẫn lạ không khớp", () => {
    expect(findAdminScreen("/admin/ho-so/GL-HS-1")?.code).toBe("A-02");
    expect(findAdminScreen("/admin/xac-thuc/GL-HS-1")?.code).toBe("A-04");
    expect(findAdminScreen("/admin/khong-co")).toBeUndefined();
    expect(findAdminScreen("/admin")?.code).toBe("A-01");
  });

  it("nguồn nhập tay bắt buộc kèm bản scan", () => {
    const d: RestrictionDraft = {
      parcelCode: "1", documentNo: "2", type: "court_order", authority: "Toà", issuedDate: "", effectiveFrom: "2026-01-01",
      effectiveTo: "", effectiveToNote: "Đến khi có bản án", impact: "block_all", affects: ["no_dispute"], source: "court_manual", hasScan: false,
    };
    expect(restrictionDraftErrors(d).join(" ")).toMatch(/scan/);
    expect(restrictionDraftErrors({ ...d, hasScan: true })).toEqual([]);
    expect(restrictionDraftErrors({ ...d, source: "enforcement_agency" })).toEqual([]);
  });

  it("khoảng ngày nhật ký theo giờ Việt Nam; ma trận quyền", () => {
    expect(dayRange("2026-12-13")).toEqual({ occurred_from: "2026-12-13T00:00:00+07:00", occurred_to: "2026-12-13T23:59:59+07:00" });
    const role = { code: "x", name: "x", permissions: ["case.approve"], scopeKind: null, canViewCaseContent: null };
    expect(matrixCell(role, ["case.approve", "case.reject"])).toBe("some");
    expect(matrixCell(role, ["audit.read"])).toBe("none");
  });
});
