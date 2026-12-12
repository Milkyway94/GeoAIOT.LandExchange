"use client";

// Trạng thái và lời gọi API của khối "Giá đất theo khu vực" (C-12): phường xã từ GET /admin-units, đường từ
// GET /land-prices/zones, loại đất từ GET /land-types, rồi GET /land-prices hoặc GET /land-prices/compare.
import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { useAdminUnits, useLandTypes } from "../catalog/catalogs";
import { ALL_ZONES, resolveSelection, type PriceSelection } from "./landPriceView";

const EMPTY: PriceSelection = { unit: "", zone: "", landType: "" };

function useZones(unit: string, landType: string) {
  return useQuery({
    queryKey: ["land-prices", "zones", unit, landType],
    queryFn: () =>
      unwrap(
        api.pricing.GET("/land-prices/zones", {
          params: { query: { admin_unit_code: unit, ...(landType ? { land_type_code: landType } : {}), page_size: 100 } },
        }),
      ),
    enabled: unit !== "",
  });
}

export function useLandPriceLookup() {
  const units = useAdminUnits();
  const landTypes = useLandTypes();
  const [draft, setDraft] = useState<PriceSelection>(EMPTY);
  const [applied, setApplied] = useState<PriceSelection | null>(null);

  const unitList = units.data?.data ?? [];
  const typeList = landTypes.data?.data ?? [];
  const draftUnit = draft.unit || unitList[0]?.code || "";
  const draftType = draft.landType || (typeList.find((t) => t.code === "ODT") ?? typeList[0])?.code || "";
  const zones = useZones(draftUnit, draftType);
  const zoneList = zones.data?.data ?? [];
  const current = resolveSelection(draft, unitList, zoneList, typeList);
  // Trước lần bấm "Tra cứu" đầu tiên, bảng dùng lựa chọn mặc định để trang không trống.
  const effective = applied ?? current;

  const price = useQuery({
    queryKey: ["land-prices", effective?.zone, effective?.landType],
    queryFn: () =>
      unwrap(
        api.pricing.GET("/land-prices", {
          params: { query: { zone_code: effective?.zone ?? "", land_type_code: effective?.landType ?? "" } },
        }),
      ),
    enabled: effective !== null && effective.zone !== ALL_ZONES,
    retry: false,
  });

  const compare = useQuery({
    queryKey: ["land-prices", "compare", effective?.unit, effective?.landType],
    queryFn: () =>
      unwrap(
        api.pricing.GET("/land-prices/compare", {
          params: { query: { admin_unit_code: effective?.unit ?? "", land_type_code: effective?.landType ?? "" } },
        }),
      ),
    enabled: effective !== null,
  });

  return {
    units,
    landTypes,
    zones,
    draft: { unit: draftUnit, landType: draftType, zone: current?.zone ?? draft.zone },
    setDraft: (next: Partial<PriceSelection>) => setDraft((d) => ({ ...d, ...next })),
    submit: () => setApplied(current),
    effective,
    price,
    compare,
  };
}

export type LandPriceLookup = ReturnType<typeof useLandPriceLookup>;
