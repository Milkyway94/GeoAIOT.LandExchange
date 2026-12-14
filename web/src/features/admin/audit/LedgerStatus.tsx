"use client";

import { useQuery } from "@tanstack/react-query";
import { api } from "@/api/client";
import { ApiError, errorMessage, unwrap } from "@/api/errors";
import { Badge, ErrorState, ForbiddenState, LoadingState } from "@/design";
import { formatDateTime, formatInt } from "@/lib/format";
import { checkLedger, validatorView, type LedgerLayer } from "../common/anchor";
import { ANCHOR_ROLE_LABEL, NETWORK_LABEL } from "../common/labels";

const LAYER_NO: Readonly<Record<string, number>> = { local_hash_chain: 1, besu: 2, ndachain: 3 };
type StatusView = { label: string; tone: "ok" | "w" | "e" | "m" };
const NOT_CONNECTED: StatusView = { label: "Chưa kết nối", tone: "m" };
const STATUS_VIEW: Readonly<Record<string, StatusView>> = {
  healthy: { label: "Ổn định", tone: "ok" },
  degraded: { label: "Chậm", tone: "w" },
  down: { label: "Mất kết nối", tone: "e" },
  not_connected: NOT_CONNECTED,
};

export function useLedgerStatus() {
  return useQuery({ queryKey: ["admin", "ledger-status"], queryFn: () => unwrap(api.blockchain.GET("/admin/ledger/status")), retry: false });
}

/** Mô tả hàng đợi ghi mốc của một lớp; 0 thì nói rõ không còn bản ghi chờ (UI-28). */
export function pendingText(l: LedgerLayer): string {
  if (l.role === null || l.role === undefined) return "Theo lộ trình";
  if (!l.pending_count) return "Không còn bản ghi chờ";
  return `${formatInt(l.pending_count)} bản ghi chờ ghi mốc${l.oldest_pending_at ? `, cũ nhất ${formatDateTime(l.oldest_pending_at)}` : ""}`;
}

/** "3/4 validator trực tuyến"; chưa đọc được số đang trả lời thì nói rõ, không suy từ tổng số. */
export function validatorText(l: LedgerLayer): string | null {
  const v = validatorView(l);
  if (v.kind === "none") return null;
  if (v.kind === "unknown") return `${formatInt(v.total)} validator · chưa đọc được số đang trực tuyến`;
  return `${formatInt(v.online)}/${formatInt(v.total)} validator trực tuyến`;
}

function roleText(l: LedgerLayer): string {
  return l.role ? ANCHOR_ROLE_LABEL[l.role] : "Theo lộ trình";
}

/** Bảng trạng thái ba lớp sổ cái (UI-28) ở A-10. Chỉ đọc; không có nút đổi lớp chính hay tắt ghi mốc. */
export function LedgerStatusTable() {
  const q = useLedgerStatus();
  if (q.isPending) return <LoadingState label="Đang tải trạng thái sổ cái" lines={3} />;
  if (q.isError) {
    if (q.error instanceof ApiError && q.error.kind === "forbidden") return <ForbiddenState what="xem trạng thái sổ cái" />;
    return <ErrorState blockName="Trạng thái sổ cái" message={errorMessage(q.error)} onRetry={() => void q.refetch()} />;
  }
  const status = q.data.data;
  if (!status) return <ErrorState blockName="Trạng thái sổ cái" message="Phản hồi không có dữ liệu trạng thái sổ cái." onRetry={() => void q.refetch()} />;
  const check = checkLedger(status);
  if (!check.ok) return <ErrorState blockName="Trạng thái sổ cái" message={check.reason} onRetry={() => void q.refetch()} />;
  return (
    <>
      {status.phase_label ? <p className="a-hint">Giai đoạn hiện tại: {status.phase_label}</p> : null}
      <ul className="a-ledger">
        {check.layers.map((l) => {
          const v = STATUS_VIEW[l.status] ?? NOT_CONNECTED;
          return (
            <li key={l.network} className={l.role === "primary" ? "a-ledger__row a-ledger__row--primary" : "a-ledger__row"}>
              <div className="a-ledger__head">
                <span className="a-ledger__name">
                  Lớp {LAYER_NO[l.network]} — {NETWORK_LABEL[l.network]}
                </span>
                <Badge tone={l.role === "primary" ? "i" : "m"}>{roleText(l)}</Badge>
                <Badge tone={v.tone}>{v.label}</Badge>
              </div>
              <p className="a-sub tn">
                {l.consensus ? `${l.consensus} · ` : ""}
                {validatorText(l) ? `${validatorText(l)} · ` : ""}
                Ghi mốc gần nhất: {formatDateTime(l.last_anchored_at)} · {pendingText(l)}
              </p>
              <QuorumAlert l={l} />
            </li>
          );
        })}
      </ul>
    </>
  );
}

/** Dưới ngưỡng đồng thuận thì lớp không ghi được khối mới: cảnh báo mức cao, bản ghi nằm chờ trong hàng đợi. */
function QuorumAlert({ l }: { l: LedgerLayer }) {
  const v = validatorView(l);
  if (v.kind !== "known" || !v.belowQuorum) return null;
  return (
    <p className="a-text-e" role="alert">
      Chỉ {formatInt(v.online)}/{formatInt(v.total)} validator trực tuyến, dưới ngưỡng đồng thuận {formatInt(v.quorum)}: lớp này không ghi được
      mốc mới. Bản ghi nằm chờ trong hàng đợi, nghiệp vụ vẫn chạy.
    </p>
  );
}

/** Dòng sổ cái trong khối "Trạng thái hệ thống" ở A-01 (V1 G8). */
export function LedgerHealthRows() {
  const q = useLedgerStatus();
  if (q.isPending) return <li className="a-health__row a-health__row--note">Đang tải trạng thái sổ cái…</li>;
  if (q.isError) {
    const forbidden = q.error instanceof ApiError && q.error.kind === "forbidden";
    return (
      <li className="a-health__row">
        <span className="a-health__name">
          <span className="a-dot a-dot--none" aria-hidden="true" />
          Sổ cái
        </span>
        <span className="a-health__status a-health__status--none">{forbidden ? "Vai trò này không xem trạng thái sổ cái" : "Không xác định — lỗi tải dữ liệu"}</span>
      </li>
    );
  }
  const status = q.data.data;
  const check = status ? checkLedger(status) : { ok: false as const, reason: "" };
  if (!check.ok) {
    return (
      <li className="a-health__row">
        <span className="a-health__name">
          <span className="a-dot a-dot--e" aria-hidden="true" />
          Sổ cái
        </span>
        <span className="a-health__status a-health__status--e">Lỗi dữ liệu trạng thái sổ cái</span>
      </li>
    );
  }
  return (
    <>
      {check.layers
        .filter((l) => l.role)
        .map((l) => {
          const v = STATUS_VIEW[l.status] ?? NOT_CONNECTED;
          const tone = v.tone === "m" ? "none" : v.tone;
          return (
            <li key={l.network} className="a-health__row">
              <span className="a-health__name">
                <span className={`a-dot a-dot--${tone}`} aria-hidden="true" />
                {NETWORK_LABEL[l.network]} ({roleText(l).toLowerCase()}){l.consensus ? ` — ${l.consensus}` : ""}
              </span>
              <span className={`a-health__status a-health__status--${tone}`}>
                {v.label}
                {validatorText(l) ? ` · ${validatorText(l)}` : ""} · {pendingText(l)}
              </span>
            </li>
          );
        })}
    </>
  );
}

/** Dòng không có nguồn dữ liệu trong hợp đồng: nói rõ, không hiển thị trạng thái giả (V1 G8). */
export function NoSourceRow({ name }: { name: string }) {
  return (
    <li className="a-health__row">
      <span className="a-health__name">
        <span className="a-dot a-dot--none" aria-hidden="true" />
        {name}
      </span>
      <span className="a-health__status a-health__status--none">Chưa có nguồn dữ liệu</span>
    </li>
  );
}
