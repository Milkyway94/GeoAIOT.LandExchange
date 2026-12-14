import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { CaseSubmitSigning } from "@/features/citizen/shared/CaseSubmitSigning";
import { FeeEstimate } from "@/features/citizen/submit/SubmitSteps";
import { InheritanceForm } from "@/features/citizen/submit-types/InheritanceForm";
import { LeaseForm } from "@/features/citizen/submit-types/LeaseForm";
import { MortgageForm } from "@/features/citizen/submit-types/MortgageForm";
import { useCaseDetail } from "@/features/citizen/submit-types/queries";
import { TypeSelectPage } from "@/features/citizen/submit-types/TypeSelectPage";
import { server } from "@/mocks/node";
import { BASE } from "@/mocks/respond";
import { setMockScenarioFromSearch } from "@/mocks/scenario";
import { resetCitizenDrafts } from "@/mocks/handlers-citizen";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/ho-so/chon-hinh-thuc",
  useSearchParams: () => new URLSearchParams(""),
}));

type CaseType = components["schemas"]["CaseType"];
type Detail = components["schemas"]["CitizenCaseDetail"];

const WAIT = { timeout: 6000 };

beforeEach(() => vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled"));
afterEach(() => {
  resetCitizenDrafts();
  server.events.removeAllListeners();
});

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

function captureBodies(match: (url: URL, method: string) => boolean): Promise<unknown>[] {
  const seen: Promise<unknown>[] = [];
  server.events.on("request:start", ({ request }) => {
    if (match(new URL(request.url), request.method)) seen.push(request.clone().json());
  });
  return seen;
}

async function draft(caseType: CaseType, parcelCode: string, extra: Record<string, unknown> = {}): Promise<Detail> {
  const res = await unwrap(
    api.transaction.POST("/cases", {
      params: { header: { "Idempotency-Key": crypto.randomUUID() } },
      body: { parcel_code: parcelCode, case_type: caseType, ...extra },
    }),
  );
  return res.data!;
}

async function reload(id: string): Promise<Detail> {
  return (await unwrap(api.transaction.GET("/cases/{id}", { params: { path: { id } } }))).data!;
}

function Live({ id, form }: { id: string; form: "mortgage" | "lease" | "inheritance" }) {
  const q = useCaseDetail(id);
  const d = q.data?.data;
  if (!d) return <p>Đang tải</p>;
  const props = { detail: d, onDirty: () => undefined, onNext: () => undefined };
  if (form === "mortgage") return <MortgageForm {...props} />;
  if (form === "lease") return <LeaseForm {...props} />;
  return <InheritanceForm {...props} />;
}

describe("C-17 chọn hình thức giao dịch", () => {
  it("năm thẻ đủ nội dung; thừa kế không áp dụng với thửa đang đứng tên; nút dẫn đúng route", async () => {
    renderWithClient(<TypeSelectPage />);
    for (const name of ["Chuyển nhượng", "Thế chấp", "Tặng cho", "Thừa kế", "Cho thuê"]) {
      expect(await screen.findByRole("heading", { name, level: 2 }, WAIT)).toBeInTheDocument();
    }
    expect(await screen.findByText(/Không áp dụng: bạn đang là người sử dụng đất/, undefined, WAIT)).toBeInTheDocument();
    expect(await screen.findByRole("link", { name: "Khai hồ sơ thế chấp" }, WAIT)).toHaveAttribute("href", "/ho-so/tao/the-chap?thua=032-GL-2025");
    expect(screen.getByRole("link", { name: "Khai hồ sơ tặng cho" })).toHaveAttribute("href", "/ho-so/tao?thua=032-GL-2025&hinh_thuc=gift");
    const inh = screen.getByRole("article", { name: "Thừa kế" });
    expect(within(inh).getByRole("button", { name: "Chưa mở được hình thức này" })).toBeDisabled();
    // Thẻ khoá vẫn hiện đủ giấy tờ chính và các bước.
    expect(await within(inh).findByText("Giấy chứng tử của người để lại di sản", undefined, WAIT)).toBeInTheDocument();
    expect(await within(inh).findByText(/6 bước/, undefined, WAIT)).toBeInTheDocument();
    expect(await screen.findByRole("table", { name: /Ma trận tương thích/ }, WAIT)).toBeInTheDocument();
    expect(screen.getAllByText("Chờ duyệt").length).toBeGreaterThan(0);
  });

  it("không đọc được allowed-case-types thì khoá mọi nút khai hồ sơ", async () => {
    server.use(http.get(`${BASE}/me/parcels/:code/allowed-case-types`, () => HttpResponse.json({ error: { code: "SERVICE_UNAVAILABLE", message: "Lỗi", request_id: "x", occurred_at: "2026-12-14T00:00:00+07:00" } }, { status: 503 })));
    renderWithClient(<TypeSelectPage />);
    await waitFor(() => expect(screen.getAllByRole("button", { name: "Chưa mở được hình thức này" })).toHaveLength(5), WAIT);
    expect(screen.queryByRole("link", { name: /Khai hồ sơ/ })).toBeNull();
  });

  it("không có thửa nào thì không hiện thẻ, dẫn sang Thửa đất của tôi", async () => {
    setMockScenarioFromSearch("?msw=empty");
    renderWithClient(<TypeSelectPage />);
    expect(await screen.findByText("Chưa có thửa đất nào đứng tên bạn", undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Mở Thửa đất của tôi" })).toHaveAttribute("href", "/thua-dat-cua-toi");
    expect(screen.queryByRole("article")).toBeNull();
  });
});

describe("C-19 người nhận thừa kế", () => {
  it("tổng chưa đủ thì nêu thiếu bao nhiêu; đủ 100% thì lưu với share_pct chính xác", async () => {
    const d = await draft("inheritance", "119-GL-2018");
    const patches = captureBodies((u, m) => m === "PATCH" && u.pathname.endsWith(`/cases/${d.id}`));
    const puts = captureBodies((u, m) => m === "PUT" && u.pathname.endsWith("/inheritance-detail"));
    renderWithClient(<Live id={d.id!} form="inheritance" />);
    fireEvent.change(await screen.findByLabelText(/Số định danh cá nhân của người để lại di sản/, undefined, WAIT), { target: { value: "092012345201" } });
    const add = screen.getByRole("button", { name: /Thêm người nhận/ });
    fireEvent.click(add);
    fireEvent.click(add);
    fireEvent.click(add);
    const ids = ["092012345133", "092012345628", "092012345945"];
    const shares = ["33,3333", "33,3333", "30"];
    ids.forEach((v, i) => {
      fireEvent.change(screen.getByLabelText(`Số định danh người nhận ${i + 1}`), { target: { value: v } });
      fireEvent.change(screen.getByLabelText(`Phần của người nhận ${i + 1}`), { target: { value: shares[i] } });
    });
    expect(screen.getByText(/Còn thiếu 3,3334%/)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Phần của người nhận 3"), { target: { value: "33,3334" } });
    expect(screen.getByText("Tổng phần được nhận đang bằng 100% diện tích thửa đất, hồ sơ đủ điều kiện gửi.")).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }));
    expect(await screen.findByRole("button", { name: /Tiếp tục — Giấy tờ kèm theo/ }, WAIT)).toBeEnabled();
    const body = (await patches[0]) as { parties: { role: string; share_pct?: number }[] };
    expect(body.parties.filter((p) => p.role === "heir").map((p) => p.share_pct)).toEqual([33.3333, 33.3333, 33.3334]);
    expect(body.parties[0]).toMatchObject({ role: "decedent", party_kind: "citizen" });
    expect(await puts[0]).toMatchObject({ basis: "law", share_mode: "percentage" });
    // Không có ô tải giấy tờ nhân thân, không có ô mật khẩu.
    expect(document.querySelectorAll('input[type="file"], input[type="password"]')).toHaveLength(0);
  });

  it("gửi hồ sơ lệch tổng: hiện đúng câu lỗi máy chủ (422 CASE_INHERITANCE_SHARE_INVALID), hồ sơ giữ nháp", async () => {
    const d = await draft("inheritance", "119-GL-2018");
    await unwrap(
      api.transaction.PATCH("/cases/{id}", {
        params: { path: { id: d.id! }, header: { "If-Match": String(d.version) } },
        body: {
          parties: [
            { role: "decedent", party_kind: "citizen", national_id: "092012345201" },
            { role: "heir", party_kind: "citizen", national_id: "092012345133", share_pct: 60 },
            { role: "heir", party_kind: "citizen", national_id: "092012345628", share_pct: 30 },
          ],
        },
      }),
    );
    const fresh = await reload(d.id!);
    const decedent = fresh.parties?.find((p) => p.role === "decedent");
    await unwrap(
      api.transaction.PUT("/cases/{id}/inheritance-detail", {
        params: { path: { id: d.id! }, header: { "If-Match": String(fresh.version) } },
        body: { decedent_party_id: decedent!.id!, basis: "law", share_mode: "percentage" },
      }),
    );
    renderWithClient(<CaseSubmitSigning detail={await reload(d.id!)} onBack={() => undefined} />);
    fireEvent.click(screen.getByLabelText(/Tôi cam đoan/));
    fireEvent.click(screen.getByRole("button", { name: /Ký số và gửi hồ sơ/ }));
    expect(await screen.findByText(/Tổng phần nhận thừa kế của các bên chưa đúng\. Hồ sơ vẫn là hồ sơ nháp\./, undefined, WAIT)).toBeInTheDocument();
  });
});

describe("C-18 thông tin thế chấp", () => {
  it("lưu bên nhận thế chấp là tổ chức, rồi PUT mortgage-detail với số tiền nguyên đồng", async () => {
    const d = await draft("mortgage", "032-GL-2025");
    const patches = captureBodies((u, m) => m === "PATCH" && u.pathname.endsWith(`/cases/${d.id}`));
    const puts = captureBodies((u, m) => m === "PUT" && u.pathname.endsWith("/mortgage-detail"));
    renderWithClient(<Live id={d.id!} form="mortgage" />);
    fireEvent.change(await screen.findByLabelText(/^Tổ chức tín dụng/, undefined, WAIT), { target: { value: "Ngân hàng giả lập chi nhánh Cần Thơ" } });
    fireEvent.change(screen.getByLabelText(/Mã số doanh nghiệp của bên nhận thế chấp/), { target: { value: "1801234567" } });
    fireEvent.change(screen.getByLabelText(/Số tiền vay được bảo đảm/), { target: { value: "1.500.000.000" } });
    fireEvent.change(screen.getByLabelText(/Thời hạn thế chấp từ ngày/), { target: { value: "2027-02-01" } });
    fireEvent.change(screen.getByLabelText(/^Đến ngày/), { target: { value: "2032-01-31" } });
    fireEvent.click(screen.getByRole("radio", { name: /Một phần thửa đất/ }));
    fireEvent.change(screen.getByLabelText(/Diện tích phần thế chấp/), { target: { value: "180" } });
    fireEvent.change(screen.getByLabelText(/Vị trí, ranh giới phần thế chấp/), { target: { value: "Phần phía sau, giáp hẻm (giả lập)" } });
    fireEvent.click(screen.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }));
    expect(await screen.findByRole("button", { name: /Tiếp tục — Giấy tờ kèm theo/ }, WAIT)).toBeInTheDocument();
    expect(await patches[0]).toMatchObject({
      is_partial: true,
      partial_area_m2: 180,
      parties: [{ role: "mortgagee", party_kind: "organization", tax_code: "1801234567" }],
    });
    expect(await puts[0]).toMatchObject({ credit_institution_name: "Ngân hàng giả lập chi nhánh Cần Thơ", secured_amount_vnd: 1_500_000_000, term_to: "2032-01-31" });
  });

  it("phí chưa có số tạm tính: ghi bằng chữ, không hiện 0", async () => {
    const d = await draft("mortgage", "032-GL-2025");
    renderWithClient(<FeeEstimate caseId={d.id!} caseType="mortgage" />);
    expect(await screen.findByText(/chưa có số tạm tính trên sàn/, undefined, WAIT)).toBeInTheDocument();
    expect(screen.getAllByText("Không phát sinh")).toHaveLength(2);
    expect(screen.queryByText(/^0 ?đ/)).toBeNull();
  });
});

describe("C-20 thông tin cho thuê", () => {
  it("chặn ngay ở bước khai khi thời hạn thuê vượt thời hạn sử dụng đất", async () => {
    const d = await draft("lease", "205-GL-2019", { is_partial: true, partial_area_m2: 1000, partial_description: "Phần phía Bắc (giả lập)" });
    const puts = captureBodies((u, m) => m === "PUT" && u.pathname.endsWith("/lease-detail"));
    renderWithClient(<Live id={d.id!} form="lease" />);
    expect(await screen.findByText(/Không chọn được vì thửa đang có phần đã thế chấp/, undefined, WAIT)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/Mã số doanh nghiệp của bên thuê/), { target: { value: "1801234542" } });
    fireEvent.change(screen.getByLabelText(/Thuê từ ngày/), { target: { value: "2027-02-01" } });
    fireEvent.change(screen.getByLabelText(/^Đến ngày/), { target: { value: "2045-01-31" } });
    fireEvent.change(screen.getByLabelText(/Giá thuê/), { target: { value: "28800000" } });
    fireEvent.click(screen.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }));
    expect(await screen.findByText(/vượt thời hạn sử dụng đất còn lại của thửa \(đến 15\/10\/2043\)/)).toBeInTheDocument();
    expect(puts).toHaveLength(0);
    fireEvent.change(screen.getByLabelText(/^Đến ngày/), { target: { value: "2032-01-31" } });
    fireEvent.click(screen.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }));
    expect(await screen.findByRole("button", { name: /Tiếp tục — Giấy tờ kèm theo/ }, WAIT)).toBeInTheDocument();
    expect(await puts[0]).toMatchObject({ rent_amount_vnd: 28_800_000, rent_cycle: "yearly", lease_to: "2032-01-31", sublease_allowed: false });
  });
});
