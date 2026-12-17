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
import { setMockFeeEstimateEmpty } from "@/mocks/handlers-submit-types";
import { ApiError } from "@/api/errors";
import { INHERITANCE_DENIED, inheritanceCreateError } from "@/features/citizen/submit-types/TypedStart";
import { counterPartyId, counterPartyPlan, isPartyReferenced, pruneParties, savePartyErrorText } from "@/features/citizen/submit-types/parties";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/ho-so/chon-hinh-thuc",
  useSearchParams: () => new URLSearchParams(""),
}));

type CaseType = components["schemas"]["CaseType"];
type Detail = components["schemas"]["CitizenCaseDetail"];
type CaseParty = components["schemas"]["CaseParty"];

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
    expect(await screen.findByText(/Không áp dụng cho thửa 032-GL-2025 vì bạn đang là người sử dụng đất/, undefined, WAIT)).toBeInTheDocument();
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
  const DECEDENT = { decedent_national_id: "092012345201" };

  it("lập hồ sơ thừa kế bằng số định danh người để lại di sản; không khớp thì 403 với câu chung", async () => {
    const d = await draft("inheritance", "119-GL-2018", DECEDENT);
    expect(d.parties?.map((p) => [p.role, p.is_me])).toEqual([
      ["decedent", false],
      ["heir", true],
    ]);
    const bad = await api.transaction.POST("/cases", {
      params: { header: { "Idempotency-Key": crypto.randomUUID() } },
      body: { parcel_code: "119-GL-2018", case_type: "inheritance", decedent_national_id: "092099999999" },
    });
    expect(bad.response.status).toBe(403);
    expect(inheritanceCreateError(new ApiError(403, "x", "PERMISSION_DENIED"))).toBe(INHERITANCE_DENIED);
  });

  it("khai phần của chính mình qua is_me; dòng mới kèm số định danh; không gửi dòng decedent; đủ 100% thì lưu", async () => {
    const d = await draft("inheritance", "119-GL-2018", DECEDENT);
    const me = d.parties!.find((p) => p.is_me)!;
    const decedent = d.parties!.find((p) => p.role === "decedent")!;
    const patches = captureBodies((u, m) => m === "PATCH" && u.pathname.endsWith(`/cases/${d.id}`));
    const puts = captureBodies((u, m) => m === "PUT" && u.pathname.endsWith("/inheritance-detail"));
    renderWithClient(<Live id={d.id!} form="inheritance" />);
    fireEvent.change(await screen.findByLabelText("Phần của người nhận 1", undefined, WAIT), { target: { value: "30" } });
    expect(screen.queryByRole("button", { name: "Xoá người nhận 1" })).toBeNull();
    const add = screen.getByRole("button", { name: /Thêm người nhận/ });
    fireEvent.click(add);
    fireEvent.click(add);
    fireEvent.change(screen.getByLabelText("Số định danh người nhận 2"), { target: { value: "092012345133" } });
    fireEvent.change(screen.getByLabelText("Phần của người nhận 2"), { target: { value: "40" } });
    fireEvent.change(screen.getByLabelText("Số định danh người nhận 3"), { target: { value: "092012345628" } });
    fireEvent.change(screen.getByLabelText("Phần của người nhận 3"), { target: { value: "20" } });
    fireEvent.click(screen.getByLabelText("Người nhận 3 đang ở nước ngoài"));
    expect(screen.getByText(/Còn thiếu 10,0%/)).toBeInTheDocument();
    expect(screen.getByText("Cần cán bộ xét riêng")).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText("Phần của người nhận 3"), { target: { value: "30" } });
    fireEvent.change(screen.getByLabelText("Ngày mất"), { target: { value: "2026-10-14" } });
    fireEvent.change(screen.getByLabelText("Nơi thường trú cuối cùng"), { target: { value: "Phường Ninh Kiều (giả lập)" } });
    fireEvent.click(screen.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }));
    expect(await screen.findByRole("button", { name: /Tiếp tục — Giấy tờ kèm theo/ }, WAIT)).toBeEnabled();
    const body = (await patches[0]) as { parties: { id?: string; role: string; national_id?: string; share_pct?: number; resides_abroad?: boolean }[] };
    expect(body.parties.some((p) => p.id === decedent.id)).toBe(false);
    expect(body.parties[0]).toEqual({ id: me.id, role: "heir", party_kind: "citizen", relation_to_subject: null, resides_abroad: false, share_pct: 30 });
    expect(body.parties.slice(1).map((p) => [p.national_id, p.share_pct, p.resides_abroad])).toEqual([
      ["092012345133", 40, false],
      ["092012345628", 30, true],
    ]);
    expect(await puts[0]).toMatchObject({ basis: "law", share_mode: "percentage", decedent_party_id: decedent.id, decedent_died_on: "2026-10-14", decedent_last_residence_text: "Phường Ninh Kiều (giả lập)" });
    // Không có ô tải giấy tờ nhân thân, không có ô mật khẩu.
    expect(document.querySelectorAll('input[type="file"], input[type="password"]')).toHaveLength(0);
  });

  it("PATCH vắng dòng người khai và dòng decedent: máy chủ giữ nguyên hai dòng (QT-C9f loại b)", async () => {
    const d = await draft("inheritance", "119-GL-2018", DECEDENT);
    const res = await api.transaction.PATCH("/cases/{id}", {
      params: { path: { id: d.id! }, header: { "If-Match": String(d.version) } },
      body: { parties: [{ role: "heir", party_kind: "citizen", national_id: "092012345133", share_pct: 100 }] },
    });
    expect(res.response.status).toBe(200);
    const fresh = await reload(d.id!);
    expect(fresh.parties?.map((p) => [p.role, p.is_me])).toEqual([
      ["decedent", false],
      ["heir", true],
      ["heir", false],
    ]);
  });

  it("dòng decedent gửi kèm trường: 400 decedent_managed_by_system; dòng người khai đổi vai: 400 immutable; câu báo riêng", async () => {
    const d = await draft("inheritance", "119-GL-2018", DECEDENT);
    const me = d.parties!.find((p) => p.is_me)!;
    const decedent = d.parties!.find((p) => p.role === "decedent")!;
    const header = { "If-Match": String(d.version) };
    const dec = await api.transaction.PATCH("/cases/{id}", {
      params: { path: { id: d.id! }, header },
      body: { parties: [{ id: decedent.id, role: "decedent", party_kind: "citizen", relation_to_subject: "Cha" }] },
    });
    expect(dec.response.status).toBe(400);
    expect(dec.error?.error.details?.[0]?.issue).toBe("decedent_managed_by_system");
    const imm = await api.transaction.PATCH("/cases/{id}", {
      params: { path: { id: d.id! }, header },
      body: { parties: [{ id: me.id, role: "heir", party_kind: "citizen", tax_code: "0312345678" }] },
    });
    expect(imm.response.status).toBe(400);
    expect(imm.error?.error.details?.[0]?.issue).toBe("immutable");
    expect(savePartyErrorText(new ApiError(400, "x", "VALIDATION_FAILED", undefined, [{ field: "parties[0]", issue: "decedent_managed_by_system" }]))).toMatch(
      /Thông tin người để lại di sản do hệ thống lấy/,
    );
    expect(savePartyErrorText(new ApiError(400, "x", "VALIDATION_FAILED", undefined, [{ field: "parties[0]", issue: "immutable" }]))).toMatch(
      /Không đổi được người, vai hoặc số định danh/,
    );
  });

  it("người thừa kế gọi allowed-case-types của thửa di sản: 403 (QT-ATC6)", async () => {
    const res = await api.transaction.GET("/me/parcels/{parcel_code}/allowed-case-types", { params: { path: { parcel_code: "119-GL-2018" } } });
    expect(res.response.status).toBe(403);
  });

  it("PATCH thiếu dòng bên nhận thế chấp đang được tham chiếu: 400 party_referenced, hiện câu riêng", async () => {
    const d = await draft("mortgage", "032-GL-2025");
    await unwrap(
      api.transaction.PATCH("/cases/{id}", {
        params: { path: { id: d.id! }, header: { "If-Match": String(d.version) } },
        body: { parties: [{ role: "mortgagee", party_kind: "organization", full_name: "Ngân hàng giả lập", tax_code: "0312345678" }] },
      }),
    );
    const withBank = await reload(d.id!);
    const bank = withBank.parties!.find((p) => p.role === "mortgagee")!;
    await unwrap(
      api.transaction.PUT("/cases/{id}/mortgage-detail", {
        params: { path: { id: d.id! }, header: { "If-Match": String(withBank.version) } },
        body: { mortgagee_party_id: bank.id!, credit_institution_name: "Ngân hàng giả lập", secured_amount_vnd: 1_000_000_000, term_from: "2027-01-01", term_to: "2030-01-01" },
      }),
    );
    const fresh = await reload(d.id!);
    const res = await api.transaction.PATCH("/cases/{id}", {
      params: { path: { id: d.id! }, header: { "If-Match": String(fresh.version) } },
      body: { parties: [] },
    });
    expect(res.response.status).toBe(400);
    expect(res.error?.error.details?.[0]?.issue).toBe("party_referenced");
    const err = new ApiError(400, "x", "VALIDATION_FAILED", undefined, [{ field: "parties", issue: "party_referenced" }]);
    expect(isPartyReferenced(err)).toBe(true);
    expect(savePartyErrorText(err)).toMatch(/Không bỏ được bên đang được hồ sơ tham chiếu/);
  });

  it("gửi hồ sơ lệch tổng: hiện đúng câu lỗi máy chủ (422 CASE_INHERITANCE_SHARE_INVALID), hồ sơ giữ nháp", async () => {
    const d = await draft("inheritance", "119-GL-2018", DECEDENT);
    const me = d.parties!.find((p) => p.is_me)!;
    const decedent = d.parties!.find((p) => p.role === "decedent")!;
    await unwrap(
      api.transaction.PATCH("/cases/{id}", {
        params: { path: { id: d.id! }, header: { "If-Match": String(d.version) } },
        body: {
          parties: [
            { id: decedent.id, role: "decedent", party_kind: "citizen" },
            { id: me.id, role: "heir", party_kind: "citizen", share_pct: 60 },
            { role: "heir", party_kind: "citizen", national_id: "092012345628", share_pct: 30 },
          ],
        },
      }),
    );
    const fresh = await reload(d.id!);
    await unwrap(
      api.transaction.PUT("/cases/{id}/inheritance-detail", {
        params: { path: { id: d.id! }, header: { "If-Match": String(fresh.version) } },
        body: { decedent_party_id: decedent.id!, basis: "law", share_mode: "percentage" },
      }),
    );
    renderWithClient(<CaseSubmitSigning detail={await reload(d.id!)} onBack={() => undefined} />);
    fireEvent.click(screen.getByLabelText(/Tôi cam đoan/));
    fireEvent.click(screen.getByRole("button", { name: /Ký số và gửi hồ sơ/ }));
    expect(await screen.findByText(/Tổng phần nhận thừa kế của các bên chưa đúng\. Hồ sơ vẫn là hồ sơ nháp\./, undefined, WAIT)).toBeInTheDocument();
  });
});

describe("C-18 thông tin thế chấp", () => {
  it("bên nhận thế chấp là tổ chức kèm tên; giữ người khai bằng id; PUT với chi nhánh, mục đích vay, If-Match là version hồ sơ", async () => {
    const d = await draft("mortgage", "032-GL-2025");
    const me = d.parties!.find((p) => p.is_me)!;
    const patches = captureBodies((u, m) => m === "PATCH" && u.pathname.endsWith(`/cases/${d.id}`));
    const putHeaders: string[] = [];
    const puts: Promise<unknown>[] = [];
    server.events.on("request:start", ({ request }) => {
      if (request.method === "PUT" && request.url.endsWith("/mortgage-detail")) {
        putHeaders.push(request.headers.get("If-Match") ?? "");
        puts.push(request.clone().json());
      }
    });
    renderWithClient(<Live id={d.id!} form="mortgage" />);
    fireEvent.change(await screen.findByLabelText(/^Tổ chức tín dụng/, undefined, WAIT), { target: { value: "Ngân hàng giả lập" } });
    fireEvent.change(screen.getByLabelText(/Chi nhánh, phòng giao dịch/), { target: { value: "Chi nhánh Cần Thơ (giả lập)" } });
    fireEvent.change(screen.getByLabelText(/Mã số doanh nghiệp của bên nhận thế chấp/), { target: { value: "1801234567" } });
    fireEvent.change(screen.getByLabelText(/Số tiền vay được bảo đảm/), { target: { value: "1.500.000.000" } });
    fireEvent.change(screen.getByLabelText(/Thời hạn thế chấp từ ngày/), { target: { value: "2027-02-01" } });
    fireEvent.change(screen.getByLabelText(/^Đến ngày/), { target: { value: "2032-01-31" } });
    fireEvent.click(screen.getByRole("radio", { name: "Xây dựng, sửa chữa nhà ở" }));
    fireEvent.click(screen.getByRole("radio", { name: /Một phần thửa đất/ }));
    fireEvent.change(screen.getByLabelText(/Diện tích phần thế chấp/), { target: { value: "180" } });
    fireEvent.change(screen.getByLabelText(/Vị trí, ranh giới phần thế chấp/), { target: { value: "Phần phía sau, giáp hẻm (giả lập)" } });
    fireEvent.click(screen.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }));
    expect(await screen.findByRole("button", { name: /Tiếp tục — Giấy tờ kèm theo/ }, WAIT)).toBeInTheDocument();
    expect(await patches[0]).toMatchObject({
      is_partial: true,
      partial_area_m2: 180,
      parties: [
        { id: me.id, role: "mortgagor", party_kind: "citizen" },
        { role: "mortgagee", party_kind: "organization", full_name: "Ngân hàng giả lập", tax_code: "1801234567" },
      ],
    });
    expect(await puts[0]).toMatchObject({
      credit_institution_name: "Ngân hàng giả lập",
      credit_institution_code: null,
      credit_institution_branch: "Chi nhánh Cần Thơ (giả lập)",
      loan_purpose: "housing",
      secured_amount_vnd: 1_500_000_000,
      term_to: "2032-01-31",
    });
    expect(putHeaders[0]).toBe(String((d.version ?? 1) + 1));
  });

  it("phí chưa có số tạm tính: ghi bằng chữ, không hiện 0", async () => {
    setMockFeeEstimateEmpty(true);
    try {
      const d = await draft("mortgage", "032-GL-2025");
      renderWithClient(<FeeEstimate caseId={d.id!} caseType="mortgage" />);
      expect(await screen.findByText(/chưa có số tạm tính trên sàn/, undefined, WAIT)).toBeInTheDocument();
      expect(screen.getAllByText("Không phát sinh")).toHaveLength(2);
      expect(screen.queryByText(/^0 ?đ/)).toBeNull();
    } finally {
      setMockFeeEstimateEmpty(false);
    }
  });

  it("phí tạm tính theo BR-090: phí đăng ký thế chấp và phí thẩm định, bên thế chấp nộp, số giả lập có ghi chú", async () => {
    const d = await draft("mortgage", "032-GL-2025");
    renderWithClient(<FeeEstimate caseId={d.id!} caseType="mortgage" />);
    expect(await screen.findByText("Phí đăng ký thế chấp", undefined, WAIT)).toBeInTheDocument();
    expect(screen.getByText(/Mức phí đang chờ nghị quyết/)).toBeInTheDocument();
  });
});

describe("C-20 thông tin cho thuê", () => {
  it("chặn ngay ở bước khai khi thời hạn thuê vượt thời hạn sử dụng đất; bên thuê tổ chức kèm người đại diện, trụ sở, mục đích sử dụng", async () => {
    const d = await draft("lease", "205-GL-2019", { is_partial: true, partial_area_m2: 1000, partial_description: "Phần phía Bắc (giả lập)" });
    const patches = captureBodies((u, m) => m === "PATCH" && u.pathname.endsWith(`/cases/${d.id}`));
    const puts = captureBodies((u, m) => m === "PUT" && u.pathname.endsWith("/lease-detail"));
    renderWithClient(<Live id={d.id!} form="lease" />);
    expect(await screen.findByText(/Không chọn được vì thửa đang có phần đã thế chấp/, undefined, WAIT)).toBeInTheDocument();
    expect(await screen.findByText(/Hợp đồng đến 31\/12\/2028/, undefined, WAIT)).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText(/Tên tổ chức thuê/), { target: { value: "Hợp tác xã giả lập" } });
    fireEvent.change(screen.getByLabelText(/^Mã số doanh nghiệp/), { target: { value: "1801234542" } });
    fireEvent.change(screen.getByLabelText(/Người đại diện theo pháp luật/), { target: { value: "Người đại diện giả lập" } });
    fireEvent.change(screen.getByLabelText(/Địa chỉ trụ sở/), { target: { value: "Xã Phong Điền (giả lập)" } });
    fireEvent.change(screen.getByLabelText(/Thuê từ ngày/), { target: { value: "2027-02-01" } });
    fireEvent.change(screen.getByLabelText(/^Đến ngày/), { target: { value: "2045-01-31" } });
    fireEvent.change(screen.getByLabelText(/Giá thuê/), { target: { value: "28800000" } });
    fireEvent.change(screen.getByLabelText(/Mục đích sử dụng đất trong thời gian thuê/), { target: { value: "Trồng cây ăn trái (giả lập)" } });
    fireEvent.click(screen.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }));
    expect(await screen.findByText(/vượt thời hạn sử dụng đất còn lại của thửa \(đến 15\/10\/2043\)/)).toBeInTheDocument();
    expect(puts).toHaveLength(0);
    fireEvent.change(screen.getByLabelText(/^Đến ngày/), { target: { value: "2032-01-31" } });
    fireEvent.click(screen.getByRole("button", { name: "Lưu nháp và kiểm tra điều kiện" }));
    expect(await screen.findByRole("button", { name: /Tiếp tục — Giấy tờ kèm theo/ }, WAIT)).toBeInTheDocument();
    const patch = (await patches[0]) as { parties: Record<string, unknown>[] };
    expect(patch.parties[1]).toMatchObject({
      role: "lessee",
      party_kind: "organization",
      full_name: "Hợp tác xã giả lập",
      tax_code: "1801234542",
      representative_name: "Người đại diện giả lập",
      head_office_address: "Xã Phong Điền (giả lập)",
    });
    expect(await puts[0]).toMatchObject({ rent_amount_vnd: 28_800_000, rent_cycle: "yearly", lease_to: "2032-01-31", sublease_allowed: false, land_use_purpose: "Trồng cây ăn trái (giả lập)" });
  });

  it("đổi người thuê cá nhân: thêm dòng mới, PUT trỏ dòng mới, rồi PATCH bỏ dòng cũ (QT-C9f)", async () => {
    const saved: CaseParty[] = [
      { id: "me", role: "lessor", party_kind: "citizen", is_me: true },
      { id: "old", role: "lessee", party_kind: "citizen" },
    ];
    const plan = counterPartyPlan(saved, "lessee", { role: "lessee", party_kind: "citizen", national_id: "092012345133" }, saved[1]!, false);
    expect(plan).toEqual({
      parties: [
        { id: "me", role: "lessor", party_kind: "citizen" },
        { id: "old", role: "lessee", party_kind: "citizen" },
        { role: "lessee", party_kind: "citizen", national_id: "092012345133" },
      ],
      pruneId: "old",
    });
    const after: CaseParty[] = [...saved, { id: "new", role: "lessee", party_kind: "citizen" }];
    expect(counterPartyId(after, "lessee", "old")).toBe("new");
    expect(pruneParties(after, "old").map((p) => p.id)).toEqual(["me", "new"]);
  });
});
