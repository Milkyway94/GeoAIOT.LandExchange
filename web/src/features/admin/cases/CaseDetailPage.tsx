"use client";

import Link from "next/link";
import { useState } from "react";
import { QueryBlock } from "@/components/QueryBlock";
import { CaseComplaintsNote } from "@/features/complaints/ComplaintsEntry";
import { Badge, Button, ButtonLink, CaseStateBadge, StepProgress, WipBlock } from "@/design";
import { displayStep, progressSteps } from "@/design/status/caseStep";
import { formatDate, formatInt } from "@/lib/format";
import { UnitName } from "../common/UnitName";
import { AnchorBlock } from "../common/AnchorBlock";
import { Article55Panel } from "../common/Article55Panel";
import { CASE_TYPE_LABEL, RISK_FLAG_LABEL } from "../common/labels";
import { useCan } from "../common/useCan";
import { DisabledAction, Panel } from "../common/ui";
import { OutcomeNote, RejectDialog, SupplementDialog, type DecisionOutcome } from "../verify/DecisionDialogs";
import { AssignDialog, NoteDialog, type AssignRole } from "./AssignDialogs";
import { ConfirmUnitDialog, SuspendDialog } from "./CaseDialogs";
import { ReceiveButton } from "./ReceiveButton";
import { CompleteRegistrationDialog, StartRegistrationDialog } from "./RegistrationDialogs";
import { registrationActionOf, registrationBlocker } from "./registration";
import { daysText, responsibleOfficer } from "./caseFinance";
import { DocumentsSection, HistorySection, ParcelHistory, ParcelSection, PartiesSection, PriceSection, RestrictionsNote } from "./CaseSections";
import { slaLabel, useCaseDetail, useVerification, type OfficerCaseDetail } from "./queries";

type Open = "reject" | "supplement" | "suspend" | "unit" | "assign" | "note" | "reg_start" | "reg_complete" | null;
const DECIDABLE: readonly string[] = ["verifying", "received", "submitted"];

function Header({ d, onOpen }: { d: OfficerCaseDetail; onOpen: (o: Open) => void }) {
  const can = useCan();
  const sla = slaLabel(d, new Date());
  const step = displayStep(d.state ?? "draft", d.step_no);
  return (
    <div className="cd a-case-head">
      <nav aria-label="Vị trí" className="a-crumb">
        <Link href="/admin/ho-so">Hồ sơ giao dịch</Link> / <span className="mono">{d.case_code}</span>
      </nav>
      <div className="a-case-head__row">
        <div>
          <p className="a-case-head__title">
            <span className="mono a-case-code">{d.case_code}</span>
            {d.state && d.case_type ? <CaseStateBadge state={d.state} caseType={d.case_type} /> : null}
            <Badge tone={sla.tone}>{sla.text}</Badge>
          </p>
          <p className="a-sub tn">
            {d.case_type ? CASE_TYPE_LABEL[d.case_type] : "—"} · Thửa {d.parcel?.parcel_code ?? "—"} · <UnitName unit={d.parcel?.admin_unit} /> · Nộp{" "}
            {formatDate(d.submitted_at)}
          </p>
        </div>
        <div className="a-pagebar__actions">
          {/* docs/07 cuối mục 3, mục 1: kết xuất bản in (case.print) chưa có endpoint. */}
          <DisabledAction label="In hồ sơ" reason="Chưa có endpoint kết xuất bản in hồ sơ (docs/07 mục 3, CẦN CHỐT)." />
          {can("case.internal_note") ? (
            <Button variant="secondary" size="sm" onClick={() => onOpen("note")}>
              Ghi chú
            </Button>
          ) : null}
          {can("case.reassign") ? (
            <Button variant="secondary" size="sm" onClick={() => onOpen("assign")}>
              Phân công lại
            </Button>
          ) : null}
        </div>
      </div>
      {d.case_type ? <StepProgress steps={progressSteps(d.case_type, step, "main")} label="Các bước của hồ sơ" /> : null}
    </div>
  );
}

/**
 * Bước 7 (QT-F14, QT-F15): "Bắt đầu đăng ký biến động" ở contract_signing, "Hoàn tất đăng ký" ở registering; chỉ khi có
 * case.register. Trạng thái khác hoặc thiếu quyền: không hiện nút.
 */
function RegistrationAction({ d, onOpen }: { d: OfficerCaseDetail; onOpen: (o: Open) => void }) {
  const can = useCan();
  const action = registrationActionOf(d.state);
  if (!action || !can("case.register")) return null;
  const status = d.parcel_detail?.address_resolution_status;
  const blocker = registrationBlocker(action, {
    addressNeedsUnit: status === "needs_manual" || status === "unresolved",
    fees: d.fees?.items ?? [],
  });
  const label = action === "start" ? "Bắt đầu đăng ký biến động" : "Hoàn tất đăng ký";
  if (blocker) return <DisabledAction variant="primary" label={label} reason={blocker} />;
  return (
    <Button size="sm" onClick={() => onOpen(action === "start" ? "reg_start" : "reg_complete")}>
      {label}
    </Button>
  );
}

function Sidebar({ d, onOpen, onDone }: { d: OfficerCaseDetail; onOpen: (o: Open) => void; onDone: (o: DecisionOutcome) => void }) {
  const officer = responsibleOfficer(d.assignment?.officer ?? d.assigned_officer, d.history);
  const can = useCan();
  const decidable = DECIDABLE.includes(d.state ?? "");
  const lowPrice = (d.risk_flags ?? []).find((f) => f.flag_code === "low_price" && f.status === "open");
  return (
    <aside className="a-case__side">
      <Panel title="Hành động" id="a-cd-actions" mock={false}>
        <div className="a-stack a-pad">
          {/* Tiếp nhận (bước 2): chỉ khi submitted và có case.intake; không hiện nút tắt (docs/07 A-03). */}
          {can("case.intake") && d.state === "submitted" ? <ReceiveButton detail={d} onDone={onDone} /> : null}
          {can("case.approve") && d.state === "verifying" ? (
            <ButtonLink size="sm" href={`/admin/xac-thuc/${encodeURIComponent(d.case_code ?? "")}`}>
              Mở xác thực pháp lý để duyệt
            </ButtonLink>
          ) : null}
          {can("case.request_supplement") && decidable ? (
            <Button variant="secondary" size="sm" onClick={() => onOpen("supplement")}>
              Yêu cầu bổ sung hồ sơ
            </Button>
          ) : null}
          {can("case.suspend") && decidable ? (
            <Button variant="secondary" size="sm" onClick={() => onOpen("suspend")}>
              Tạm dừng (tranh chấp)
            </Button>
          ) : null}
          {can("case.reject") && decidable ? (
            <Button variant="secondary" size="sm" className="btn--danger" onClick={() => onOpen("reject")}>
              Từ chối hồ sơ
            </Button>
          ) : null}
          <RegistrationAction d={d} onOpen={onOpen} />
          {!decidable && !(can("case.register") && registrationActionOf(d.state)) ? (
            <p className="a-hint">Hồ sơ ở trạng thái này không có quyết định nào cần thực hiện tại đây.</p>
          ) : null}
          <CaseComplaintsNote caseCode={d.case_code} />
          <p className="a-hint">Từ chối phải chọn lý do theo mẫu chuẩn và nêu căn cứ pháp lý — công dân có quyền khiếu nại trong 30 ngày.</p>
        </div>
      </Panel>
      <Panel title="Thời hạn xử lý" id="a-cd-sla" mock={false}>
        <dl className="a-kv a-pad">
          <div><dt>Định mức bước hiện tại</dt><dd className="tn">{daysText(d.sla?.step_limit_working_days, "ngày làm việc")}</dd></div>
          <div><dt>Đã xử lý</dt><dd className="tn">{daysText(d.sla?.elapsed_working_days)}</dd></div>
          <div><dt>Tổng thời gian hồ sơ</dt><dd className="tn">{daysText(d.sla?.total_elapsed_days)}</dd></div>
        </dl>
      </Panel>
      <Panel title="Cán bộ phụ trách" id="a-cd-officer" mock={false}>
        <div className="a-pad">
          <p className="a-party__name">{officer?.name ?? "Chưa phân công"}</p>
          <p className="a-sub">{officer?.unit ?? ""}{officer?.fromHistory ? " · theo nhật ký xử lý" : ""}</p>
          {d.assignment?.officer_open_case_count !== undefined ? (
            <p className="a-hint tn">
              Đang giữ {formatInt(d.assignment.officer_open_case_count)} hồ sơ, trong đó {formatInt(d.assignment.officer_breached_case_count)} quá hạn.
            </p>
          ) : null}
        </div>
      </Panel>
      <Panel title="Cờ rủi ro về giá" id="a-cd-risk" mock={false}>
        <div className="a-pad">
          {lowPrice ? <Badge tone="e">{RISK_FLAG_LABEL.low_price}</Badge> : <Badge tone="ok">Không gắn cờ</Badge>}
          <p className="a-hint">Giá các bên khai báo so với bảng giá đất nhân hệ số K. Chi tiết ở mục Giá, thuế và lệ phí.</p>
          {(d.risk_flags ?? []).filter((f) => f.flag_code !== "low_price").map((f) => (
            <p key={f.id} className="a-text-w">{f.flag_code ? RISK_FLAG_LABEL[f.flag_code] : ""}{f.message ? ` — ${f.message}` : ""}</p>
          ))}
        </div>
      </Panel>
      <WipBlock
        title="AI thẩm định giá"
        description="Đối chiếu giá các bên khai báo với các giao dịch tương đồng đã hoàn tất và nêu điểm nghi vấn để cán bộ rà soát. Bổ trợ cho cờ rủi ro về giá, không thay thế kết luận của cán bộ."
      />
      <Panel title="Ghi mốc sổ cái" id="a-cd-anchor" mock={false}>
        <div className="a-pad">
          <AnchorBlock anchor={d.blockchain_anchor} />
        </div>
      </Panel>
      <ParcelHistory d={d} />
    </aside>
  );
}

function Article55Block({ d }: { d: OfficerCaseDetail }) {
  const v = useVerification(d.id);
  return (
    <Panel title="Điều kiện pháp lý" id="a-cd-a55">
      <div className="a-pad">
        <QueryBlock query={v} blockName="Điều kiện pháp lý" forbiddenWhat="xem kết quả kiểm Điều 55">
          {(x) => <Article55Panel conditions={x.conditions ?? d.article55} supplementary={x.supplementary_checks} />}
        </QueryBlock>
        <RestrictionsNote d={d} />
      </div>
    </Panel>
  );
}

/** Vai trò của phân công hiện hành; chưa có thì suy theo bước (tiếp nhận trước bước xác thực). */
function assignRoleOf(d: OfficerCaseDetail): AssignRole {
  const r = d.assignment?.role_code;
  if (r === "receiving_officer" || r === "verification_officer") return r;
  return d.state === "submitted" ? "receiving_officer" : "verification_officer";
}

/** A-03 Chi tiết hồ sơ (góc nhìn quản trị) — theo CaseDetail.dc.html. */
export function CaseDetailPage({ caseCode }: { caseCode: string }) {
  const query = useCaseDetail(caseCode);
  const can = useCan();
  const [open, setOpen] = useState<Open>(null);
  const [outcome, setOutcome] = useState<DecisionOutcome | null>(null);
  const done = (o: DecisionOutcome) => {
    setOpen(null);
    setOutcome(o);
  };
  return (
    <QueryBlock query={query} blockName="Chi tiết hồ sơ" forbiddenWhat="xem hồ sơ này">
      {(d) => {
        const target = { id: d.id ?? "", caseCode: d.case_code ?? caseCode, version: d.version };
        const candidates = (d.parcel_detail?.admin_unit_candidates ?? []).flatMap((c) => (c.admin_unit ? [{ code: c.admin_unit.code, name: c.admin_unit.name ?? c.admin_unit.code }] : []));
        return (
          <>
            <Header d={d} onOpen={setOpen} />
            {outcome ? <OutcomeNote outcome={outcome} onDismiss={() => setOutcome(null)} /> : null}
            <div className="a-case">
              <div className="a-case__main">
                <ParcelSection d={d} onConfirmUnit={() => setOpen("unit")} canResolve={can("parcel.admin_unit.resolve")} />
                <PartiesSection d={d} />
                <PriceSection d={d} />
                <Article55Block d={d} />
                <DocumentsSection d={d} />
                <HistorySection d={d} />
              </div>
              <Sidebar d={d} onOpen={setOpen} onDone={done} />
            </div>
            {open === "reject" ? <RejectDialog target={target} onClose={() => setOpen(null)} onDone={done} /> : null}
            {open === "supplement" ? <SupplementDialog target={target} onClose={() => setOpen(null)} onDone={done} /> : null}
            {open === "assign" ? (
              <AssignDialog
                target={target}
                role={assignRoleOf(d)}
                currentOfficerId={d.assignment?.officer?.id ?? d.assigned_officer?.id}
                onClose={() => setOpen(null)}
                onDone={done}
              />
            ) : null}
            {open === "note" ? <NoteDialog target={target} onClose={() => setOpen(null)} onDone={done} /> : null}
            {open === "reg_start" ? <StartRegistrationDialog target={target} detail={d} onClose={() => setOpen(null)} onDone={done} /> : null}
            {open === "reg_complete" ? <CompleteRegistrationDialog target={target} detail={d} onClose={() => setOpen(null)} onDone={done} /> : null}
            {open === "suspend" ? <SuspendDialog target={target} onClose={() => setOpen(null)} onDone={done} /> : null}
            {open === "unit" && d.parcel_detail?.id ? (
              <ConfirmUnitDialog parcelId={d.parcel_detail.id} parcelCode={d.parcel_detail.parcel_code} candidates={candidates} onClose={() => setOpen(null)} onDone={done} />
            ) : null}
          </>
        );
      }}
    </QueryBlock>
  );
}
