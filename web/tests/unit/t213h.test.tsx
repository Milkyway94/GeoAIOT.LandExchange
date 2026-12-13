// T2.13h theo hợp đồng T2.C13: If-Match cho PATCH verification (QT-VD1), Idempotency-Key cho /receive (QT-RC1),
// status_reason signer_identity_unverifiable (QT-SR10), kiểm bổ sung thứ năm chỉ đi qua /approve (QT-V55-6).
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { fireEvent, render, screen, within } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "@/api/errors";
import { CaseDetailPage } from "@/features/admin/cases/CaseDetailPage";
import { conclusionErrorText, nextIdempotencyKey, versionFromEtag } from "@/features/admin/common/decisions";
import { ConcludeDialog } from "@/features/admin/verify/ConcludeDialog";
import { VerifyPage } from "@/features/admin/verify/VerifyPage";
import { outcomeOf, rejectedKind, signingFailureText, type SigningRequest } from "@/features/signing/remoteSigning";
import { MOCK_ADMIN_CASES, mockVerification } from "@/mocks/fixtures-admin";
import { server } from "@/mocks/node";
import { BASE, envelope } from "@/mocks/respond";
import { setMockScenarioFromSearch, setMockSigningOutcome } from "@/mocks/scenario";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/admin",
  useSearchParams: () => new URLSearchParams(""),
}));

beforeEach(() => {
  vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled");
});

afterEach(() => {
  server.events.removeAllListeners();
});

const WAIT = { timeout: 6000 };
/** Gốc API cho các lời gọi fetch trực tiếp tới MSW (BASE của handler là mẫu "*\/api/v1", không phải URL). */
const API = "/api/v1";
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const VERIFYING = MOCK_ADMIN_CASES[0]!;

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

function captureRequests(match: (url: URL, method: string) => boolean): Request[] {
  const seen: Request[] = [];
  server.events.on("request:start", ({ request }) => {
    if (match(new URL(request.url), request.method)) seen.push(request.clone());
  });
  return seen;
}

function patchConclusion(headers: Record<string, string>): Promise<Response> {
  return fetch(`${API}/admin/cases/${VERIFYING.id}/verification/no_dispute`, {
    method: "PATCH",
    headers: { "Content-Type": "application/json", ...headers },
    body: JSON.stringify({ result: "pass", data_source: "ward_committee", source_reference: "Văn bản giả lập số 1" }),
  });
}

describe("logic T2.13h", () => {
  it("versionFromEtag đọc \"<version>\", W/ và dạng không ngoặc; sai dạng thì null", () => {
    expect(versionFromEtag('"5"')).toBe(5);
    expect(versionFromEtag('W/"7"')).toBe(7);
    expect(versionFromEtag("8")).toBe(8);
    expect(versionFromEtag("abc")).toBeNull();
    expect(versionFromEtag(null)).toBeNull();
  });

  it("nextIdempotencyKey: lỗi mạng thì dùng lại khoá; bấm chủ động sau lỗi máy chủ hoặc lần đầu thì khoá mới", () => {
    const network = new ApiError(0, "x");
    expect(nextIdempotencyKey("k-1", network)).toBe("k-1");
    expect(nextIdempotencyKey("k-1", new ApiError(409, "x", "CONFLICT_STALE_VERSION"))).not.toBe("k-1");
    expect(nextIdempotencyKey("k-1", null)).toMatch(UUID);
    expect(nextIdempotencyKey(null, network)).toMatch(UUID);
  });

  it("409 khi kết luận: báo hồ sơ vừa thay đổi và đã tải lại", () => {
    expect(conclusionErrorText(new ApiError(409, "x", "CONFLICT_STALE_VERSION"))).toMatch(/vừa được thay đổi ở nơi khác.*đã được tải lại/);
  });

  it("status_reason signer_identity_unverifiable có câu riêng, khác provider_mismatch", () => {
    expect(rejectedKind("signer_identity_unverifiable")).toBe("identity_unverifiable");
    expect(rejectedKind("provider_mismatch")).toBe("provider_mismatch");
    const req = { status: "rejected", status_reason: "signer_identity_unverifiable" } as SigningRequest;
    expect(() => outcomeOf(req)).toThrow(expect.objectContaining({ kind: "identity_unverifiable" }));
    expect(signingFailureText("identity_unverifiable", "citizen")).toMatch(/không mang số định danh cá nhân/);
    expect(signingFailureText("provider_mismatch", "citizen")).not.toMatch(/số định danh/);
  });
});

describe("MSW theo hợp đồng T2.C13", () => {
  beforeEach(() => setMockScenarioFromSearch("?msw_role=verification_officer"));

  it("PATCH verification: thiếu If-Match 400 required, sai dạng 400 invalid_format, lệch 409, đúng thì ETag version mới", async () => {
    const missing = await patchConclusion({});
    expect(missing.status).toBe(400);
    expect((await missing.json()).error.details).toEqual([{ field: "If-Match", issue: "required" }]);
    const bad = await patchConclusion({ "If-Match": '"abc"' });
    expect(bad.status).toBe(400);
    expect((await bad.json()).error.details).toEqual([{ field: "If-Match", issue: "invalid_format" }]);
    const stale = await patchConclusion({ "If-Match": String((VERIFYING.version ?? 0) - 1) });
    expect(stale.status).toBe(409);
    expect((await stale.json()).error.code).toBe("CONFLICT_STALE_VERSION");
    const ok = await patchConclusion({ "If-Match": `"${VERIFYING.version}"` });
    expect(ok.status).toBe(200);
    expect(ok.headers.get("ETag")).toBe(`"${(VERIFYING.version ?? 0) + 1}"`);
    const again = await patchConclusion({ "If-Match": String(VERIFYING.version) });
    expect(again.status).toBe(409);
  });

  it("receive: cùng khoá cùng thân phát lại kèm Idempotent-Replay; cùng khoá khác thân 409 IDEMPOTENCY_KEY_REUSED; không khoá vẫn được", async () => {
    setMockScenarioFromSearch("?msw_role=receiving_officer");
    const url = `${API}/admin/cases/${MOCK_ADMIN_CASES[5]!.id}/receive`;
    const first = await fetch(url, { method: "POST", headers: { "If-Match": "1", "Idempotency-Key": "k-receive-1" } });
    expect(first.status).toBe(200);
    const replay = await fetch(url, { method: "POST", headers: { "If-Match": "1", "Idempotency-Key": "k-receive-1" } });
    expect(replay.status).toBe(200);
    expect(replay.headers.get("Idempotent-Replay")).toBe("true");
    expect((await replay.json()).data).toEqual((await first.json()).data);
    const reused = await fetch(url, { method: "POST", headers: { "If-Match": "1", "Idempotency-Key": "k-receive-1" }, body: '{"note":"khác"}' });
    expect((await reused.json()).error.code).toBe("IDEMPOTENCY_KEY_REUSED");
    const noKey = await fetch(`${API}/admin/cases/${MOCK_ADMIN_CASES[5]!.id}/receive`, { method: "POST", headers: { "If-Match": "2" } });
    expect(noKey.status).toBe(422);
  });

  it("?msw_sign=signer_unverifiable: yêu cầu ký kết thúc rejected với status_reason signer_identity_unverifiable", async () => {
    setMockSigningOutcome("signer_unverifiable");
    const created = await fetch(`${API}/signing-requests`, {
      method: "POST",
      headers: { "Content-Type": "application/json", "Idempotency-Key": "k-sign-1" },
      body: JSON.stringify({
        signed_object: { action_code: "case.submit", target_type: "transaction_case", target_id: VERIFYING.id, target_version: null, body: {} },
        display_text: "Gửi hồ sơ giả lập",
      }),
    });
    const id = ((await created.json()) as { data: { id: string } }).data.id;
    const polled = (await (await fetch(`${API}/signing-requests/${id}`)).json()) as { data: SigningRequest };
    expect(polled.data).toMatchObject({ status: "rejected", status_reason: "signer_identity_unverifiable" });
  });
});

describe("A-04 kết luận với If-Match (QT-VD1)", () => {
  beforeEach(() => setMockScenarioFromSearch("?msw_role=verification_officer"));

  async function conclude(reference: string) {
    fireEvent.click(await screen.findByRole("button", { name: "Kết luận khoản 2 Điều 55" }, WAIT));
    const dialog = await screen.findByRole("dialog");
    fireEvent.change(within(dialog).getByLabelText(/Căn cứ đã tra cứu/), { target: { value: reference } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi kết luận" }));
    return dialog;
  }

  it("hai lần kết luận liên tiếp: lần sau dùng version mới từ ETag, không 409; duyệt cũng dùng version mới", async () => {
    // Bảng kiểm tĩnh để khoản 2 vẫn còn chờ sau lần kết luận đầu (kết luận lại theo BR-015).
    server.use(http.get(`${BASE}/admin/cases/:id/verification`, ({ params }) => HttpResponse.json({ data: mockVerification(String(params.id)) })));
    const patches = captureRequests((u, m) => m === "PATCH" && u.pathname.includes("/verification/"));
    renderWithClient(<VerifyPage caseCode={VERIFYING.case_code!} />);
    await conclude("Văn bản xác nhận giả lập số 1");
    expect(await screen.findByText(/Đã ghi kết luận khoản 2 Điều 55/, undefined, WAIT)).toBeInTheDocument();
    await conclude("Văn bản xác nhận giả lập số 2");
    await vi.waitFor(() => expect(patches).toHaveLength(2), WAIT);
    expect(await screen.findByText(/Đã ghi kết luận khoản 2 Điều 55/, undefined, WAIT)).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).toBeNull();
    expect(patches.map((p) => p.headers.get("If-Match"))).toEqual([String(VERIFYING.version), String((VERIFYING.version ?? 0) + 1)]);
  });

  it("kết luận xong rồi duyệt: If-Match của /approve là version sau kết luận; kiểm bổ sung thứ năm chỉ đi trong /approve", async () => {
    const patches = captureRequests((u, m) => m === "PATCH" && u.pathname.includes("/verification/"));
    const approves = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/approve"));
    renderWithClient(<VerifyPage caseCode={VERIFYING.case_code!} />);
    await conclude("Văn bản xác nhận giả lập số 1");
    expect(await screen.findByText("4/4 đạt", undefined, WAIT)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Kết luận kiểm bổ sung Không bị hạn chế quyền" }));
    const supp = await screen.findByRole("dialog");
    fireEvent.change(within(supp).getByLabelText(/Căn cứ đã tra cứu/), { target: { value: "Tra cứu lớp quy hoạch giả lập" } });
    fireEvent.click(within(supp).getByRole("button", { name: "Lưu kết luận để duyệt" }));
    const approve = screen.getByRole("button", { name: "Duyệt hồ sơ" });
    await vi.waitFor(() => expect(approve).toBeEnabled(), WAIT);
    fireEvent.click(approve);
    const dialog = await screen.findByRole("dialog");
    fireEvent.click(within(dialog).getByRole("button", { name: /Ký số và duyệt hồ sơ/ }));
    expect(await screen.findByText(`Đã duyệt hồ sơ ${VERIFYING.case_code}`, undefined, WAIT)).toBeInTheDocument();
    expect(patches).toHaveLength(1);
    expect(patches.some((p) => p.url.includes("no_right_restriction"))).toBe(false);
    expect(approves[0]!.headers.get("If-Match")).toBe(String((VERIFYING.version ?? 0) + 1));
    const body = (await approves[0]!.json()) as { supplementary_check_results: Record<string, unknown>[] };
    expect(body.supplementary_check_results[0]).toMatchObject({ result: "pass", source_reference: "Tra cứu lớp quy hoạch giả lập" });
  });

  it("409 CONFLICT_STALE_VERSION: báo hồ sơ vừa thay đổi, tải lại hồ sơ, giữ hộp thoại và dữ liệu đã nhập", async () => {
    server.use(http.patch(`${BASE}/admin/cases/:id/verification/:code`, () => envelope(409, "CONFLICT_STALE_VERSION", "x"), { once: true }));
    const detailGets = captureRequests((u, m) => m === "GET" && u.pathname.endsWith(`/admin/cases/${VERIFYING.id}`));
    renderWithClient(<VerifyPage caseCode={VERIFYING.case_code!} />);
    const dialog = await conclude("Văn bản xác nhận giả lập số 3");
    expect(await within(dialog).findByText(/Hồ sơ vừa được thay đổi ở nơi khác/, undefined, WAIT)).toBeInTheDocument();
    await vi.waitFor(() => expect(detailGets.length).toBeGreaterThanOrEqual(2), WAIT);
    expect(within(dialog).getByLabelText(/Căn cứ đã tra cứu/)).toHaveValue("Văn bản xác nhận giả lập số 3");
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi kết luận" }));
    expect(await screen.findByText(/Đã ghi kết luận khoản 2 Điều 55/, undefined, WAIT)).toBeInTheDocument();
  });

  it("chưa đọc được version hồ sơ: không gửi PATCH thiếu If-Match", async () => {
    const patches = captureRequests((u, m) => m === "PATCH" && u.pathname.includes("/verification/"));
    renderWithClient(
      <ConcludeDialog
        caseId={VERIFYING.id!}
        caseCode={VERIFYING.case_code!}
        caseVersion={undefined}
        target={{ kind: "condition", code: "no_dispute", clause: 2, dataSource: undefined }}
        onClose={() => undefined}
        onDone={() => undefined}
      />,
    );
    const dialog = await screen.findByRole("dialog");
    fireEvent.change(within(dialog).getByLabelText(/Căn cứ đã tra cứu/), { target: { value: "Văn bản giả lập số 4" } });
    fireEvent.click(within(dialog).getByRole("button", { name: "Ghi kết luận" }));
    expect(await within(dialog).findByText(/Hồ sơ vừa được thay đổi ở nơi khác/, undefined, WAIT)).toBeInTheDocument();
    expect(patches).toHaveLength(0);
  });
});

describe("A-03 tiếp nhận với Idempotency-Key (QT-RC1)", () => {
  beforeEach(() => setMockScenarioFromSearch("?msw_role=receiving_officer"));
  const SUBMITTED = "GL-HS-2026-0006";

  it("mất kết nối: tự thử lại với cùng khoá rồi thành công", async () => {
    server.use(http.post(`${BASE}/admin/cases/:id/receive`, () => HttpResponse.error(), { once: true }));
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/receive"));
    renderWithClient(<CaseDetailPage caseCode={SUBMITTED} />);
    fireEvent.click(await screen.findByRole("button", { name: "Tiếp nhận hồ sơ" }, WAIT));
    expect(await screen.findByText(`Đã tiếp nhận hồ sơ ${SUBMITTED}`, undefined, WAIT)).toBeInTheDocument();
    expect(seen).toHaveLength(2);
    const keys = seen.map((r) => r.headers.get("Idempotency-Key"));
    expect(keys[0]).toMatch(UUID);
    expect(keys[1]).toBe(keys[0]);
  });

  it("mỗi lần bấm chủ động sau lỗi máy chủ là một khoá mới", async () => {
    server.use(http.post(`${BASE}/admin/cases/:id/receive`, () => envelope(409, "CONFLICT_STALE_VERSION", "x"), { once: true }));
    const seen = captureRequests((u, m) => m === "POST" && u.pathname.endsWith("/receive"));
    renderWithClient(<CaseDetailPage caseCode={SUBMITTED} />);
    fireEvent.click(await screen.findByRole("button", { name: "Tiếp nhận hồ sơ" }, WAIT));
    expect(await screen.findByText(/Hồ sơ vừa được thay đổi ở nơi khác/, undefined, WAIT)).toBeInTheDocument();
    fireEvent.click(screen.getByRole("button", { name: "Tiếp nhận hồ sơ" }));
    expect(await screen.findByText(`Đã tiếp nhận hồ sơ ${SUBMITTED}`, undefined, WAIT)).toBeInTheDocument();
    expect(seen).toHaveLength(2);
    expect(seen[0]!.headers.get("Idempotency-Key")).toMatch(UUID);
    expect(seen[1]!.headers.get("Idempotency-Key")).toMatch(UUID);
    expect(seen[1]!.headers.get("Idempotency-Key")).not.toBe(seen[0]!.headers.get("Idempotency-Key"));
  });
});
