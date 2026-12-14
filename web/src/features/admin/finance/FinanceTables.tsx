"use client";

import Link from "next/link";
import { useState } from "react";
import { errorMessage } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable, Pagination, type Column } from "@/design";
import { formatDate, formatDateTime, formatInt, formatVnd } from "@/lib/format";
import { Dialog } from "../common/ui";
import { DisputeCloseDialog, DisputeOpenDialog } from "./DisputeDialogs";
import {
  CASE_CODE_MAX,
  EMPTY_ESCROW_FILTERS,
  ESCROW_STATUSES,
  ESCROW_STATUS_VIEW,
  MISMATCH_STATUSES,
  RECON_STATUS_VIEW,
  RESOLVE_ACTION_LABEL,
  disputeActionOf,
  escrowFilterError,
  escrowNote,
  hasEscrowFilters,
  resolveActionsFor,
  validateResolve,
  type EscrowDeposit,
  type EscrowFilters,
  type EscrowStatus,
  type ResolveDraft,
  type TreasuryReconciliation,
} from "./financeView";
import { useEscrowList, useReconciliations, useResolveReconciliation } from "./queries";

const DISPUTE_BUTTON_LABEL = { open: "Ghi nhận tranh chấp", close: "Ghi nhận căn cứ đóng" } as const;

function escrowColumns(canRecord: boolean, onAct: (e: EscrowDeposit, kind: "open" | "close") => void): Column<EscrowDeposit>[] {
  return [
    {
      key: "code",
      header: "Mã hồ sơ",
      render: (e) => (
        <span className="a-cell2">
          <Link className="mono a-link" href={`/admin/ho-so/${encodeURIComponent(e.case_code ?? "")}`}>
            {e.case_code ?? "—"}
          </Link>
          {escrowNote(e) ? <span className="a-cell2__sub">{escrowNote(e)}</span> : null}
        </span>
      ),
    },
    { key: "who", header: "Bên đặt cọc", render: (e) => e.depositor_name ?? "—" },
    { key: "amount", header: "Số tiền (đ)", numeric: true, render: (e) => <span className="tn">{formatVnd(e.amount_vnd)}</span> },
    { key: "in", header: "Ngày nộp", render: (e) => <span className="tn">{formatDate(e.deposited_at)}</span> },
    { key: "until", header: "Giữ đến", render: (e) => <span className="tn">{e.status === "holding" || e.status === "overdue" ? formatDate(e.hold_until) : "—"}</span> },
    {
      key: "status",
      header: canRecord ? "Trạng thái · ghi nhận" : "Trạng thái",
      render: (e) => {
        const badge = e.status ? <Badge tone={ESCROW_STATUS_VIEW[e.status].tone}>{ESCROW_STATUS_VIEW[e.status].label}</Badge> : "—";
        // Không có nút giải ngân, hoàn trả ở đây; khoản đang tranh chấp chỉ có ghi nhận căn cứ đóng (BR-044).
        const kind = canRecord ? disputeActionOf(e.status) : null;
        if (!kind || !e.id) return badge;
        return (
          <span className="fin-status-act">
            {badge}
            <Button variant="secondary" size="sm" onClick={() => onAct(e, kind)}>
              {DISPUTE_BUTTON_LABEL[kind]}
            </Button>
          </span>
        );
      },
    },
  ];
}

interface EscrowTableProps {
  /** Cố định trạng thái (thẻ "Hoàn trả"); không truyền thì có bộ lọc trạng thái. */
  fixed?: readonly EscrowStatus[];
  /** Có quyền escrow.dispute.record: hiện cột ghi nhận tranh chấp. */
  canRecordDispute?: boolean;
}

function EscrowFilterBar({ value, onApply }: { value: EscrowFilters; onApply: (f: EscrowFilters) => void }) {
  const [draft, setDraft] = useState<EscrowFilters>(value);
  const [err, setErr] = useState<string | null>(null);
  return (
    <form
      className="a-filters"
      onSubmit={(e) => {
        e.preventDefault();
        const found = escrowFilterError(draft);
        setErr(found);
        if (!found) onApply(draft);
      }}
    >
      <div className="a-filters__field">
        <label className="field__label" htmlFor="esc-status">
          Trạng thái
        </label>
        <select
          id="esc-status"
          className="field__control field__control--dense"
          value={draft.status}
          onChange={(e) => setDraft({ ...draft, status: e.target.value as EscrowStatus | "" })}
        >
          <option value="">Tất cả trạng thái</option>
          {ESCROW_STATUSES.map((s) => (
            <option key={s} value={s}>
              {ESCROW_STATUS_VIEW[s].label}
            </option>
          ))}
        </select>
      </div>
      <div className="a-filters__field">
        <label className="field__label" htmlFor="esc-code">
          Mã hồ sơ
        </label>
        <input
          id="esc-code"
          className="field__control field__control--dense mono"
          maxLength={CASE_CODE_MAX}
          placeholder="Khớp đúng hoặc phần đầu"
          value={draft.caseCode}
          onChange={(e) => setDraft({ ...draft, caseCode: e.target.value })}
        />
      </div>
      <div className="a-filters__field">
        <label className="field__label" htmlFor="esc-from">
          Nộp từ ngày
        </label>
        <input id="esc-from" type="date" className="field__control field__control--dense" value={draft.from} onChange={(e) => setDraft({ ...draft, from: e.target.value })} />
      </div>
      <div className="a-filters__field">
        <label className="field__label" htmlFor="esc-to">
          Đến ngày
        </label>
        <input id="esc-to" type="date" className="field__control field__control--dense" value={draft.to} onChange={(e) => setDraft({ ...draft, to: e.target.value })} />
      </div>
      <Button type="submit" variant="secondary" size="sm">
        Lọc
      </Button>
      {hasEscrowFilters(value) ? (
        <Button
          type="button"
          variant="secondary"
          size="sm"
          onClick={() => {
            setDraft(EMPTY_ESCROW_FILTERS);
            setErr(null);
            onApply(EMPTY_ESCROW_FILTERS);
          }}
        >
          Xoá bộ lọc
        </Button>
      ) : null}
      {err ? (
        <p className="field__error fin-filter-err" role="alert">
          {err}
        </p>
      ) : null}
    </form>
  );
}

/** Bảng tiền cọc theo trạng thái (Escrow.dc.html), lọc ở máy chủ. Không có nút giải ngân, hoàn trả: artboard không vẽ. */
export function EscrowTable({ fixed, canRecordDispute = false }: EscrowTableProps) {
  const [filters, setFilters] = useState<EscrowFilters>(EMPTY_ESCROW_FILTERS);
  const [page, setPage] = useState(1);
  const [acting, setActing] = useState<{ deposit: EscrowDeposit; kind: "open" | "close" } | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const q = useEscrowList(filters, page, fixed);
  const meta = q.data?.meta;
  const filtered = hasEscrowFilters(filters);
  return (
    <>
      {fixed ? null : (
        <EscrowFilterBar
          value={filters}
          onApply={(f) => {
            setFilters(f);
            setPage(1);
          }}
        />
      )}
      {done ? (
        <p className="a-hint a-pad fin-done" role="status">
          {done}
        </p>
      ) : null}
      <DataTable
        caption="Tiền đặt cọc"
        columns={escrowColumns(canRecordDispute, (deposit, kind) => {
          setDone(null);
          setActing({ deposit, kind });
        })}
        rows={q.data?.data}
        rowKey={(e) => e.id ?? e.case_code ?? ""}
        isLoading={q.isPending}
        error={q.isError ? errorMessage(q.error) : null}
        onRetry={() => void q.refetch()}
        empty={
          fixed
            ? { title: "Chưa có khoản hoàn trả", reason: "Chưa có khoản tiền cọc nào được Kho bạc hoàn trả trong phạm vi của bạn." }
            : { title: "Không có khoản tiền cọc nào", reason: filtered ? "Không có khoản nào khớp bộ lọc đang áp." : "Chưa có hồ sơ nào ở bước đặt cọc trong phạm vi của bạn." }
        }
        totalItems={meta?.total_items}
        unitLabel="khoản"
        dense
      />
      {(meta?.total_pages ?? 0) > 1 ? <Pagination page={page} totalPages={meta?.total_pages ?? 1} onChange={setPage} label="Phân trang tiền cọc" /> : null}
      {acting?.kind === "open" ? (
        <DisputeOpenDialog
          deposit={acting.deposit}
          onClose={() => setActing(null)}
          onDone={(m) => {
            setActing(null);
            setDone(m);
          }}
        />
      ) : null}
      {acting?.kind === "close" ? (
        <DisputeCloseDialog
          deposit={acting.deposit}
          onClose={() => setActing(null)}
          onDone={(m) => {
            setActing(null);
            setDone(m);
          }}
        />
      ) : null}
    </>
  );
}

function ResolveDialog({ row, onClose }: { row: TreasuryReconciliation; onClose: () => void }) {
  const actions = resolveActionsFor(row.status);
  const [d, setD] = useState<ResolveDraft>({ action: actions.length === 1 ? (actions[0] ?? "") : "", caseCode: row.case_code ?? "", note: "" });
  const [errs, setErrs] = useState<string[]>([]);
  const resolve = useResolveReconciliation();
  function submit(): void {
    const found = validateResolve(d);
    setErrs(found);
    if (found.length || !d.action || !row.id) return;
    resolve.mutate({ id: row.id, action: d.action, note: d.note, caseCode: d.caseCode }, { onSuccess: onClose });
  }
  return (
    <Dialog
      title="Xử lý giao dịch lệch khi đối soát"
      onClose={onClose}
      busy={resolve.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={resolve.isPending}>
            Huỷ
          </Button>
          <Button size="sm" onClick={submit} disabled={resolve.isPending}>
            {resolve.isPending ? "Đang ghi nhận…" : "Ghi nhận xử lý"}
          </Button>
        </>
      }
    >
      <p className="a-modal__lead">
        Tham chiếu Kho bạc <span className="mono">{row.treasury_ref ?? "—"}</span> · sàn {formatVnd(row.platform_amount_vnd)} đ · Kho bạc{" "}
        {formatVnd(row.treasury_amount_vnd)} đ. Hệ thống không tự sửa số tiền; sàn không có thẩm quyền điều chỉnh số thu ngân sách.
      </p>
      {row.treasury_memo ? (
        <p className="a-hint">
          Nội dung chuyển khoản: <span className="mono">{row.treasury_memo}</span>
        </p>
      ) : null}
      <fieldset className="a-form">
        <legend className="field__label">Cách xử lý</legend>
        {actions.map((a) => (
          <label key={a} className="a-check">
            <input type="radio" name="fin-resolve" checked={d.action === a} onChange={() => setD({ ...d, action: a })} />
            {RESOLVE_ACTION_LABEL[a]}
          </label>
        ))}
      </fieldset>
      {d.action === "manual_assign" ? (
        <div className="field">
          <label className="field__label" htmlFor="fin-case">
            Mã hồ sơ cần gán <span className="field__req">(bắt buộc)</span>
          </label>
          <input id="fin-case" className="field__control mono" value={d.caseCode} onChange={(e) => setD({ ...d, caseCode: e.target.value })} />
        </div>
      ) : null}
      <div className="field">
        <label className="field__label" htmlFor="fin-note">
          Ghi chú xử lý <span className="field__req">(bắt buộc)</span>
        </label>
        <textarea id="fin-note" className="field__control a-textarea" rows={3} value={d.note} onChange={(e) => setD({ ...d, note: e.target.value })} />
        <span className="field__hint">Ghi chú vào nhật ký kiểm toán kèm người xử lý.</span>
      </div>
      {errs.length || resolve.isError ? (
        <ul className="a-modal__error" role="alert">
          {errs.map((e) => (
            <li key={e}>{e}</li>
          ))}
          {resolve.isError ? <li>{errorMessage(resolve.error)}</li> : null}
        </ul>
      ) : null}
    </Dialog>
  );
}

function reconColumns(canResolve: boolean, onResolve: (r: TreasuryReconciliation) => void): Column<TreasuryReconciliation>[] {
  return [
    { key: "at", header: "Đối soát lúc", render: (r) => <span className="tn">{formatDateTime(r.reconciled_at)}</span> },
    {
      key: "ref",
      header: "Tham chiếu Kho bạc",
      render: (r) => (
        <span className="a-cell2">
          <span className="mono">{r.treasury_ref ?? "—"}</span>
          {r.case_code ? <span className="a-cell2__sub mono">{r.case_code}</span> : <span className="a-cell2__sub">Chưa khớp mã hồ sơ</span>}
        </span>
      ),
    },
    { key: "pf", header: "Trên sàn (đ)", numeric: true, render: (r) => <span className="tn">{formatVnd(r.platform_amount_vnd)}</span> },
    { key: "tb", header: "Kho bạc (đ)", numeric: true, render: (r) => <span className="tn">{formatVnd(r.treasury_amount_vnd)}</span> },
    {
      key: "status",
      header: "Kết quả",
      render: (r) =>
        r.status ? (
          <span className="a-cell2">
            <Badge tone={RECON_STATUS_VIEW[r.status].tone}>{RECON_STATUS_VIEW[r.status].label}</Badge>
            {r.status === "resolved" ? (
              <span className="a-cell2__sub">{`${r.resolved_by?.full_name ?? "Cán bộ"} · ${formatDate(r.resolved_at)}`}</span>
            ) : null}
          </span>
        ) : (
          "—"
        ),
    },
    {
      key: "act",
      header: "Xử lý",
      render: (r) =>
        r.status && MISMATCH_STATUSES.includes(r.status) && canResolve ? (
          <Button variant="secondary" size="sm" onClick={() => onResolve(r)}>
            Xử lý
          </Button>
        ) : null,
    },
  ];
}

/** Bảng đối soát Kho bạc (UI-06): hai cột số liệu sàn và Kho bạc, dòng lệch tô riêng, mỗi dòng lệch có hành động xử lý. */
export function ReconciliationTable({ canResolve }: { canResolve: boolean }) {
  const [page, setPage] = useState(1);
  const [open, setOpen] = useState<TreasuryReconciliation | null>(null);
  const q = useReconciliations(page);
  const meta = q.data?.meta;
  return (
    <>
      <QueryBlock
        query={q}
        blockName="Đối soát Kho bạc"
        forbiddenWhat="xem bảng đối soát Kho bạc"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{ title: "Chưa có kết quả đối soát", reason: "Đối soát tự động chạy 06:00 và 18:00 hằng ngày; kết quả sẽ hiện ở đây." }}
      >
        {(d) => (
          <div className="table-wrap" tabIndex={0} role="region" aria-label="Kết quả đối soát Kho bạc">
            <table className="table table--dense">
              <caption className="sr-only">Kết quả đối soát Kho bạc</caption>
              <thead>
                <tr>
                  {reconColumns(canResolve, setOpen).map((c) => (
                    <th key={c.key} scope="col" className={c.numeric ? "num" : undefined}>
                      {c.header}
                    </th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {(d.data ?? []).map((r) => (
                  <tr key={r.id} className={r.status && MISMATCH_STATUSES.includes(r.status) ? "fin-row--diff" : undefined}>
                    {reconColumns(canResolve, setOpen).map((c) => (
                      <td key={c.key} className={c.numeric ? "num" : undefined}>
                        {c.render(r)}
                      </td>
                    ))}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </QueryBlock>
      {meta?.total_items !== undefined ? <p className="a-hint a-pad">{formatInt(meta.total_items)} kết quả đối soát</p> : null}
      {(meta?.total_pages ?? 0) > 1 ? <Pagination page={page} totalPages={meta?.total_pages ?? 1} onChange={setPage} label="Phân trang đối soát" /> : null}
      {open ? <ResolveDialog row={open} onClose={() => setOpen(null)} /> : null}
    </>
  );
}
