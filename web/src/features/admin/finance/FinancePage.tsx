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
import { ReconExportDialog } from "./ReconExportDialog";
import {
  TREASURY_CONNECTOR,
  countOf,
  dayText,
  defaultRevenuePeriod,
  mismatchSummary,
  periodError,
  runResultText,
  treasuryUnavailable,
  type EscrowListMeta,
  type EscrowSummary,
} from "./financeView";
import { useEscrowMeta, useEscrowSummary, useMismatches, useRunReconciliation, useTreasuryConnector } from "./queries";

type TabKey = "escrow" | "revenue" | "recon" | "refund";

const TABS: readonly { key: TabKey; label: string }[] = [
  { key: "escrow", label: "Tiền đặt cọc" },
  { key: "revenue", label: "Thu ngân sách" },
  { key: "recon", label: "Đối soát kho bạc" },
  { key: "refund", label: "Hoàn trả" },
];

interface Period {
  from: string;
  to: string;
}

function Stats({ summary }: { summary: EscrowSummary | undefined }) {
  const holding = countOf(summary, "holding");
  const rev = summary?.revenue_period;
  return (
    <StatRow
      label="Số liệu tài chính"
      items={[
        {
          label: "Tiền đặt cọc đang giữ",
          value: summary ? formatPriceShort(summary.holding_total_vnd) : "—",
          note: holding !== null ? `${formatInt(holding)} khoản ở trạng thái đang giữ` : undefined,
        },
        {
          label: "Thu ngân sách trong kỳ",
          value: rev ? formatPriceShort(rev.collected_vnd) : "—",
          note: rev ? `${dayText(rev.from)} – ${dayText(rev.to)} · đã vào Kho bạc, đã đối soát` : undefined,
        },
        {
          label: "Chờ đối soát",
          value: formatInt(summary?.pending_reconciliation_count),
          note: "đơn nộp chưa khớp với Kho bạc",
        },
        {
          label: "Lệch khi đối soát",
          value: formatInt(summary?.mismatch_count),
          note: "cần cán bộ xử lý",
          tone: (summary?.mismatch_count ?? 0) > 0 ? "e" : undefined,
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
      {run.isSuccess ? (
        <span className="a-disabled__why" role="status">
          {run.data ? runResultText(run.data) : "Đã chạy đối soát."}
        </span>
      ) : null}
      {run.isError ? (
        <span className="a-disabled__why a-text-e" role="alert">
          {errorMessage(run.error)}
        </span>
      ) : null}
    </span>
  );
}

function Side({ meta, summary }: { meta: EscrowListMeta | null | undefined; summary: EscrowSummary | undefined }) {
  return (
    <>
      <Panel title="Tài khoản tạm giữ" id="fin-acct">
        <div className="a-pad fin-acct">
          <p className="lb">Số dư đang giữ</p>
          <p className="tn fin-acct__balance">{summary ? `${formatVnd(summary.holding_total_vnd)} đ` : "—"}</p>
          <dl className="a-i-sched">
            <div>
              <dt>Đơn vị thụ hưởng</dt>
              <dd>Kho bạc Nhà nước</dd>
            </div>
            <div>
              <dt>Số tài khoản</dt>
              <dd className="mono tn">{summary?.treasury_account_masked ?? meta?.treasury_account_masked ?? "Chưa cấu hình"}</dd>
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
            <li>
              <Info size={15} aria-hidden="true" />
              <span>
                <strong>Đóng tranh chấp</strong> — chỉ khi có văn bản thoả thuận của hai bên có công chứng hoặc bản án, quyết định của toà án;
                cán bộ ghi nhận căn cứ và ký số.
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
              <dd className="tn">{formatDateTime(summary?.last_reconciled_at)}</dd>
            </div>
            <div>
              <dt>Giao dịch lệch</dt>
              <dd className={(summary?.mismatch_count ?? 0) > 0 ? "tn a-text-e" : "tn"}>
                {summary ? `${formatInt(summary.mismatch_count)} chờ cán bộ xử lý` : "—"}
              </dd>
            </div>
          </dl>
        </div>
      </Panel>
    </>
  );
}

function RevenueTab({ period, onChange, summary }: { period: Period; onChange: (p: Period) => void; summary: EscrowSummary | undefined }) {
  const [draft, setDraft] = useState<Period>(period);
  const [err, setErr] = useState<string | null>(null);
  const rev = summary?.revenue_period;
  return (
    <div className="a-pad fin-revenue">
      <form
        className="fin-period"
        onSubmit={(e) => {
          e.preventDefault();
          const found = periodError(draft);
          setErr(found);
          if (!found) onChange(draft);
        }}
      >
        <div className="a-filters__field">
          <label className="field__label" htmlFor="rev-from">
            Đầu kỳ
          </label>
          <input id="rev-from" type="date" className="field__control field__control--dense" value={draft.from} onChange={(e) => setDraft({ ...draft, from: e.target.value })} />
        </div>
        <div className="a-filters__field">
          <label className="field__label" htmlFor="rev-to">
            Cuối kỳ
          </label>
          <input id="rev-to" type="date" className="field__control field__control--dense" value={draft.to} onChange={(e) => setDraft({ ...draft, to: e.target.value })} />
        </div>
        <Button type="submit" variant="secondary" size="sm">
          Xem kỳ này
        </Button>
        {err ? (
          <p className="field__error fin-filter-err" role="alert">
            {err}
          </p>
        ) : null}
      </form>
      <div>
        <p className="lb">{rev ? `Thu ngân sách ${dayText(rev.from)} – ${dayText(rev.to)}` : "Thu ngân sách trong kỳ"}</p>
        <p className="tn fin-revenue__total">{rev ? `${formatVnd(rev.collected_vnd)} đ` : "—"}</p>
        <p className="a-hint">Số đã vào tài khoản Kho bạc và đã đối soát, trong phạm vi địa bàn của bạn.</p>
      </div>
      <p className="a-hint">
        {/* CẦN CHỐT: T3.3-REVENUE-SCHEMA — cơ cấu theo khoản từ GET /admin/reports/revenue (reporting-service, Mốc 4) chưa có lược đồ phản hồi. */}
        Cơ cấu theo khoản (thuế thu nhập cá nhân, lệ phí trước bạ, phí đăng ký biến động, phí thẩm định) lấy từ báo cáo thu ngân sách của dịch
        vụ báo cáo, chưa có trên hệ thống.
      </p>
    </div>
  );
}

function ExportReconButton() {
  const can = useCan();
  const [open, setOpen] = useState(false);
  // QT-F13: quyền treasury.reconcile.read cộng export.small hoặc export.large; quản trị hệ thống không tạo được.
  if (!can("treasury.reconcile.read") || !(can("export.small") || can("export.large"))) return null;
  return (
    <>
      <Button variant="secondary" size="sm" onClick={() => setOpen(true)}>
        Xuất đối soát
      </Button>
      {open ? <ReconExportDialog onClose={() => setOpen(false)} /> : null}
    </>
  );
}

/** A-07 Tài chính và đặt cọc — theo Escrow.dc.html. */
export function FinancePage() {
  const can = useCan();
  const metaQ = useEscrowMeta();
  const [period, setPeriod] = useState<Period>(() => defaultRevenuePeriod(new Date()));
  const summaryQ = useEscrowSummary(period);
  const [tab, setTab] = useState<TabKey>("escrow");
  const summary = summaryQ.data?.data;
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Tiền đặt cọc giữ tại tài khoản Kho bạc Nhà nước · sàn không giữ tiền</p>}
        actions={
          <>
            <ExportReconButton />
            <RunButton lastAt={summary?.last_reconciled_at} />
          </>
        }
      />
      <QueryBlock query={summaryQ} blockName="Tài chính và đặt cọc" forbiddenWhat="xem tiền đặt cọc">
        {() => (
          <>
            <Stats summary={summary} />
            {can("treasury.reconcile.read") ? <MismatchAlert onOpen={() => setTab("recon")} /> : null}
            <div className="a-i-grid">
              <div className="a-i-main">
                <section className="cd a-block" aria-label="Tài chính và đặt cọc">
                  <div className="a-block__head a-block__head--tabs">
                    <Tabs items={TABS} value={tab} onChange={setTab} label="Nhóm thông tin tài chính" idPrefix="fin" />
                  </div>
                  <div id="fin-panel" role="tabpanel" aria-labelledby={`fin-tab-${tab}`} className="fin-panel">
                    {tab === "escrow" ? <EscrowTable canRecordDispute={can("escrow.dispute.record")} /> : null}
                    {tab === "refund" ? <EscrowTable fixed={["refunded"]} /> : null}
                    {tab === "recon" ? <ReconciliationTable canResolve={can("escrow.manual_match")} /> : null}
                    {tab === "revenue" ? <RevenueTab period={period} onChange={setPeriod} summary={summary} /> : null}
                  </div>
                </section>
              </div>
              <div className="a-i-side">
                <Side meta={metaQ.data} summary={summary} />
              </div>
            </div>
          </>
        )}
      </QueryBlock>
    </>
  );
}
