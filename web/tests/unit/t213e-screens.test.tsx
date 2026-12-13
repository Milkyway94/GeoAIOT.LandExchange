import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { CaseDetailPage } from "@/features/admin/cases/CaseDetailPage";
import { RejectDialog } from "@/features/admin/verify/DecisionDialogs";
import { VerifyPage } from "@/features/admin/verify/VerifyPage";
import { IntakeReceiptButton } from "@/features/citizen/case/CaseSide";
import { CaseSubmitSigning } from "@/features/citizen/shared/CaseSubmitSigning";
import { VneidLoginButton } from "@/features/login/VneidLoginButton";
import { MOCK_ADMIN_CASES, mockCaseDetail } from "@/mocks/fixtures-admin";
import { server } from "@/mocks/node";
import { BASE, envelope } from "@/mocks/respond";
import { setMockScenarioFromSearch, setMockSigningOutcome } from "@/mocks/scenario";

const search = { value: "" };

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/admin",
  useSearchParams: () => new URLSearchParams(search.value),
}));

beforeEach(() => {
  vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled");
  search.value = "";
});

afterEach(() => {
  window.sessionStorage.clear();
});

const WAIT = { timeout: 6000 };

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

/** Ghi lại các yêu cầu khớp đường dẫn (để kiểm thân và tham số gửi đi theo hợp đồng). */
function captureRequests(match: (url: URL, method: string) => boolean): Request[] {
  const seen: Request[] = [];
  server.events.on("request:start", ({ request }) => {
    if (match(new URL(request.url), request.method)) seen.push(request.clone());
  });
  return seen;
}

afterEach(() => {
  server.events.removeAllListeners();
});

describe("L6: đăng nhập công dân (QT-VR1–QT-VR4)", () => {
  it("redirect_uri là <origin>/dang-nhap/xu-ly không chuỗi truy vấn; đích quay lại lưu theo state", async () => {
    search.value = "quay_lai=%2Fho-so%2FGL-HS-0001";
    const seen = captureRequests((u) => u.pathname.endsWith("/auth/vneid/authorize-url"));
    renderWithClient(<VneidLoginButton />);
    fireEvent.click(screen.getByRole("button", { name: /Đăng nhập bằng VNeID/ }));
    await vi.waitFor(() => expect(window.sessionStorage.getItem("san_vneid_login")).not.toBeNull(), WAIT);
    const sent = new URL(seen[0]!.url).searchParams.get("redirect_uri");
    expect(sent).toBe(`${window.location.origin}/dang-nhap/xu-ly`);
    expect(JSON.parse(window.sessionStorage.getItem("san_vneid_login") ?? "{}")).toEqual({ state: "gia-lap-state", returnTo: "/ho-so/GL-HS-0001" });
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("quay_lai trỏ ra ngoài hoặc về /dang-nhap thì lưu /tong-quan", async () => {
    search.value = `quay_lai=${encodeURIComponent("//evil.example/x")}`;
    renderWithClient(<VneidLoginButton />);
    fireEvent.click(screen.getByRole("button", { name: /Đăng nhập bằng VNeID/ }));
    await vi.waitFor(() => expect(window.sessionStorage.getItem("san_vneid_login")).not.toBeNull(), WAIT);
    expect(JSON.parse(window.sessionStorage.getItem("san_vneid_login") ?? "{}").returnTo).toBe("/tong-quan");
  });
});

describe("L7: A-03 tiếp nhận hồ sơ", () => {
  it("người có case.intake thấy nút ở hồ sơ submitted; bấm thì gửi If-Match và hồ sơ chuyển đã tiếp nhận", async () => {
    setMockScenarioFromSearch("?msw_role=receiving_officer");
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/receive"));
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0006" />);
    fireEvent.click(await screen.findByRole("button", { name: "Tiếp nhận hồ sơ" }, WAIT));
    expect(await screen.findByText("Đã tiếp nhận hồ sơ GL-HS-2026-0006", undefined, WAIT)).toBeInTheDocument();
    expect(seen[0]?.headers.get("If-Match")).toBe("1");
    await vi.waitFor(() => expect(screen.queryByRole("button", { name: "Tiếp nhận hồ sơ" })).toBeNull(), WAIT);
  });

  it("không có case.intake hoặc hồ sơ không ở submitted thì không hiện nút", async () => {
    setMockScenarioFromSearch("?msw_role=verification_officer");
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0006" />);
    expect(await screen.findByRole("button", { name: "Yêu cầu bổ sung hồ sơ" }, WAIT)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Tiếp nhận hồ sơ" })).toBeNull();
  });

  it("409: báo hồ sơ vừa thay đổi", async () => {
    server.use(http.post(`${BASE}/admin/cases/:id/receive`, () => envelope(409, "CONFLICT_STALE_VERSION", "x")));
    renderWithClient(<CaseDetailPage caseCode="GL-HS-2026-0006" />);
    fireEvent.click(await screen.findByRole("button", { name: "Tiếp nhận hồ sơ" }, WAIT));
    expect(await screen.findByText(/Hồ sơ vừa được thay đổi ở nơi khác/, undefined, WAIT)).toBeInTheDocument();
  });
});

describe("L8 và G-APPROVE-NOTE: A-04 kết luận thủ công rồi duyệt", () => {
  it("kết luận khoản 2 và kiểm bổ sung thì nút Duyệt bật; thân duyệt mang evidence_note", async () => {
    setMockScenarioFromSearch("?msw_role=verification_officer");
    const patches = captureRequests((u, m) => m === "PATCH" && u.pathname.includes("/verification/"));
    const approves = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/approve"));
    renderWithClient(<VerifyPage caseCode="GL-HS-2026-0001" />);
    expect(await screen.findByRole("button", { name: "Duyệt hồ sơ" }, WAIT)).toBeDisabled();

    fireEvent.click(screen.getByRole("button", { name: "Kết luận khoản 2 Điều 55" }));
    let dialog = await screen.findByRole("dialog");
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi kết luận" }));
    expect(await within(dialog).findByText(/Ghi căn cứ đã tra cứu/)).toBeInTheDocument();
    fireEvent.change(within(dialog).getByLabelText(/Căn cứ đã tra cứu/), { target: { value: "Văn bản xác nhận của UBND phường giả lập số 12" } });
    fireEvent.change(within(dialog).getByLabelText(/Ghi chú chứng cứ/), { target: { value: "Đã đối chiếu sổ thụ lý" } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi kết luận" }));
    expect(await screen.findByText(/Đã ghi kết luận khoản 2 Điều 55/, undefined, WAIT)).toBeInTheDocument();
    const patchBody = (await patches[0]!.json()) as Record<string, unknown>;
    expect(new URL(patches[0]!.url).pathname).toMatch(/\/verification\/no_dispute$/);
    expect(patchBody).toEqual({ result: "pass", data_source: "ward_committee", source_reference: "Văn bản xác nhận của UBND phường giả lập số 12", evidence_note: "Đã đối chiếu sổ thụ lý" });
    expect(await screen.findByText("4/4 đạt", undefined, WAIT)).toBeInTheDocument();

    // Kiểm bổ sung thứ năm còn chờ: vẫn chưa duyệt được.
    expect(screen.getByRole("button", { name: "Duyệt hồ sơ" })).toBeDisabled();
    fireEvent.click(screen.getByRole("button", { name: "Kết luận kiểm bổ sung Không bị hạn chế quyền" }));
    dialog = await screen.findByRole("dialog");
    fireEvent.change(within(dialog).getByLabelText(/Căn cứ đã tra cứu/), { target: { value: "Tra cứu lớp quy hoạch giả lập" } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Lưu kết luận để duyệt" }));
    const approve = screen.getByRole("button", { name: "Duyệt hồ sơ" });
    await vi.waitFor(() => expect(approve).toBeEnabled());

    fireEvent.click(approve);
    dialog = await screen.findByRole("dialog");
    fireEvent.click(within(dialog).getByRole("button", { name: /Ký số và duyệt hồ sơ/ }));
    expect(await screen.findByText("Đã duyệt hồ sơ GL-HS-2026-0001", undefined, WAIT)).toBeInTheDocument();
    const body = (await approves[0]!.json()) as { verification_results: Record<string, unknown>[]; supplementary_check_results: Record<string, unknown>[] };
    expect(body.verification_results.find((r) => r.condition_code === "no_dispute")).toMatchObject({ result: "pass", evidence_note: "Đã đối chiếu sổ thụ lý" });
    expect(body.supplementary_check_results[0]).toMatchObject({ result: "pass", data_source: "ilis", source_reference: "Tra cứu lớp quy hoạch giả lập" });
  });

  it("không có case.eligibility.decide thì không có nút kết luận", async () => {
    setMockScenarioFromSearch("?msw_role=receiving_officer");
    server.use(http.get(`${BASE}/admin/verifications`, () => HttpResponse.json({ data: [], meta: { page: 1, page_size: 50, total_items: 0, total_pages: 0 } })));
    renderWithClient(<VerifyPage caseCode="GL-HS-2026-0001" />);
    expect(await screen.findByText("3/4 đạt", undefined, WAIT)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Kết luận/ })).toBeNull();
  });

  it("ràng buộc 8: không hiển thị giấy tờ nhân thân dù dữ liệu trả về có", async () => {
    const base = MOCK_ADMIN_CASES[0]!;
    const detail = mockCaseDetail(base);
    server.use(
      http.get(`${BASE}/admin/cases/:id`, () =>
        HttpResponse.json({
          data: { ...detail, documents: [...(detail.documents ?? []), { id: "7c1a0000-0000-4000-8000-000000000799", file_name: "CMND_chu_so_huu.pdf", version_no: 1, size_bytes: 1000 }] },
        }),
      ),
    );
    renderWithClient(<VerifyPage caseCode="GL-HS-2026-0001" />);
    expect(await screen.findByText("hop-dong-gia-lap.pdf", { exact: false }, WAIT)).toBeInTheDocument();
    expect(screen.queryByText(/CMND_chu_so_huu/)).toBeNull();
    expect(screen.getByText(/Giấy tờ nhân thân của các bên lấy từ VNeID/)).toBeInTheDocument();
  });
});

describe("từ chối: mẫu vừa ngừng dùng (QT-AC10a)", () => {
  it("422 inactive: báo rõ, bỏ lựa chọn, không đóng hộp thoại", async () => {
    setMockScenarioFromSearch("?msw_reject=inactive");
    const onDone = vi.fn();
    renderWithClient(<RejectDialog target={{ id: MOCK_ADMIN_CASES[0]!.id!, caseCode: "GL-HS-2026-0001", version: 4 }} onClose={() => undefined} onDone={onDone} />);
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).queryByText(/Quá hạn bổ sung hồ sơ/)).toBeNull();
    fireEvent.click(await within(dialog).findByLabelText(/Đất đang có tranh chấp/));
    fireEvent.click(within(dialog).getByRole("button", { name: /Ký số và từ chối/ }));
    expect(await within(dialog).findByText(/Mẫu lý do vừa chọn đã ngừng sử dụng/, undefined, WAIT)).toBeInTheDocument();
    expect(within(dialog).getByLabelText(/Đất đang có tranh chấp/)).not.toBeChecked();
    expect(onDone).not.toHaveBeenCalled();
  });
});

describe("C-09 và C-10", () => {
  async function draft() {
    const res = await unwrap(api.transaction.POST("/cases", { params: { header: { "Idempotency-Key": crypto.randomUUID() } }, body: { parcel_code: "032-GL-2025", case_type: "transfer" } }));
    return res.data!;
  }

  // signer_unverifiable: từ T2.13h yêu cầu ký kết thúc rejected/signer_identity_unverifiable (QT-SR10) nên lỗi hiện ở
  // khối ký ("Dữ liệu đã nhập được giữ nguyên"); signer_mismatch vẫn là 403 khi nộp ("Hồ sơ vẫn là hồ sơ nháp").
  it.each([
    ["signer_unverifiable", /không mang số định danh cá nhân/, /Dữ liệu đã nhập được giữ nguyên/],
    ["signer_mismatch", /không phải của bạn/, /Hồ sơ vẫn là hồ sơ nháp/],
  ] as const)("C-09 %s: thông điệp riêng, hồ sơ giữ nháp", async (outcome, text, keep) => {
    setMockSigningOutcome(outcome);
    const d = await draft();
    renderWithClient(<CaseSubmitSigning detail={d} onBack={() => undefined} />);
    fireEvent.click(screen.getByLabelText(/Tôi cam đoan/));
    fireEvent.click(screen.getByRole("button", { name: /Ký số và gửi hồ sơ/ }));
    expect(await screen.findByText(text, undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByText(keep)).toBeInTheDocument();
  });

  it("C-10: giấy tiếp nhận chưa phát hành (404 not_generated) thì không hiện nút tải", async () => {
    renderWithClient(<IntakeReceiptButton caseId="3e9c7f4b-0000-4000-8000-000000000002" />);
    expect(await screen.findByText(/Giấy tiếp nhận điện tử chưa phát hành/, undefined, WAIT)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Tải giấy tiếp nhận" })).toBeNull();
  });

  it("C-10: giấy đã phát hành thì có nút tải", async () => {
    renderWithClient(<IntakeReceiptButton caseId="3e9c7f4b-0000-4000-8000-000000000001" />);
    expect(await screen.findByRole("button", { name: "Tải giấy tiếp nhận" }, WAIT)).toBeEnabled();
  });
});
