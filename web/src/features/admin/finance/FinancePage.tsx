"use client";

import "../integrations/integrations.css";
import "./finance.css";
import { AlertTriangle, CheckCircle2, Info } from "lucide-react";
import { useState } from "react";
import { errorMessage } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Button, Tabs } from "@/design";
import { formatDateTime, formatInt, formatPriceShort, formatVnd } from "@/lib/format";
import { DisabledAction, PageBar, Panel, StatRow } from "../common/ui";
import { useCan } from "../common/useCan";
import { EscrowTable, ReconciliationTable } from "./FinanceTables";
import { TREASURY_CONNECTOR, mismatchSummary, treasuryUnavailable, type EscrowListMeta } from "./financeView";
import { useEscrowMeta, useMismatches, useRunReconciliation, useTreasuryConnector } from "./queries";

type TabKey = "escrow" | "revenue" | "recon" | "refund";

const TABS: readonly { key: TabKey; label: string }[] = [
  { key: "escrow", label: "Tiền đặt cọc" },
  { key: "revenue", label: "Thu ngân sách" },
  { key: "recon", label: "Đối soát kho bạc" },
  { key: "refund", label: "Hoàn trả" },
];

function Stats({ meta }: { meta: EscrowListMeta | null | undefined }) {
  return (
    <StatRow
      label="Số liệu tài chính"
      items={[
        {
          label: "Tiền đặt cọc đang giữ",
          value: meta?.holding_total_vnd !== undefined ? formatPriceShort(meta.holding_total_vnd) : "—",
          note: meta?.holding_count !== undefined ? `${formatInt(meta.holding_count)} giao dịch ở bước đặt cọc` : undefined,
        },
        // CẦN CHỐT: T3.3-REVENUE-SCHEMA — GET /admin/reports/revenue (reporting-service, Mốc 4) chưa có lược đồ phản hồi.
        { label: "Thu ngân sách tháng này", value: "—", note: "chờ báo cáo thu ngân sách" },
        {
          label: "Chờ đối soát",
          value: formatInt(meta?.pending_reconciliation_count),
          note: "giao dịch nộp chưa khớp với Kho bạc",
        },
        {
          label: "Lệch khi đối soát",
          value: formatInt(meta?.mismatch_count),
          note: "cần cán bộ xử lý",
          tone: (meta?.mismatch_count ?? 0) > 0 ? "e" : undefined,
        },
      ]}
    />
  );
}

function MismatchAlert({ onOpen }: { onOpen: () => void }) {
  const q = useMismatches();
  const total = q.data?.meta?.total_items ?? q.data?.data?.length ?? 0;
  // Không có giao dịch lệch thì ẩn khối cảnh báo (docs/07 A-07, trạng thái rỗng).
  if (!q.isSuccess || total === 0) return null;
  return (
    <div className="cd fin-alert" role="alert">
      <AlertTriangle size={18} aria-hidden="true" className="fin-alert__icon" />
      <div className="fin-alert__body">
        <p className="fin-alert__title">{formatInt(total)} giao dịch lệch khi đối soát với Kho bạc</p>
        <p className="a-hint">{mismatchSummary(q.data.data ?? [])}</p>
      </div>
      <Button size="sm" onClick={onOpen}>
        Xử lý
      </Button>
    </div>
  );
}

function RunButton({ lastAt }: { lastAt: string | null | undefined }) {
  const can = useCan();
  const run = useRunReconciliation();
  const conn = useTreasuryConnector();
  const treasury = conn.data?.data?.find((c) => c.code === TREASURY_CONNECTOR);
  if (!can("treasury.reconcile.run")) return null;
  if (treasury && treasuryUnavailable(treasury.status)) {
    return (
      <DisabledAction
        variant="primary"
        label="Chạy đối soát kho bạc"
        reason={`Đầu nối Kho bạc đang lỗi. Lần đối soát thành công cuối: ${formatDateTime(lastAt ?? treasury.last_sync_at)}.`}
      />
    );
  }
  return (
    <span className="a-disabled">
      <Button size="sm" onClick={() => run.mutate()} disabled={run.isPending}>
        {run.isPending ? "Đang chạy đối soát…" : "Chạy đối soát kho bạc"}
      </Button>
      {run.isSuccess ? <span className="a-disabled__why" role="status">Đã gửi yêu cầu chạy đối soát.</span> : null}
      {run.isError ? (
        <span className="a-disabled__why a-text-e" role="alert">
          {errorMessage(run.error)}
        </span>
      ) : null}
    </span>
  );
}

function Side({ meta }: { meta: EscrowListMeta | null | undefined }) {
  return (
    <>
      <Panel title="Tài khoản tạm giữ" id="fin-acct">
        <div className="a-pad fin-acct">
          <p className="lb">Số dư đang giữ</p>
          <p className="tn fin-acct__balance">{meta?.holding_total_vnd !== undefined ? `${formatVnd(meta.holding_total_vnd)} đ` : "—"}</p>
          <dl className="a-i-sched">
            <div>
              <dt>Đơn vị thụ hưởng</dt>
              <dd>Kho bạc Nhà nước</dd>
            </div>
            <div>
              <dt>Số tài khoản</dt>
              <dd className="mono tn">{meta?.treasury_account_masked ?? "—"}</dd>
            </div>
            <div>
              <dt>Đối soát tự động</dt>
              <dd>Hằng ngày 06:00 và 18:00</dd>
            </div>
          </dl>
          <p className="fin-note">
            Sàn không có quyền rút tiền. Giải ngân hoặc hoàn trả đều do Kho bạc thực hiện; sàn chỉ ghi nhận theo trạng thái hồ sơ trên hệ
            thống.
          </p>
        </div>
      </Panel>
      <Panel title="Quy tắc xử lý tiền cọc" id="fin-rules" mock={false}>
        <div className="a-pad">
          <ul className="a-list a-i-rules fin-rules">
            <li>
              <CheckCircle2 size={15} aria-hidden="true" />
              <span>
                <strong>Ký hợp đồng thành công</strong> — giải ngân cho bên chuyển nhượng trong 2 ngày làm việc.
              </span>
            </li>
            <li>
              <Info size={15} aria-hidden="true" />
              <span>
                <strong>Quá 30 ngày chưa ký</strong> — hệ thống cảnh báo, cán bộ liên hệ hai bên trước khi xử lý.
              </span>
            </li>
            <li>
              <AlertTriangle size={15} aria-hidden="true" />
              <span>
                {/* QD-COC-01 (docs/13 mục 13.2): hồ sơ tạm dừng không tự hoàn trả cọc; xử lý sau tạm dừng theo CC-121, CC-30. */}
                <strong>Giao dịch bị tạm dừng</strong> do tranh chấp, ngăn chặn hoặc lệch dữ liệu — tiền giữ nguyên tại Kho bạc, hệ thống không
                tự hoàn trả.
              </span>
            </li>
          </ul>
          <p className="fin-note">
            Sàn không phán quyết tranh chấp về tiền cọc giữa hai bên. Trường hợp các bên không thống nhất, tiền giữ nguyên tại Kho bạc cho
            đến khi có thoả thuận hoặc phán quyết của toà.
          </p>
        </div>
      </Panel>
      <Panel title="Đối soát gần nhất" id="fin-last">
        <div className="a-pad">
          <dl className="a-i-sched">
            <div>
              <dt>Thời điểm</dt>
              <dd className="tn">{formatDateTime(meta?.last_reconciled_at)}</dd>
            </div>
            <div>
              <dt>Giao dịch lệch</dt>
              <dd className={(meta?.mismatch_count ?? 0) > 0 ? "tn a-text-e" : "tn"}>
                {meta?.mismatch_count !== undefined ? `${formatInt(meta.mismatch_count)} chờ cán bộ xử lý` : "—"}
              </dd>
            </div>
          </dl>
        </div>
      </Panel>
    </>
  );
}

/** A-07 Tài chính và đặt cọc — theo Escrow.dc.html. */
export function FinancePage() {
  const can = useCan();
  const metaQ = useEscrowMeta();
  const [tab, setTab] = useState<TabKey>("escrow");
  const meta = metaQ.data;
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Tiền đặt cọc giữ tại tài khoản Kho bạc Nhà nước · sàn không giữ tiền</p>}
        actions={
          <>
            {/* CẦN CHỐT: T3.3-RECON-EXPORT — chk_export_report_code chưa có mã cho bảng đối soát Kho bạc. */}
            <DisabledAction label="Xuất đối soát" reason="Đặc tả kết xuất chưa có mã báo cáo cho bảng đối soát Kho bạc." />
            <RunButton lastAt={meta?.last_reconciled_at} />
          </>
        }
      />
      <QueryBlock query={metaQ} blockName="Tài chính và đặt cọc" forbiddenWhat="xem tiền đặt cọc">
        {() => (
          <>
            <Stats meta={meta} />
            {can("treasury.reconcile.read") ? <MismatchAlert onOpen={() => setTab("recon")} /> : null}
            <div className="a-i-grid">
              <div className="a-i-main">
                <section className="cd a-block" aria-label="Tài chính và đặt cọc">
                  <div className="a-block__head a-block__head--tabs">
                    <Tabs items={TABS} value={tab} onChange={setTab} label="Nhóm thông tin tài chính" idPrefix="fin" />
                  </div>
                  <div id="fin-panel" role="tabpanel" aria-labelledby={`fin-tab-${tab}`} className="fin-panel">
                    {tab === "escrow" ? <EscrowTable /> : null}
                    {tab === "refund" ? <EscrowTable fixed={["refunded"]} /> : null}
                    {tab === "recon" ? <ReconciliationTable canResolve={can("escrow.manual_match")} /> : null}
                    {tab === "revenue" ? (
                      <div className="a-pad">
                        <p className="a-hint">
                          Thu ngân sách theo khoản (thuế thu nhập cá nhân, lệ phí trước bạ, phí đăng ký biến động, phí thẩm định) lấy từ báo cáo
                          thu ngân sách của dịch vụ báo cáo, chưa có trên hệ thống. Số liệu chỉ tính khoản đã vào tài khoản Kho bạc và đã đối soát.
                        </p>
                      </div>
                    ) : null}
                  </div>
                </section>
              </div>
              <div className="a-i-side">
                <Side meta={meta} />
              </div>
            </div>
          </>
        )}
      </QueryBlock>
    </>
  );
}
