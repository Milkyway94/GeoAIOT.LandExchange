"use client";

import { useState } from "react";
import { errorMessage } from "@/api/errors";
import { Badge, Button, DataTable, Pagination, type Column } from "@/design";
import { formatDateTime, formatInt } from "@/lib/format";
import { newIdempotencyKey } from "../common/decisions";
import { useCan } from "../common/useCan";
import { DisabledAction, Dialog, Panel } from "../common/ui";
import { useCreateSyncJob, useSyncJobs } from "./queries";
import {
  MANUAL_JOB_ENDPOINT,
  MANUAL_JOB_TYPES,
  SYNC_JOB_STATUS_VIEW,
  SYNC_JOB_TYPE_LABEL,
  TRIGGER_KIND_LABEL,
  type SyncJob,
  type SyncJobType,
} from "./syncErrors";

const JOB_HINT: Readonly<Record<string, string>> = {
  ilis_delta: "Đọc các thửa đất thay đổi từ lần đồng bộ trước. Dùng khi cần cập nhật sớm hơn lịch.",
  ilis_full: "Đọc lại toàn bộ thửa đất của thành phố. Chạy lâu, chỉ dùng khi đối chiếu tổng thể.",
};

function RunSyncDialog({ onClose }: { onClose: () => void }) {
  const [jobType, setJobType] = useState<SyncJobType>("ilis_delta");
  // Một khoá cho cả vòng đời hộp thoại: bấm lại sau lỗi mạng không tạo phiên trùng.
  const [key] = useState(newIdempotencyKey);
  const create = useCreateSyncJob(key);
  const job = create.data?.data;
  return (
    <Dialog
      title="Chạy đồng bộ thủ công"
      onClose={onClose}
      busy={create.isPending}
      footer={
        job ? (
          <Button onClick={onClose}>Đóng</Button>
        ) : (
          <>
            <Button variant="secondary" onClick={onClose} disabled={create.isPending}>
              Huỷ
            </Button>
            <Button onClick={() => create.mutate({ endpoint_code: MANUAL_JOB_ENDPOINT, job_type: jobType })} disabled={create.isPending}>
              {create.isPending ? "Đang gửi…" : "Chạy đồng bộ"}
            </Button>
          </>
        )
      }
    >
      {job ? (
        <div className="a-outcome" role="status">
          <p className="a-outcome__title">Đã tạo phiên đồng bộ</p>
          <ul>
            <li>Loại: {job.job_type ? SYNC_JOB_TYPE_LABEL[job.job_type] : "—"}</li>
            <li>Trạng thái: {job.status ? SYNC_JOB_STATUS_VIEW[job.status].label : "—"}</li>
            <li>Tạo lúc: {formatDateTime(job.created_at)}</li>
          </ul>
          <p className="a-hint">Sàn chỉ đọc từ VNPT iLIS, không ghi về iLIS. Bản ghi lệch sẽ vào hàng đợi lỗi để cán bộ xử lý.</p>
        </div>
      ) : (
        <fieldset className="a-reasons">
          <legend className="a-modal__lead">Đầu nối: VNPT iLIS. Chọn loại đồng bộ.</legend>
          {MANUAL_JOB_TYPES.map((t) => (
            <label key={t} className={jobType === t ? "a-reason on" : "a-reason"}>
              <input type="radio" name="job-type" value={t} checked={jobType === t} onChange={() => setJobType(t)} />
              <span>
                <span className="a-reason__name">{SYNC_JOB_TYPE_LABEL[t]}</span>
                <span className="a-reason__basis">{JOB_HINT[t]}</span>
              </span>
            </label>
          ))}
        </fieldset>
      )}
      {create.isError ? (
        <p className="field__error a-modal__error" role="alert">
          {errorMessage(create.error)}
        </p>
      ) : null}
    </Dialog>
  );
}

interface RunSyncButtonProps {
  /** Đầu nối iLIS đang lỗi: vô hiệu nút và nêu thời điểm đồng bộ thành công cuối (docs/07 A-06, A-11). */
  ilisDown?: { lastSyncAt: string | null | undefined } | null;
  variant?: "primary" | "secondary";
}

/** Nút "Chạy đồng bộ thủ công" dùng chung cho A-06 và A-11. Mã quyền parcel.sync.trigger. */
export function RunSyncButton({ ilisDown, variant = "secondary" }: RunSyncButtonProps) {
  const can = useCan();
  const [open, setOpen] = useState(false);
  const label = "Chạy đồng bộ thủ công";
  if (!can("parcel.sync.trigger")) {
    return <DisabledAction label={label} variant={variant} reason="Tài khoản chưa được cấp quyền chạy đồng bộ thủ công." />;
  }
  if (ilisDown) {
    return (
      <DisabledAction
        label={label}
        variant={variant}
        reason={`Kết nối VNPT iLIS đang lỗi. Đồng bộ thành công lần cuối: ${formatDateTime(ilisDown.lastSyncAt)}.`}
      />
    );
  }
  return (
    <>
      <Button variant={variant} size="sm" onClick={() => setOpen(true)}>
        {label}
      </Button>
      {open ? <RunSyncDialog onClose={() => setOpen(false)} /> : null}
    </>
  );
}

const JOB_COLUMNS: Column<SyncJob>[] = [
  { key: "type", header: "Loại", render: (j) => (j.job_type ? SYNC_JOB_TYPE_LABEL[j.job_type] : "—") },
  { key: "trigger", header: "Khởi chạy", render: (j) => (j.trigger_kind ? TRIGGER_KIND_LABEL[j.trigger_kind] ?? j.trigger_kind : "—") },
  {
    key: "status",
    header: "Trạng thái",
    render: (j) => (j.status ? <Badge tone={SYNC_JOB_STATUS_VIEW[j.status].tone}>{SYNC_JOB_STATUS_VIEW[j.status].label}</Badge> : "—"),
  },
  { key: "start", header: "Bắt đầu", render: (j) => <span className="tn">{formatDateTime(j.started_at ?? j.created_at)}</span> },
  { key: "read", header: "Đã đọc", numeric: true, render: (j) => formatInt(j.records_read) },
  { key: "updated", header: "Cập nhật", numeric: true, render: (j) => formatInt(j.records_updated) },
  {
    key: "err",
    header: "Lỗi",
    numeric: true,
    render: (j) => <span className={(j.records_error ?? 0) > 0 ? "a-text-e" : undefined}>{formatInt(j.records_error)}</span>,
  },
];

/**
 * Lịch sử phiên đồng bộ (GET /admin/sync-jobs, mã quyền integration.log.read). Trả toàn thành phố: phiên
 * là lượt chạy kỹ thuật của đầu nối, không có địa bàn, không chứa hồ sơ (task T2.C6).
 * CẦN CHỐT: CC-184 (T2.10c-SYNC-JOB-SCOPE) — lãnh đạo đơn vị xem toàn thành phố hay chỉ phiên liên quan địa bàn.
 */
export function SyncJobsPanel() {
  const can = useCan();
  const [page, setPage] = useState(1);
  const allowed = can("integration.log.read");
  const q = useSyncJobs(page, allowed);
  if (!allowed) return null;
  return (
    <Panel title="Lịch sử phiên đồng bộ" id="a-i-jobs">
      <p className="a-hint a-pad a-i-lead">Phiên đồng bộ của toàn thành phố. Bản ghi lệch của từng thửa xem ở hàng đợi lỗi đồng bộ.</p>
      <DataTable
        caption="Lịch sử phiên đồng bộ"
        columns={JOB_COLUMNS}
        rows={q.data?.data}
        rowKey={(j) => j.id ?? `${j.created_at}-${j.job_type}`}
        isLoading={q.isPending}
        error={q.isError ? errorMessage(q.error) : null}
        onRetry={() => void q.refetch()}
        totalItems={q.data?.meta?.total_items}
        unitLabel="phiên"
        dense
        empty={{ title: "Chưa có phiên đồng bộ nào", reason: "Phiên theo lịch và phiên chạy thủ công sẽ hiện ở đây." }}
      />
      <Pagination page={page} totalPages={q.data?.meta?.total_pages ?? 1} onChange={setPage} />
    </Panel>
  );
}
