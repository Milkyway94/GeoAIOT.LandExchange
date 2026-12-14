"use client";

// Lưu bước 2 của C-18..C-20: PATCH hồ sơ (phạm vi một phần, bên tham gia) → đọc lại hồ sơ để lấy id bên tham gia
// → PUT bảng chi tiết theo hình thức → (nếu đổi bên đối ứng) PATCH bỏ dòng cũ → kiểm sơ bộ Điều 55. Mỗi bước dừng ngay
// khi máy chủ trả lỗi; lỗi hiện nguyên câu (riêng 400 party_referenced có câu riêng, QT-C9f).
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { pruneParties } from "./parties";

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
  /** id dòng bên đối ứng cũ phải bỏ sau khi *-detail đã trỏ sang dòng mới (parties.counterPartyPlan). */
  pruneId?: string | null;
}

export interface SaveResult {
  /** meta.ignored_fields của PUT *-detail (QT-MD5): trường chỉ đọc máy chủ đã bỏ qua. */
  ignoredFields: string[];
}

async function getFresh(caseId: string): Promise<Detail> {
  const fresh = (await unwrap(api.transaction.GET("/cases/{id}", { params: { path: { id: caseId } } }))).data;
  if (!fresh) throw new Error("missing case");
  return fresh;
}

/** If-Match của *-detail là version của hồ sơ, không phải của dòng chi tiết (QT-MD8). */
async function putDetail(caseId: string, d: DetailPut, fresh: Detail): Promise<string[]> {
  const params = { path: { id: caseId }, header: { "If-Match": String(fresh.version ?? "") } };
  const res =
    d.kind === "mortgage"
      ? await unwrap(api.transaction.PUT("/cases/{id}/mortgage-detail", { params, body: d.build(fresh) }))
      : d.kind === "lease"
        ? await unwrap(api.transaction.PUT("/cases/{id}/lease-detail", { params, body: d.build(fresh) }))
        : await unwrap(api.transaction.PUT("/cases/{id}/inheritance-detail", { params, body: d.build(fresh) }));
  return res.meta?.ignored_fields ?? [];
}

export function useDraftSave(detail: Detail) {
  const client = useQueryClient();
  const caseId = detail.id ?? "";
  const precheck = useMutation({
    mutationFn: () => unwrap(api.transaction.POST("/cases/{id}/precheck", { params: { path: { id: caseId } } })),
  });
  const save = useMutation({
    mutationFn: async (input: SaveInput): Promise<SaveResult> => {
      if (input.patch) {
        await unwrap(
          api.transaction.PATCH("/cases/{id}", {
            params: { path: { id: caseId }, header: { "If-Match": String(detail.version ?? "") } },
            body: input.patch,
          }),
        );
      }
      const ignoredFields = await putDetail(caseId, input.detail, await getFresh(caseId));
      if (input.pruneId) {
        const after = await getFresh(caseId);
        await unwrap(
          api.transaction.PATCH("/cases/{id}", {
            params: { path: { id: caseId }, header: { "If-Match": String(after.version ?? "") } },
            body: { parties: pruneParties(after.parties, input.pruneId) },
          }),
        );
      }
      return { ignoredFields };
    },
    onSettled: () => void client.invalidateQueries({ queryKey: ["case", caseId] }),
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: ["fee-estimate", caseId] });
      precheck.mutate();
    },
  });
  return { save, precheck };
}
