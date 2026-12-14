"use client";

// Tạo yêu cầu kết xuất qua POST /admin/exports (reporting-service, client sinh từ contracts/openapi/reporting-service).
// report_code lấy đúng chk_export_report_code (reporting V001, V003, V004); không tự đặt mã mới.
import { useMutation } from "@tanstack/react-query";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { paths } from "@/api/generated/reporting-service";

type CreateExport = paths["/admin/exports"]["post"];
export type ExportRequestBody = CreateExport["requestBody"]["content"]["application/json"];
export type ExportReportCode = ExportRequestBody["report_code"];
export type ExportFormat = ExportRequestBody["format"];
export type ExportCreated = CreateExport["responses"][201]["content"]["application/json"]["data"];

export const PURPOSE_MIN = 10;

export interface ExportDraft {
  format: ExportFormat;
  purpose: string;
}

export function exportDraftError(d: ExportDraft): string | null {
  if (d.purpose.trim().length < PURPOSE_MIN) return `Nêu mục đích kết xuất (tối thiểu ${PURPOSE_MIN} ký tự) để người duyệt xem xét.`;
  return null;
}

/** Câu kết quả sau khi tạo yêu cầu: vượt ngưỡng thì chờ lãnh đạo phê duyệt (QT-RP3, BR-064). */
export function exportCreatedText(d: Pick<ExportCreated, "status" | "export_code">): string {
  const code = d.export_code ? ` Mã yêu cầu ${d.export_code}.` : "";
  switch (d.status) {
    case "pending_approval":
      return `Yêu cầu vượt ngưỡng số bản ghi nên đang chờ lãnh đạo phê duyệt trước khi tạo tệp.${code}`;
    case "rejected":
      return `Yêu cầu kết xuất đã bị từ chối.${code}`;
    case "failed":
      return `Tạo tệp kết xuất không thành công.${code}`;
    case "completed":
      return `Tệp kết xuất đã sẵn sàng.${code}`;
    default:
      return `Đã tạo yêu cầu kết xuất. Tệp sẵn sàng khi xử lý xong.${code}`;
  }
}

export function useCreateExport(reportCode: ExportReportCode) {
  return useMutation({
    mutationFn: (i: { draft: ExportDraft; filters: Readonly<Record<string, unknown>> }) =>
      unwrap(
        api.reporting.POST("/admin/exports", {
          body: { report_code: reportCode, format: i.draft.format, purpose: i.draft.purpose.trim(), filters: { ...i.filters } },
        }),
      ),
  });
}
