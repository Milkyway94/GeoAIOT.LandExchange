// T3.15: sửa lỗi web sau V3 (L2 phần hiển thị, G-09..G-14) và áp hợp đồng T3.C4 (QT-AP7, QT-F15a, QT-F27, UI-24).
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen, waitFor, within } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { components } from "@/api/generated/transaction-service";
import { ANCHOR_PENDING_TEXT, ANCHOR_UNKNOWN_TEXT, anchorDisplay } from "@/features/admin/common/anchor";
import { CaseDetailPage } from "@/features/admin/cases/CaseDetailPage";
import { daysText, feeStatusText, feeTotals, multipleIssuedWarning } from "@/features/admin/cases/caseFinance";
import { PaymentPage } from "@/features/citizen/payment/PaymentPage";
import { feeSubline, hasPayableItems, isSelectable } from "@/features/citizen/payment/paymentView";
import { otherParcelNote, stripUuids } from "@/features/citizen/submit-types/otherParcels";
import { TypeSelectPage } from "@/features/citizen/submit-types/TypeSelectPage";
import { waiveReasonText } from "@/lib/feeWaive";
import { server } from "@/mocks/node";
import { BASE } from "@/mocks/respond";
import { setMockScenarioFromSearch } from "@/mocks/scenario";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/",
  useSearchParams: () => new URLSearchParams(""),
}));

type FeeItem = components["schemas"]["FeeItem"];
const WAIT = { timeout: 6000 };
const UUID = "01a27407-ef94-7699-9b7f-bdb9dc2ba464";

beforeEach(() => vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled"));
afterEach(() => {
  server.resetHandlers();
  setMockScenarioFromSearch("");
});

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

describe("G-10 thửa đất khác: mã hồ sơ, không UUID", () => {
  const parcel = {
    id: "p",
    parcel_code: "GL-000007",
    area_m2: 100,
    trade_status: "in_case" as const,
    sync_status: "matched" as const,
    trade_status_reason: `Thửa đất đang có hồ sơ giao dịch chưa kết thúc. Mã hồ sơ: ${UUID}.`,
  };

  it("bỏ UUID khỏi câu lý do", () => {
    expect(stripUuids(parcel.trade_status_reason)).toBe("Thửa đất đang có hồ sơ giao dịch chưa kết thúc.");
    expect(stripUuids(UUID)).toBeNull();
    expect(stripUuids(null)).toBeNull();
  });

  it("tra mã hồ sơ từ danh sách hồ sơ của công dân", () => {
    const note = otherParcelNote(parcel, [{ id: UUID.toUpperCase(), case_code: "CT-GL-901-008", case_type: "inheritance", step_label: "Đăng bộ" }]);
    expect(note.openCase?.caseCode).toBe("CT-GL-901-008");
    expect(note.reason).toBeNull();
  });

  it("không tra được thì giữ câu lý do đã bỏ UUID", () => {
    const note = otherParcelNote(parcel, []);
    expect(note.openCase).toBeNull();
    expect(note.reason).not.toMatch(UUID);
  });

  it("open_case có mã thì dùng mã đó", () => {
    expect(otherParcelNote({ ...parcel, open_case: { case_id: "00000000-0000-4000-8000-000000000001", case_code: "GL-HS-0001" } }, []).openCase?.caseCode).toBe("GL-HS-0001");
  });

  it("C-17 không in UUID trong panel", async () => {
    server.use(
      http.get(`${BASE}/me/parcels`, () =>
        HttpResponse.json({
          data: [
            { id: "a", parcel_code: "032-GL-2025", area_m2: 100, trade_status: "tradable", sync_status: "matched" },
            parcel,
          ],
          meta: { page: 1, page_size: 50, total_items: 2, total_pages: 1 },
        }),
      ),
      http.get(`${BASE}/cases`, () =>
        HttpResponse.json({
          data: [{ id: UUID, case_code: "CT-GL-901-008", case_type: "inheritance", state: "registering", step_label: "Đăng bộ", parcel_code: "GL-000007" }],
          meta: { page: 1, page_size: 100, total_items: 1, total_pages: 1 },
        }),
      ),
    );
    renderWithClient(<TypeSelectPage />);
    const panel = (await screen.findByRole("heading", { name: "Thửa đất khác của bạn" }, WAIT)).closest("section") as HTMLElement;
    expect(await within(panel).findByText("CT-GL-901-008", undefined, WAIT)).toBeInTheDocument();
    expect(panel.textContent).not.toMatch(UUID);
  });
});

describe("G-11 thừa kế không áp dụng với thửa đứng tên người đăng nhập", () => {
  it("API trả thừa kế mở được vẫn hiện không áp dụng, khoá nút, có đường sang C-19", async () => {
    server.use(
      http.get(`${BASE}/me/parcels/:code/allowed-case-types`, ({ params }) =>
        HttpResponse.json({
          data: {
            parcel_code: String(params.code),
            allowed: (["transfer", "mortgage", "gift", "inheritance", "lease"] as const).map((t) => ({ case_type: t, allowed: true })),
          },
        }),
      ),
    );
    renderWithClient(<TypeSelectPage />);
    const card = await screen.findByRole("article", { name: "Thừa kế" }, WAIT);
    expect(await within(card).findByText(/Không áp dụng cho thửa .* vì bạn đang là người sử dụng đất/, undefined, WAIT)).toBeInTheDocument();
    expect(within(card).queryByText(/^Thửa .* mở được hình thức này/)).toBeNull();
    expect(within(card).getByRole("button", { name: "Chưa mở được hình thức này" })).toBeDisabled();
    expect(within(card).getByRole("link", { name: /khai hồ sơ thừa kế bằng mã thửa di sản/ })).toHaveAttribute("href", "/ho-so/tao/thua-ke");
    expect(await screen.findByRole("link", { name: "Khai hồ sơ thế chấp" }, WAIT)).toBeInTheDocument();
  });
});

describe("khoản phí: miễn 0 đồng, khoản 0 đồng, không còn khoản phải nộp", () => {
  const waived: FeeItem = { id: "w", name: "Phí thẩm định hồ sơ", amount_vnd: 0, status: "waived", payer_party_id: "x", is_mine: true };
  const zeroUnpaid: FeeItem = { id: "z", name: "Thuế TNCN", amount_vnd: 0, status: "unpaid", payer_party_id: "x", is_mine: true };
  const paid: FeeItem = { id: "p", name: "Lệ phí trước bạ", amount_vnd: 5_000_000, status: "paid", paid_at: null };

  it("lý do miễn theo mẫu QT-F27", () => {
    expect(waiveReasonText(waived, "TB-GL-000003")).toBe("Số phải nộp 0 đồng theo thông báo của cơ quan thuế số TB-GL-000003");
    // Khoản miễn khác 0 đồng: lý do nằm trên thông báo, hợp đồng chưa trả nên chỉ ghi "Miễn".
    expect(waiveReasonText({ ...waived, amount_vnd: 1_000_000 }, "x")).toBeNull();
    expect(feeSubline({ ...waived, amount_vnd: 1_000_000 }, () => "", "x")).toBe("Miễn");
    expect(feeSubline(waived, () => "", "TB-1")).toBe("Miễn, 0 đồng — Số phải nộp 0 đồng theo thông báo của cơ quan thuế số TB-1");
  });

  it("khoản 0 đồng không chọn được; không còn khoản nộp được", () => {
    expect(isSelectable(zeroUnpaid)).toBe(false);
    expect(isSelectable(waived)).toBe(false);
    expect(hasPayableItems([waived, zeroUnpaid, paid])).toBe(false);
    expect(hasPayableItems([{ ...zeroUnpaid, amount_vnd: 1000 }])).toBe(true);
  });

  it("A-03: trạng thái khoản không in null, tổng không tính khoản miễn", () => {
    expect(feeStatusText(paid)).toBe("Đã thu");
    expect(feeStatusText(waived, "TB-9")).toBe("Miễn, 0 đồng — Số phải nộp 0 đồng theo thông báo của cơ quan thuế số TB-9");
    expect(feeStatusText({ status: "pending_settlement" })).toBe("Đã nộp, chờ Kho bạc đối soát");
    expect(feeTotals([paid, waived, { amount_vnd: 300, status: "unpaid" }])).toEqual({ total: 5_000_300, outstanding: 300 });
  });

  it("A-03: số ngày null hiện gạch ngang (V3 L2)", () => {
    expect(daysText(null)).toBe("—");
    expect(daysText(undefined)).toBe("—");
    expect(daysText(0)).toBe("0 ngày");
    expect(daysText(3, "ngày làm việc")).toBe("3 ngày làm việc");
  });

  it("C-11 hồ sơ đã hoàn tất: không có khung chọn cách nộp, không nút Nộp 0 đ, có khoản miễn kèm lý do", async () => {
    renderWithClient(<PaymentPage code="GL-HS-0005" />);
    expect(await screen.findByText("Bạn không còn khoản nào phải nộp cho hồ sơ này", undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByText(/Miễn, 0 đồng — Số phải nộp 0 đồng theo thông báo của cơ quan thuế số GL-TB-0005/)).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Chọn cách nộp" })).toBeNull();
    expect(screen.queryByRole("button", { name: /^Nộp / })).toBeNull();
    expect(screen.queryByRole("checkbox")).toBeNull();
  });

  it("C-11 chưa có thông báo vẫn giữ khung bị khoá (tạm tính)", async () => {
    renderWithClient(<PaymentPage code="GL-HS-0001" />);
    expect(await screen.findByRole("button", { name: /^Nộp / }, WAIT)).toBeDisabled();
  });
});

describe("A-03 chi tiết hồ sơ đã hoàn tất", () => {
  it("hiện bảng nghĩa vụ, tổng, tiền đặt cọc; không có 'Chưa có thông báo', không in null", async () => {
    setMockScenarioFromSearch("?msw_role=unit_leader");
    const { container } = renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0005" />);
    const table = await screen.findByRole("table", { name: /Nghĩa vụ tài chính/ }, WAIT);
    expect(within(table).getByText("Tổng nghĩa vụ tài chính")).toBeInTheDocument();
    expect(within(table).getByText(/Miễn, 0 đồng/)).toBeInTheDocument();
    expect(screen.queryByText(/Chưa có thông báo nghĩa vụ tài chính/)).toBeNull();
    expect(screen.getByText(/Tiền đặt cọc 100\.000\.000 đồng/)).toBeInTheDocument();
    // G-14: số định danh đã che hiển thị nguyên chuỗi máy chủ trả, web không che lại theo kiểu khác.
    expect(screen.getByText(/CCCD: 0920\*{6}12 ·/)).toBeInTheDocument();
    await waitFor(() => expect(container.textContent).not.toMatch(/null|undefined/));
  });
});

describe("QT-F15a cảnh báo nhiều Giấy chứng nhận đang hiệu lực", () => {
  const two = [
    { id: "a", status: "issued" as const },
    { id: "b", status: "issued" as const },
  ];
  it("chỉ khi có từ hai giấy issued và hồ sơ chưa hoàn tất", () => {
    expect(multipleIssuedWarning(two, "registering")).toBe(true);
    expect(multipleIssuedWarning(two, "completed")).toBe(false);
    expect(multipleIssuedWarning([two[0]!, { id: "c", status: "superseded" as never }], "registering")).toBe(false);
    expect(multipleIssuedWarning(undefined, "registering")).toBe(false);
    // G-17: hồ sơ đã ghi current_certificate_id thì không cảnh báo dù thửa có hai giấy issued.
    expect(multipleIssuedWarning(two, "registering", "c1")).toBe(false);
    expect(multipleIssuedWarning(two, "registering", null)).toBe(true);
  });
});

describe("QT-AP7 hai dạng AnchorRef", () => {
  it("dạng chờ (không id, pending) là đang chờ ghi mốc", () => {
    expect(anchorDisplay({ status: "pending" }).text).toBe(ANCHOR_PENDING_TEXT);
  });
  it("không id mà confirmed (sai hợp đồng) không gọi là đang chờ, không có mã", () => {
    const v = anchorDisplay({ status: "confirmed", anchor_mode: "immediate", confirmed_at: "2026-12-14T10:00:00+07:00" } as never);
    expect(v.kind).toBe("unknown");
    expect(v.text).toBe(ANCHOR_UNKNOWN_TEXT);
  });
});
