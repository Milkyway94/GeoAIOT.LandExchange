// T3.12 — web theo hợp đồng T3.C3: kỳ trả sáu tháng (C-20), 403 allowed-case-types (QT-ATC6), 422 same_as_current (QT-F15a).
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { render, screen, within } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import type { ReactElement } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { api } from "@/api/client";
import { ApiError } from "@/api/errors";
import { registrationErrorText } from "@/features/admin/cases/registration";
import { CITIZEN_FORBIDDEN_REASON } from "@/features/citizen/shared/CitizenBlock";
import { TypeSelectPage } from "@/features/citizen/submit-types/TypeSelectPage";
import { RENT_CYCLE_LABEL } from "@/features/citizen/submit-types/typeView";
import { MOCK_ADMIN_CASES, MOCK_CURRENT_CERTIFICATE_ID } from "@/mocks/fixtures-admin";
import { server } from "@/mocks/node";
import { BASE } from "@/mocks/respond";

vi.mock("next/navigation", () => ({
  useRouter: () => ({ replace: vi.fn(), push: vi.fn() }),
  usePathname: () => "/ho-so/chon-hinh-thuc",
  useSearchParams: () => new URLSearchParams(""),
}));

const WAIT = { timeout: 6000 };

beforeEach(() => vi.stubEnv("NEXT_PUBLIC_API_MOCKING", "enabled"));
afterEach(() => server.events.removeAllListeners());

function renderWithClient(ui: ReactElement) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

describe("C-20 kỳ trả tiền thuê", () => {
  it("có kỳ sáu tháng (semiannual) theo artboard, thứ tự năm → sáu tháng → ba tháng", () => {
    expect(RENT_CYCLE_LABEL.semiannual).toBe("Sáu tháng một lần");
    expect(Object.keys(RENT_CYCLE_LABEL)).toEqual(["yearly", "semiannual", "quarterly", "monthly", "lump_sum"]);
  });
});

describe("C-17 allowed-case-types trả 403 (QT-ATC6)", () => {
  it("mọi thẻ hiện câu chung không có quyền và khoá nút khai hồ sơ", async () => {
    server.use(
      http.get(`${BASE}/me/parcels/:code/allowed-case-types`, () =>
        HttpResponse.json(
          { error: { code: "PERMISSION_DENIED", message: "Không có quyền", request_id: "x", occurred_at: "2026-12-14T00:00:00+07:00" } },
          { status: 403 },
        ),
      ),
    );
    renderWithClient(<TypeSelectPage />);
    const card = await screen.findByRole("article", { name: "Thế chấp" }, WAIT);
    expect(await within(card).findByText(new RegExp(CITIZEN_FORBIDDEN_REASON.slice(0, 40)), undefined, WAIT)).toBeInTheDocument();
    expect(within(card).queryByRole("link", { name: "Khai hồ sơ thế chấp" })).toBeNull();
  });
});

describe("A-03 hoàn tất đăng ký: Giấy chứng nhận trùng giấy lúc lập hồ sơ (QT-F15a)", () => {
  it("giả lập trả 422 same_as_current; giao diện hiện câu riêng", async () => {
    const summary = MOCK_ADMIN_CASES.find((c) => c.case_code === "GL-HS-2026-0007")!;
    const id = summary.id!;
    const start = await api.transaction.POST("/admin/cases/{id}/start-registration", {
      params: { path: { id }, header: { "If-Match": String(summary.version), "Idempotency-Key": crypto.randomUUID() } },
      body: {},
    });
    expect(start.response.status).toBe(200);
    const res = await api.transaction.POST("/admin/cases/{id}/complete-registration", {
      params: { path: { id }, header: { "If-Match": String(start.data?.data?.version), "Idempotency-Key": crypto.randomUUID() } },
      body: { new_certificate_id: MOCK_CURRENT_CERTIFICATE_ID } as never,
    });
    expect(res.response.status).toBe(422);
    expect(res.error?.error.details?.[0]).toMatchObject({ field: "new_certificate_id", issue: "same_as_current" });
    const err = new ApiError(422, "x", "CASE_INVALID_TRANSITION", undefined, [{ field: "new_certificate_id", issue: "same_as_current" }]);
    expect(registrationErrorText(err)).toMatch(/Giấy chứng nhận đang có lúc lập hồ sơ/);
  });
});
