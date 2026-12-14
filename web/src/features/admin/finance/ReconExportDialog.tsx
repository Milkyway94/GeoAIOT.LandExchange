"use client";

// Kết xuất bảng đối soát Kho bạc (QT-F13): POST /admin/exports, report_code treasury_reconciliation, filters là tham số
// của GET /admin/reconciliations. Có nội dung chuyển khoản (số định danh đã che) nên là kết xuất có dữ liệu cá nhân.
import { useState } from "react";
import { errorMessage } from "@/api/errors";
import { Button } from "@/design";
import { Dialog } from "../common/ui";
import { ExportFields } from "../exports/ExportFields";
import { exportCreatedText, exportDraftError, useCreateExport, type ExportDraft } from "../exports/exportRequest";

export function ReconExportDialog({ onClose }: { onClose: () => void }) {
  const [draft, setDraft] = useState<ExportDraft>({ format: "xlsx", purpose: "" });
  const [err, setErr] = useState<string | null>(null);
  const exp = useCreateExport("treasury_reconciliation");
  const created = exp.data?.data;
  function submit(): void {
    const found = exportDraftError(draft);
    setErr(found);
    if (found) return;
    // Bảng đối soát trên màn hình không có bộ lọc riêng: kết xuất toàn bộ kết quả đối soát trong phạm vi của cán bộ.
    exp.mutate({ draft, filters: {} });
  }
  return (
    <Dialog
      title="Xuất bảng đối soát Kho bạc"
      onClose={onClose}
      busy={exp.isPending}
      footer={
        created ? (
          <Button size="sm" onClick={onClose}>
            Đóng
          </Button>
        ) : (
          <>
            <Button variant="secondary" size="sm" onClick={onClose} disabled={exp.isPending}>
              Huỷ
            </Button>
            <Button size="sm" onClick={submit} disabled={exp.isPending}>
              {exp.isPending ? "Đang gửi…" : "Gửi yêu cầu kết xuất"}
            </Button>
          </>
        )
      }
    >
      {created ? (
        <p className="a-modal__lead" role="status">
          {exportCreatedText(created)}
        </p>
      ) : (
        <>
          <p className="a-modal__lead">
            Kết xuất toàn bộ kết quả đối soát Kho bạc trong phạm vi của bạn. Tệp có nội dung chuyển khoản với số định danh đã che, nên là kết
            xuất có dữ liệu cá nhân; vượt ngưỡng số bản ghi thì cần lãnh đạo phê duyệt.
          </p>
          <ExportFields idPrefix="rec-exp" value={draft} onChange={setDraft} />
          {err || exp.isError ? (
            <p className="a-modal__error" role="alert">
              {err ?? errorMessage(exp.error)}
            </p>
          ) : null}
        </>
      )}
    </Dialog>
  );
}
