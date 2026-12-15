"use client";

import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { areaQuery, periodQuery, type Article55Row, type CaseTypeRow, type CaseVolume, type ReportFilters } from "./reportModel";

// Hợp đồng chưa khai báo tham số kỳ cho bốn endpoint dưới (Cần sửa hợp đồng, báo cáo T4.7) nên truyền qua ép kiểu;
// reporting-service đọc period_from, period_to, case_type cho mọi báo cáo.
type Loose = { params: { query: never } };
function loose(q: Record<string, unknown>): Loose {
  return { params: { query: q as never } };
}

interface Meta {
  aggregated_at?: string;
}

export function useCaseVolume(f: Pick<ReportFilters, "from" | "to" | "caseType">, key = "current") {
  return useQuery({
    queryKey: ["admin", "reports", "case-volume", key, f.from, f.to, f.caseType],
    queryFn: async () => {
      const b = await unwrap(api.reporting.GET("/admin/reports/case-volume", loose(periodQuery(f))));
      return { data: b.data as unknown as CaseVolume, meta: (b as { meta?: Meta }).meta };
    },
    placeholderData: keepPreviousData,
  });
}

export function useByCaseType(f: ReportFilters) {
  return useQuery({
    queryKey: ["admin", "reports", "by-case-type", f.from, f.to, f.caseType],
    queryFn: async () => {
      const b = await unwrap(api.reporting.GET("/admin/reports/by-case-type", loose(periodQuery(f))));
      return ((b.data as { items?: CaseTypeRow[] } | undefined)?.items ?? []) as CaseTypeRow[];
    },
  });
}

export function useArticle55(f: ReportFilters) {
  return useQuery({
    queryKey: ["admin", "reports", "article55", f.from, f.to, f.caseType],
    queryFn: async () => {
      const b = await unwrap(api.reporting.GET("/admin/reports/article55-pass-rate", loose(periodQuery(f))));
      return ((b.data as { conditions?: Article55Row[] } | undefined)?.conditions ?? []) as Article55Row[];
    },
  });
}

export function useByArea(f: ReportFilters, groupBy: "admin_unit" | "legacy_province" | "registry_branch", pageSize: number) {
  return useQuery({
    queryKey: ["admin", "reports", "by-area", groupBy, pageSize, f.from, f.to, f.caseType, f.area],
    queryFn: () =>
      unwrap(
        api.reporting.GET("/admin/reports/by-admin-unit", {
          params: {
            query: {
              group_by: groupBy,
              page_size: pageSize,
              sort: "-case_count",
              ...(f.from ? { period_from: f.from } : {}),
              ...(f.to ? { period_to: f.to } : {}),
              ...(f.caseType ? { case_type: [f.caseType] } : {}),
              ...areaQuery(f.area),
            },
          },
        }),
      ),
  });
}

export function useProcessingTime(f: ReportFilters) {
  return useQuery({
    queryKey: ["admin", "reports", "processing-time", f.from, f.to, f.caseType],
    queryFn: () =>
      unwrap(
        api.reporting.GET("/admin/reports/processing-time", {
          params: { query: { ...(f.from ? { from: f.from } : {}), ...(f.to ? { to: f.to } : {}), ...(f.caseType ? { case_type: f.caseType } : {}) } },
        }),
      ),
  });
}
