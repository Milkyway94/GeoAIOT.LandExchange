import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/**
 * Route là /ho-so/:case_code (docs/07 C-10) còn GET /cases/{id} nhận UUID: tra bằng GET /cases?case_code= trong phạm vi
 * hồ sơ của công dân. Không có thì 404 (docs/06 mục 7.1: không tiết lộ hồ sơ có tồn tại).
 */
export async function resolveCaseId(codeOrId: string): Promise<string> {
  if (UUID.test(codeOrId)) return codeOrId;
  const body = await unwrap(api.transaction.GET("/cases", { params: { query: { case_code: codeOrId, page_size: 1 } } }));
  const hit = (body.data ?? []).find((c) => c.case_code === codeOrId);
  if (hit?.id) return hit.id;
  throw new ApiError(404, "Không tìm thấy hồ sơ.", "NOT_FOUND");
}

/** Chi tiết hồ sơ theo mã hồ sơ. */
export function useCaseDetail(code: string, enabled: boolean) {
  return useQuery({
    queryKey: ["case", code],
    queryFn: async () => {
      const id = await resolveCaseId(code);
      return unwrap(api.transaction.GET("/cases/{id}", { params: { path: { id } } }));
    },
    enabled: enabled && code !== "",
  });
}
