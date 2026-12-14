"use client";

// Lưu bước 2 của C-18..C-20: PATCH hồ sơ (phạm vi một phần, bên tham gia) → đọc lại hồ sơ để lấy id bên tham gia
// → PUT bảng chi tiết theo hình thức → kiểm sơ bộ Điều 55. Mỗi bước dừng ngay khi máy chủ trả lỗi; lỗi hiện nguyên câu.
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";

type Detail = components["schemas"]["CitizenCaseDetail"];
type PatchBody = components["schemas"]["CasePatchRequest"];
type MortgageDetail = components["schemas"]["CaseMortgageDetail"];
type LeaseDetail = components["schemas"]["CaseLeaseDetail"];
type InheritanceDetail = components["schemas"]["CaseInheritanceDetail"];

export type DetailPut =
  | { kind: "mortgage"; build: (fresh: Detail) => MortgageDetail }
  | { kind: "lease"; build: (fresh: Detail) => LeaseDetail }
  | { kind: "inheritance"; build: (fresh: Detail) => InheritanceDetail };

export interface SaveInput {
  patch: PatchBody | null;
  detail: DetailPut;
}

/**
 * If-Match của *-detail: version của bảng chi tiết nếu đã có, chưa có thì version hồ sơ vừa đọc.
 * CẦN CHỐT: T3.5-DETAIL-IF-MATCH — OpenAPI chỉ ghi "version của bản ghi".
 */
function detailIfMatch(fresh: Detail, kind: DetailPut["kind"]): string {
  const existing = kind === "mortgage" ? fresh.mortgage_detail : kind === "lease" ? fresh.lease_detail : fresh.inheritance_detail;
  return String(existing?.version ?? fresh.version ?? "");
}

async function putDetail(caseId: string, d: DetailPut, fresh: Detail): Promise<void> {
  const params = { path: { id: caseId }, header: { "If-Match": detailIfMatch(fresh, d.kind) } };
  if (d.kind === "mortgage") await unwrap(api.transaction.PUT("/cases/{id}/mortgage-detail", { params, body: d.build(fresh) }));
  else if (d.kind === "lease") await unwrap(api.transaction.PUT("/cases/{id}/lease-detail", { params, body: d.build(fresh) }));
  else await unwrap(api.transaction.PUT("/cases/{id}/inheritance-detail", { params, body: d.build(fresh) }));
}

export function useDraftSave(detail: Detail) {
  const client = useQueryClient();
  const caseId = detail.id ?? "";
  const precheck = useMutation({
    mutationFn: () => unwrap(api.transaction.POST("/cases/{id}/precheck", { params: { path: { id: caseId } } })),
  });
  const save = useMutation({
    mutationFn: async (input: SaveInput) => {
      if (input.patch) {
        await unwrap(
          api.transaction.PATCH("/cases/{id}", {
            params: { path: { id: caseId }, header: { "If-Match": String(detail.version ?? "") } },
            body: input.patch,
          }),
        );
      }
      const fresh = (await unwrap(api.transaction.GET("/cases/{id}", { params: { path: { id: caseId } } }))).data;
      if (!fresh) throw new Error("missing case");
      await putDetail(caseId, input.detail, fresh);
    },
    onSettled: () => void client.invalidateQueries({ queryKey: ["case", caseId] }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: ["fee-estimate", caseId] });
      precheck.mutate();
    },
  });
  return { save, precheck };
}
