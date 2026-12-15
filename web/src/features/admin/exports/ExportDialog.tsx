"use client";

// Hộp thoại kết xuất dùng chung cho A-09, A-17, A-19, A-20 (UI-12): định dạng đã chọn theo nút, mục đích bắt buộc.
// Vượt ngưỡng 500 bản ghi thì máy chủ trả pending_approval (BR-064): báo chờ phê duyệt, không coi là đã có tệp.
import { useId, useRef, useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { FormDialog, ReasonField } from "../common/FormDialog";
import { exportCreatedText, exportDraftError, PURPOSE_MIN, type ExportFormat, type ExportReportCode } from "./exportRequest";

const FORMAT_LABEL: Readonly<Record<ExportFormat, string>> = { xlsx: "Excel (XLSX)", pdf: "PDF", csv: "CSV" };

interface ExportDialogProps {
  title: string;
  reportCode: ExportReportCode;
  format: ExportFormat;
  filters: Readonly<Record<string, unknown>>;
  /** Mô tả phạm vi đang kết xuất (kỳ, địa bàn) để người duyệt hiểu. */
  scopeText: string;
  onClose: () => void;
  onDone: (message: string) => void;
}

export function ExportDialog({ title, reportCode, format, filters, scopeText, onClose, onDone }: ExportDialogProps) {
  const [purpose, setPurpose] = useState("");
  const text = useRef<string | null>(null);
  const id = useId();
  return (
    <FormDialog
      title={title}
      lead={<p>{scopeText}</p>}
      submitLabel={`Tạo tệp ${FORMAT_LABEL[format]}`}
      onClose={onClose}
      validate={() => exportDraftError({ format, purpose })}
      onSubmit={async () => {
        const r = await unwrap(api.reporting.POST("/admin/exports", { body: { report_code: reportCode, format, purpose: purpose.trim(), filters: { ...filters } } }));
        text.current = r.data ? exportCreatedText(r.data) : null;
        return r;
      }}
      onDone={() => onDone(text.current ?? "Đã tạo yêu cầu kết xuất.")}
    >
      <p className="a-sub" id={id}>
        Định dạng: {FORMAT_LABEL[format]}
      </p>
      <ReasonField label="Mục đích kết xuất" value={purpose} onChange={setPurpose} hint={`Tối thiểu ${PURPOSE_MIN} ký tự; hiện cho người phê duyệt.`} />
    </FormDialog>
  );
}
