// Truy vấn dùng chung của C-17..C-20. Gọi qua client sinh từ contracts/openapi.
import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";

type CaseType = components["schemas"]["CaseType"];

const TEN_MINUTES = 10 * 60 * 1000;

export function useProcedure(caseType: CaseType) {
  return useQuery({
    queryKey: ["case-procedures", caseType],
    queryFn: async () => (await unwrap(api.transaction.GET("/case-procedures", { params: { query: { case_type: caseType } } }))).data,
    staleTime: TEN_MINUTES,
  });
}

export function useCompatibility() {
  return useQuery({
    queryKey: ["transaction-type-compatibility"],
    queryFn: () => unwrap(api.transaction.GET("/transaction-type-compatibility", {})),
    staleTime: TEN_MINUTES,
  });
}

export function useAllowedCaseTypes(parcelCode: string | null) {
  return useQuery({
    queryKey: ["allowed-case-types", parcelCode],
    queryFn: () =>
      unwrap(api.transaction.GET("/me/parcels/{parcel_code}/allowed-case-types", { params: { path: { parcel_code: parcelCode ?? "" } } })),
    enabled: Boolean(parcelCode),
  });
}

export function useMyParcels() {
  return useQuery({
    queryKey: ["me-parcels"],
    queryFn: () => unwrap(api.landParcel.GET("/me/parcels", { params: { query: { page: 1, page_size: 50 } } })),
  });
}

/** Hồ sơ của công dân (để hiện mã hồ sơ thay vì định danh nội bộ ở panel "Thửa đất khác của bạn"). */
export function useMyCases() {
  return useQuery({
    queryKey: ["cases", "mine-for-parcels"],
    queryFn: () => unwrap(api.transaction.GET("/cases", { params: { query: { page: 1, page_size: 100 } } })),
  });
}

export function useCaseDetail(caseId: string) {
  return useQuery({
    queryKey: ["case", caseId],
    queryFn: () => unwrap(api.transaction.GET("/cases/{id}", { params: { path: { id: caseId } } })),
  });
}
