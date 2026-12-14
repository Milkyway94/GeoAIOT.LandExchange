"use client";

import "./payment.css";
import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { MockNote } from "@/components/MockNote";
import { ButtonLink, EmptyState } from "@/design";
import { CitizenBlock } from "../shared/CitizenBlock";
import { useCaseId } from "../case/useCaseByCode";
import { CaseRecap, DeadlineBanner, FeeTable } from "./PaymentFees";
import { PaymentMethods } from "./PaymentMethods";
import { AmountHelp, EscrowStatusBlock, NextSteps, OrderSummary, OtherParty, Receipts } from "./PaymentSide";
import { canPay, defaultSelection, hasPayableItems, selectedTotal, type CaseFees } from "./paymentView";
import { useCaseFees } from "./queries";

type CaseDetail = components["schemas"]["CitizenCaseDetail"];

/** Hồ sơ đã kết thúc: không còn nộp tiền qua màn này dù dữ liệu khoản còn sót trạng thái chưa nộp. */
const CLOSED_STATES: readonly components["schemas"]["CaseState"][] = ["completed", "rejected", "returned", "cancelled"];

/** C-11 — Nộp nghĩa vụ tài chính và đặt cọc (Payment.dc.html), route /ho-so/:case_code/thanh-toan. */
export function PaymentPage({ code }: { code: string }) {
  const idQuery = useCaseId(code);
  const caseId = idQuery.data ?? "";
  const detail = useQuery({
    queryKey: ["case", caseId],
    queryFn: () => unwrap(api.transaction.GET("/cases/{id}", { params: { path: { id: caseId } } })),
    enabled: caseId !== "",
  });
  const fees = useCaseFees(caseId);
  const notFound =
    (idQuery.error instanceof ApiError && idQuery.error.kind === "not_found") ||
    (detail.error instanceof ApiError && detail.error.kind === "not_found");

  return (
    <div className="p-narrow cc-page py-page">
      <nav className="crumbs" aria-label="Đường dẫn">
        <Link href="/ho-so">Hồ sơ của tôi</Link>
        <span aria-hidden="true">/</span>
        <Link href={`/ho-so/${encodeURIComponent(code)}`} className="mono">
          {code}
        </Link>
        <span aria-hidden="true">/</span>
        <span aria-current="page">Nộp nghĩa vụ tài chính</span>
      </nav>
      <div className="cc-head__row">
        <h1 className="cc-title">Nộp nghĩa vụ tài chính</h1>
        <MockNote />
      </div>
      {notFound ? (
        <div className="cd">
          <EmptyState
            title="Không tìm thấy hồ sơ"
            reason="Hồ sơ không có trong danh sách hồ sơ của bạn hoặc bạn không được uỷ quyền xem hồ sơ này."
            action={
              <ButtonLink href="/ho-so" size="sm">
                Về danh sách hồ sơ
              </ButtonLink>
            }
          />
        </div>
      ) : (
        <CitizenBlock query={idQuery} blockName="Nghĩa vụ tài chính" forbiddenWhat="nộp tiền cho hồ sơ này">
          {() => (
            <CitizenBlock query={detail} blockName="Hồ sơ" forbiddenWhat="nộp tiền cho hồ sơ này">
              {(d) => (
                <CitizenBlock query={fees} blockName="Các khoản phải nộp" forbiddenWhat="xem các khoản phải nộp của hồ sơ này">
                  {(f) => (d.data && f.data ? <PaymentBody c={d.data} fees={f.data} caseId={caseId} /> : null)}
                </CitizenBlock>
              )}
            </CitizenBlock>
          )}
        </CitizenBlock>
      )}
    </div>
  );
}

function PaymentBody({ c, fees, caseId }: { c: CaseDetail; fees: CaseFees; caseId: string }) {
  const items = fees.items ?? [];
  const [now] = useState(() => new Date());
  // Mặc định chọn mọi khoản của bạn còn chưa nộp; chỉ tính lại khi công dân đổi lựa chọn.
  const [picked, setPicked] = useState<string[] | null>(null);
  const selected = picked ?? defaultSelection(items);
  const total = selectedTotal(items, selected);
  const toggle = (id: string) => setPicked(selected.includes(id) ? selected.filter((x) => x !== id) : [...selected, id]);
  const caseCode = c.case_code ?? "";
  const open = hasPayableItems(items) && !(c.state && CLOSED_STATES.includes(c.state));

  return (
    <>
      <DeadlineBanner fees={fees} now={now} />
      <div className="p-grid cc-grid py-grid">
        <div className="p-col">
          <CaseRecap c={c} />
          <FeeTable fees={fees} selected={selected} onToggle={toggle} />
          {/* G-13: đã có thông báo mà không còn khoản nào của bạn nộp được (đã nộp đủ, được miễn, hồ sơ đã xong) thì không hiện
              khung chọn cách nộp và nút "Nộp 0 đ". Chưa có thông báo thì giữ khung bị khoá như artboard (tạm tính). */}
          {canPay(fees) && !open ? null : (
            <PaymentMethods caseId={caseId} caseCode={caseCode} selected={selected} total={total} payable={canPay(fees)} />
          )}
          <Receipts caseCode={caseCode} />
        </div>
        <aside className="p-col" aria-label="Thông tin bổ trợ">
          {open || !canPay(fees) ? <OrderSummary items={items} selected={selected} total={total} /> : null}
          <NextSteps />
          <OtherParty items={items} />
          <EscrowStatusBlock caseId={caseId} />
          <AmountHelp caseCode={caseCode} />
        </aside>
      </div>
    </>
  );
}
