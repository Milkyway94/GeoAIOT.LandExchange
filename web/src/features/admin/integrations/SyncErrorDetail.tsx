"use client";

import Link from "next/link";
import { useState, type FormEvent } from "react";
import { ApiError, errorMessage } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button } from "@/design";
import { formatDateTime, formatInt } from "@/lib/format";
import { AnchorBlock } from "../common/AnchorBlock";
import { ANCHOR_PENDING_TEXT, anchorDisplay } from "../common/anchor";
import { DecisionProof } from "./DecisionProof";
import { useCan } from "../common/useCan";
import { DisabledAction, Panel } from "../common/ui";
import { useResolveSyncError, useSyncError } from "./queries";
import {
  PENDING_STATUSES,
  RESOLUTION_ACTION_LABEL,
  ANCHOR_UNREADABLE_TEXT,
  RESOLUTION_NOTE_MIN,
  SYNC_ERROR_STATUS_VIEW,
  SYNC_ERROR_TEXT,
  actionPlan,
  buildResolveBody,
  compareRows,
  decisionAnchorView,
  displayErrorCode,
  isCitizenReconcile,
  platformColumnLabel,
  resolutionActionLabel,
  resolveError,
  type ResolutionAction,
  type ResolveDraft,
  type SyncError,
} from "./syncErrors";

interface DetailProps {
  id: string;
  /** Tên hiển thị của đầu nối theo code (từ GET /admin/integrations). */
  endpointName: (code: string | undefined) => string;
  onClose: () => void;
}

/** Bảng đối chiếu hai cột (UI-06): dòng lệch tô riêng. */
function CompareTable({ error, externalName }: { error: SyncError; externalName: string }) {
  const rows = compareRows(error.platform_value, error.external_value);
  const platformLabel = platformColumnLabel(error);
  if (rows.length === 0) return <p className="a-hint">Bản ghi không kèm giá trị để đối chiếu.</p>;
  return (
    <div className="table-wrap" tabIndex={0} role="region" aria-label="Đối chiếu giá trị">
      <table className="table table--dense a-compare">
        <caption className="sr-only">
          {platformLabel} so với {externalName}
        </caption>
        <thead>
          <tr>
            <th scope="col">Trường</th>
            <th scope="col">{platformLabel}</th>
            <th scope="col">Theo {externalName}</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => (
            <tr key={r.key} className={r.differs ? "a-compare__diff" : undefined}>
              <th scope="row">
                {r.label}
                {r.differs ? <span className="sr-only"> (lệch)</span> : null}
              </th>
              <td>{r.platform}</td>
              <td>{r.external}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

const isConfirmedAnchor = (a: NonNullable<SyncError["anchor"]>) => anchorDisplay(a).kind === "confirmed";

/**
 * Ghi mốc của quyết định (QT-I9): anchor null khi đã có quyết định là "chưa đọc được trạng thái", khác dạng
 * chờ status = pending là "đang chờ ghi mốc". Chỉ hiện mã khi lớp sổ cái đã xác nhận; không bao giờ mã giả.
 */
function DecisionAnchor({ error }: { error: SyncError }) {
  const view = decisionAnchorView(error, isConfirmedAnchor);
  if (view === "confirmed" && error.anchor) return <AnchorBlock anchor={error.anchor} />;
  if (view === "unreadable") {
    return (
      <div className="a-stack">
        <p>
          Ghi mốc sổ cái: <span className="bd bd-m">{ANCHOR_UNREADABLE_TEXT}</span>
        </p>
        <p className="a-hint">Sổ cái chưa trả lời kịp lúc tải bản ghi. Quyết định đã vào nhật ký kiểm toán; tải lại sau để xem trạng thái.</p>
      </div>
    );
  }
  if (view === "pending") {
    return (
      <p>
        Ghi mốc sổ cái: <span className="bd bd-w">{ANCHOR_PENDING_TEXT}</span>
      </p>
    );
  }
  return null;
}

/** Kết quả sau quyết định: trạng thái thật từ phản hồi; ghi mốc theo DecisionAnchor, không hiển thị mã giả. */
function ResolvedOutcome({ error, justNow }: { error: SyncError; justNow: boolean }) {
  return (
    <div className="a-outcome" role={justNow ? "status" : undefined}>
      <p className="a-outcome__title">{justNow ? "Đã ghi quyết định xử lý" : "Quyết định đã ghi"}</p>
      <dl className="a-kv">
        <div>
          <dt>Cách xử lý</dt>
          <dd>{resolutionActionLabel(error.resolution_action)}</dd>
        </div>
        <div>
          <dt>Người quyết định</dt>
          <dd>{error.resolved_by?.full_name ?? "—"}{error.resolved_by?.unit_name ? ` · ${error.resolved_by.unit_name}` : ""}</dd>
        </div>
        <div>
          <dt>Thời điểm</dt>
          <dd className="tn">{formatDateTime(error.resolved_at)}</dd>
        </div>
        <div>
          <dt>Ghi chú căn cứ</dt>
          <dd>{error.resolution_note ?? "—"}</dd>
        </div>
        <div>
          <dt>Trạng thái bản ghi</dt>
          <dd>{error.status ? SYNC_ERROR_STATUS_VIEW[error.status].label : "—"}</dd>
        </div>
        <div>
          <dt>Thửa đất</dt>
          <dd>{error.locked_parcel ? "Vẫn tạm khoá giao dịch" : "Không còn bị khoá bởi lỗi này"}</dd>
        </div>
      </dl>
      <DecisionAnchor error={error} />
      {error.resolution_audit_log_id ? <DecisionProof auditLogId={error.resolution_audit_log_id} deciderId={error.resolved_by?.id} /> : null}
      <p className="a-hint">
        Quyết định đã vào nhật ký kiểm toán kèm người quyết định. Trạng thái ghi mốc theo dõi ở{" "}
        <Link className="a-link" href="/admin/nhat-ky">
          Nhật ký kiểm toán
        </Link>
        . Sàn không ghi về hệ thống nguồn; bản sao thửa đất do dịch vụ thửa đất cập nhật sau quyết định.
      </p>
    </div>
  );
}

function ActionChoices({ error, draft, set, externalName }: { error: SyncError; draft: ResolveDraft; set: (p: Partial<ResolveDraft>) => void; externalName: string }) {
  const plan = actionPlan(error.error_code);
  if (plan.kind === "compare") {
    const text: Readonly<Record<string, string>> = {
      confirm_external: `Lấy theo ${externalName} — cập nhật bản sao của sàn`,
      confirm_platform: "Giữ dữ liệu sàn — sinh văn bản đề nghị chi nhánh sửa ở nguồn; sàn không ghi về nguồn",
      no_action: "Không cần sửa ở đâu — đợt đồng bộ sau đã khớp hoặc lệch nằm trong sai số; bản ghi chuyển sang đã bỏ qua",
    };
    return (
      <fieldset className="a-reasons">
        <legend className="lb">Cách xử lý</legend>
        {plan.actions.map((a) => (
          <label key={a} className={draft.action === a ? "a-reason on" : "a-reason"}>
            <input type="radio" name="resolution_action" value={a} checked={draft.action === a} onChange={() => set({ action: a })} />
            <span className="a-reason__name">{text[a] ?? RESOLUTION_ACTION_LABEL[a]}</span>
          </label>
        ))}
      </fieldset>
    );
  }
  const candidates = error.admin_unit_candidates ?? [];
  if (candidates.length === 0) {
    return <p className="a-hint a-text-w">Chưa có đơn vị ứng viên từ bảng ánh xạ địa chỉ; xử lý ở màn Bản đồ chuyển đổi địa chỉ hành chính.</p>;
  }
  return (
    <fieldset className="a-reasons">
      <legend className="lb">Chọn phường, xã hiện hành — chỉ trong danh sách ứng viên</legend>
      {candidates.map((c) => (
        <label key={c.code} className={draft.adminUnitCode === c.code ? "a-reason on" : "a-reason"}>
          <input
            type="radio"
            name="admin_unit_code"
            value={c.code}
            checked={draft.adminUnitCode === c.code}
            onChange={() => set({ action: "select_admin_unit" as ResolutionAction, adminUnitCode: c.code })}
          />
          <span>
            <span className="a-reason__name">{c.name ?? c.code}</span>
            <span className="a-reason__basis mono">{c.code}</span>
          </span>
        </label>
      ))}
    </fieldset>
  );
}

const EMPTY_DRAFT: ResolveDraft = { action: "", adminUnitCode: "", note: "", unlockParcel: false };

function DecisionForm({ error, externalName, onDone }: { error: SyncError; externalName: string; onDone: (e: SyncError) => void }) {
  const [draft, setDraft] = useState<ResolveDraft>(EMPTY_DRAFT);
  const [touched, setTouched] = useState(false);
  const resolve = useResolveSyncError(error.id ?? "");
  const set = (p: Partial<ResolveDraft>) => setDraft((d) => ({ ...d, ...p }));
  const invalid = resolveError(draft, error);
  function submit(e: FormEvent): void {
    e.preventDefault();
    setTouched(true);
    if (!invalid) resolve.mutate(buildResolveBody(draft), { onSuccess: (res) => (res.data ? onDone(res.data) : undefined) });
  }
  const conflict = resolve.error instanceof ApiError && resolve.error.status === 409;
  return (
    <form className="a-form" onSubmit={submit} noValidate>
      <ActionChoices error={error} draft={draft} set={set} externalName={externalName} />
      <div className="field">
        <label className="field__label" htmlFor="a-i-note">
          Ghi chú căn cứ quyết định (bắt buộc, tối thiểu {RESOLUTION_NOTE_MIN} ký tự)
        </label>
        <textarea
          id="a-i-note"
          className="field__control a-textarea"
          value={draft.note}
          onChange={(e) => set({ note: e.target.value })}
          aria-invalid={touched && draft.note.trim().length < RESOLUTION_NOTE_MIN}
        />
      </div>
      {error.locked_parcel ? (
        <label className="a-check">
          <input type="checkbox" checked={draft.unlockParcel} onChange={(e) => set({ unlockParcel: e.target.checked })} />
          <span>Mở lại giao dịch thửa đất — chỉ có hiệu lực khi thửa không còn lỗi mở và không còn văn bản ngăn chặn đang hiệu lực</span>
        </label>
      ) : null}
      {touched && invalid ? (
        <p className="field__error" role="alert">
          {invalid}
        </p>
      ) : null}
      {resolve.isError ? (
        <p className="field__error" role="alert">
          {conflict ? "Bản ghi đã được xử lý hoặc bỏ qua bởi cán bộ khác. Tải lại để xem quyết định đã ghi." : errorMessage(resolve.error)}
        </p>
      ) : null}
      <div className="a-actions">
        <Button type="submit" disabled={resolve.isPending}>
          {resolve.isPending ? "Đang ghi quyết định…" : "Ghi quyết định xử lý"}
        </Button>
      </div>
      <p className="a-hint">Quyết định được ghi vào nhật ký kiểm toán kèm người quyết định và ghi mốc sổ cái. Hệ thống không tự ghi đè dữ liệu gốc.</p>
    </form>
  );
}

function DecisionArea({ error, externalName }: { error: SyncError; externalName: string }) {
  const can = useCan();
  // Kết quả vừa ghi trong phiên này: giữ khung "vừa ghi" kể cả khi chi tiết tải lại với trạng thái resolved.
  const [done, setDone] = useState<SyncError | null>(null);
  if (done) return <ResolvedOutcome error={done} justNow />;
  const pending = error.status ? PENDING_STATUSES.includes(error.status) : false;
  if (!pending) return <ResolvedOutcome error={error} justNow={false} />;
  const plan = actionPlan(error.error_code);
  if (!can("parcel.sync.resolve")) {
    return <DisabledAction label="Ghi quyết định xử lý" variant="primary" reason="Tài khoản chưa được cấp quyền xử lý hàng đợi lỗi đồng bộ." />;
  }
  if (plan.kind === "unavailable") return <DisabledAction label="Ghi quyết định xử lý" variant="primary" reason={plan.reason} />;
  return <DecisionForm key={error.id} error={error} externalName={externalName} onDone={setDone} />;
}

/** Chi tiết một bản ghi lỗi: giá trị theo sàn và theo hệ thống ngoài, ứng viên đơn vị, quyết định xử lý. */
export function SyncErrorDetail({ id, endpointName, onClose }: DetailProps) {
  const q = useSyncError(id);
  return (
    <Panel
      title="Chi tiết bản ghi lỗi"
      id="a-i-detail"
      className="a-i-detail"
      aside={
        <Button variant="secondary" size="sm" onClick={onClose}>
          Đóng chi tiết
        </Button>
      }
    >
      <div className="a-pad">
        <QueryBlock query={q} blockName="Chi tiết bản ghi lỗi" forbiddenWhat="xem bản ghi lỗi đồng bộ này">
          {(d) => {
            const e = d.data;
            if (!e) return <p className="a-hint">Không có dữ liệu bản ghi.</p>;
            const ext = endpointName(e.endpoint_code);
            const status = e.status ? SYNC_ERROR_STATUS_VIEW[e.status] : null;
            return (
              <div className="a-stack">
                <div className="a-i-head">
                  <span className="mono a-i-code">{displayErrorCode(e.error_code)}</span>
                  <span className="a-sub">{ext}</span>
                  {status ? <Badge tone={status.tone}>{status.label}</Badge> : null}
                  {e.locked_parcel ? <Badge tone="e">Thửa đất tạm khoá giao dịch</Badge> : null}
                </div>
                <p>{e.error_message ?? (e.error_code ? SYNC_ERROR_TEXT[e.error_code] : "—")}</p>
                {isCitizenReconcile(e) ? (
                  <p className="a-hint">Công dân yêu cầu đối chiếu Giấy chứng nhận. Cột &quot;Công dân khai&quot; là nội dung công dân nhập, chưa được xác minh.</p>
                ) : null}
                <dl className="a-kv a-kv--grid a-i-kv">
                  <div><dt>Mã thửa trên sàn</dt><dd className="mono">{e.parcel_code ?? "Chưa có trên sàn"}</dd></div>
                  <div><dt>Mã thửa phía nguồn</dt><dd className="mono">{e.ilis_parcel_id ?? "—"}</dd></div>
                  <div><dt>Phường, xã</dt><dd className="mono">{e.admin_unit_code ?? "Chưa xác định"}</dd></div>
                  <div><dt>Số lần phát sinh</dt><dd className="tn">{formatInt(e.occurrence_count)}</dd></div>
                  <div><dt>Lần đầu</dt><dd className="tn">{formatDateTime(e.first_seen_at)}</dd></div>
                  <div><dt>Lần gần nhất</dt><dd className="tn">{formatDateTime(e.last_seen_at)}</dd></div>
                  {e.case_code ? <div><dt>Hồ sơ liên quan</dt><dd className="mono">{e.case_code}</dd></div> : null}
                </dl>
                <CompareTable error={e} externalName={ext} />
                {e.locked_parcel ? (
                  <p className="a-warn">Thửa đất đang bị tạm khoá: công dân không nộp được hồ sơ mới trên thửa này cho tới khi cán bộ xác minh.</p>
                ) : null}
                <DecisionArea key={e.id} error={e} externalName={ext} />
              </div>
            );
          }}
        </QueryBlock>
      </div>
    </Panel>
  );
}
