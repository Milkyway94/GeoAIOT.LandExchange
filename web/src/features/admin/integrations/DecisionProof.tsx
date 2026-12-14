"use client";

// Bằng chứng ghi mốc của quyết định xử lý lỗi đồng bộ: SyncError.resolution_audit_log_id là id dòng nhật ký
// quyết định, cũng là khoá ghi mốc (docs/04 QT-I9). Mở GET /admin/audit-logs/{id}/proof khi người xem có
// audit.read, hoặc audit.read_own và quyết định là của chính mình (docs/04 mục 3.13, task T2.C8). Không có mã
// thì không hiện mã; không bao giờ mã giả.
// CẦN CHỐT: CC-187 — cán bộ xác thực xem bằng chứng quyết định của cán bộ khác; mặc định không.
import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { ApiError, errorMessage, unwrap } from "@/api/errors";
import { Button } from "@/design";
import { formatInt } from "@/lib/format";
import { ANCHOR_PENDING_TEXT, anchorDisplay } from "../common/anchor";
import { useOfficer } from "@/layout/useOfficer";
import { useCan } from "../common/useCan";

/** Câu hiển thị khi không được xem bằng chứng (không có mã quyền, hoặc máy chủ trả 404 ngoài phạm vi đọc). */
export const PROOF_NOT_VIEWABLE_TEXT = "Không có quyền xem bằng chứng ghi mốc của quyết định này.";

/**
 * Được mở bằng chứng ghi mốc của quyết định: audit.read (theo phạm vi, máy chủ kiểm), hoặc audit.read_own
 * khi người quyết định là chính người xem. Đây chỉ là ẩn thao tác; quyền thực thi ở máy chủ.
 */
export function canViewDecisionProof(perms: readonly string[], selfId: string | undefined, deciderId: string | null | undefined): boolean {
  if (perms.includes("audit.read")) return true;
  return perms.includes("audit.read_own") && Boolean(selfId) && selfId === deciderId;
}

function ProofBody({ auditLogId }: { auditLogId: string }) {
  const q = useQuery({
    queryKey: ["admin", "audit-proof", auditLogId],
    queryFn: () => unwrap(api.blockchain.GET("/admin/audit-logs/{id}/proof", { params: { path: { id: auditLogId } } })),
  });
  if (q.isPending) return <p className="a-hint" role="status">Đang tải bằng chứng ghi mốc…</p>;
  if (q.isError) {
    const notApplicable = q.error instanceof ApiError && q.error.code === "LEDGER_RECORD_NOT_APPLICABLE";
    // 404 NOT_FOUND: dòng nằm ngoài phạm vi đọc của người xem, máy chủ không lộ dòng có tồn tại hay không.
    const notViewable = !notApplicable && q.error instanceof ApiError && q.error.kind === "not_found";
    const forbidden = q.error instanceof ApiError && q.error.kind === "forbidden";
    if (notViewable || forbidden) {
      return (
        <p className="a-hint" role="alert">
          {PROOF_NOT_VIEWABLE_TEXT}
        </p>
      );
    }
    return (
      <p className={notApplicable ? "a-hint" : "field__error"} role="alert">
        {notApplicable ? "Bản ghi này không thuộc diện ghi mốc lên sổ cái." : errorMessage(q.error)}
      </p>
    );
  }
  const proof = q.data.data;
  if (!proof) return <p className="a-hint">Máy chủ chưa trả bằng chứng.</p>;
  const confirmed = proof.anchors.map((a) => ({ a, v: anchorDisplay(a) })).filter((x) => x.v.kind === "confirmed");
  if (proof.anchor_status === "pending" || confirmed.length === 0) {
    return (
      <p>
        <span className="bd bd-w">{ANCHOR_PENDING_TEXT}</span>
        {proof.hash_chain_seq !== null && proof.hash_chain_seq !== undefined ? (
          <span className="a-sub tn"> · đã nối chuỗi băm nội bộ, thứ tự {formatInt(proof.hash_chain_seq)}</span>
        ) : null}
      </p>
    );
  }
  return (
    <dl className="a-kv a-kv--stack">
      <div>
        <dt>Mã băm bản ghi</dt>
        <dd className="mono a-anchor__code">{proof.record_hash}</dd>
      </div>
      {confirmed.map(({ a, v }) =>
        v.kind === "confirmed" ? (
          <div key={`${a.network}-${a.id ?? v.code}`}>
            <dt>
              {v.codeLabel} — {v.networkLabel}
            </dt>
            <dd className="mono a-anchor__code">{v.code}</dd>
          </div>
        ) : null,
      )}
    </dl>
  );
}

export function DecisionProof({ auditLogId, deciderId }: { auditLogId: string; deciderId?: string | null }) {
  const can = useCan();
  const me = useOfficer();
  const [open, setOpen] = useState(false);
  const perms = me.data?.permissions ?? [];
  const viewable = canViewDecisionProof(perms, me.data?.id, deciderId);
  return (
    <div className="a-stack">
      <p className="a-sub">
        Dòng nhật ký quyết định: <span className="mono">{auditLogId}</span>
      </p>
      {viewable ? (
        <>
          <div>
            <Button variant="secondary" size="sm" aria-expanded={open} onClick={() => setOpen((x) => !x)}>
              {open ? "Ẩn bằng chứng ghi mốc" : "Xem bằng chứng ghi mốc"}
            </Button>
          </div>
          {open ? <ProofBody auditLogId={auditLogId} /> : null}
        </>
      ) : can("audit.read_own") ? (
        <p className="a-hint">{PROOF_NOT_VIEWABLE_TEXT}</p>
      ) : null}
    </div>
  );
}
