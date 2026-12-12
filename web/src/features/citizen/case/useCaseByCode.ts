"use client";

import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const PAGE_SIZE = 100;
const MAX_PAGES = 10;

/**
 * Route giao diện là /ho-so/:case_code (docs/07 C-10) nhưng GET /cases/{id} nhận UUID.
 * CẦN CHỐT: T2.8-CASE-CODE — hợp đồng chưa có cách tra hồ sơ theo mã; tạm dò trong GET /cases của chính công dân
 * (tối đa MAX_PAGES trang). Không tìm thấy thì coi như 404 (docs/06 mục 7.1: không tiết lộ hồ sơ có tồn tại).
 */
export async function resolveCaseId(codeOrId: string): Promise<string> {
  if (UUID.test(codeOrId)) return codeOrId;
  for (let page = 1; page <= MAX_PAGES; page += 1) {
    const body = await unwrap(api.transaction.GET("/cases", { params: { query: { page, page_size: PAGE_SIZE } } }));
    const hit = (body.data ?? []).find((c) => c.case_code === codeOrId);
    if (hit?.id) return hit.id;
    if (page >= (body.meta?.total_pages ?? 1)) break;
  }
  throw new ApiError(404, "Không tìm thấy hồ sơ.", "NOT_FOUND");
}

export function useCaseId(codeOrId: string) {
  return useQuery({ queryKey: ["case-id", codeOrId], queryFn: () => resolveCaseId(codeOrId), staleTime: Infinity });
}
