"use client";

import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { areaQuery, periodQuery, type ReportFilters } from "./reportModel";

type PeriodFilters = Pick<ReportFilters, "from" | "to" | "caseType">;

/** periodQuery khác null; chỉ gọi trong queryFn có enabled theo cùng điều kiện. */
function requirePeriod(f: PeriodFilters) {
  const q = periodQuery(f);
  if (!q) throw new Error("Chưa chọn đủ kỳ báo cáo.");
  return q;
}

export function useCaseVolume(f: PeriodFilters, key = "current") {
  return useQuery({
    queryKey: ["admin", "reports", "case-volume", key, f.from, f.to, f.caseType],
    queryFn: async () => {
      const b = await unwrap(api.reporting.GET("/admin/reports/case-volume", { params: { query: requirePeriod(f) } }));
      return { data: b.data, meta: b.meta };
    },
    enabled: periodQuery(f) !== null,
    placeholderData: keepPreviousData,
  });
}

export function useByCaseType(f: ReportFilters) {
  return useQuery({
    queryKey: ["admin", "reports", "by-case-type", f.from, f.to, f.caseType],
    queryFn: async () => {
      const b = await unwrap(api.reporting.GET("/admin/reports/by-case-type", { params: { query: requirePeriod(f) } }));
      return b.data.items;
    },
    enabled: periodQuery(f) !== null,
  });
}

export function useArticle55(f: ReportFilters) {
  return useQuery({
    queryKey: ["admin", "reports", "article55", f.from, f.to, f.caseType],
    queryFn: async () => {
      const b = await unwrap(api.reporting.GET("/admin/reports/article55-pass-rate", { params: { query: requirePeriod(f) } }));
      return b.data.conditions;
    },
    enabled: periodQuery(f) !== null,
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
