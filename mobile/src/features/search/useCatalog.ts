import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";

/** Danh mục phường, xã công khai (GET /admin-units). Không viết cứng danh mục hành chính (8.6 F4). */
export function useAdminUnits() {
  return useQuery({
    queryKey: ["admin-units"],
    queryFn: async () => (await unwrap(api.landParcel.GET("/admin-units"))).data ?? [],
    staleTime: 60 * 60 * 1000,
  });
}

/** Danh mục loại đất công khai (GET /land-types). */
export function useLandTypes() {
  return useQuery({
    queryKey: ["land-types"],
    queryFn: async () => (await unwrap(api.landParcel.GET("/land-types"))).data ?? [],
    staleTime: 60 * 60 * 1000,
  });
}
