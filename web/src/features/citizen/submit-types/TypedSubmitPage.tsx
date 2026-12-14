"use client";

import { Check, Phone } from "lucide-react";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useCallback, useEffect, useState } from "react";
import type { components } from "@/api/generated/transaction-service";
import { MockNote } from "@/components/MockNote";
import { ButtonLink, EmptyState } from "@/design";
import { CitizenBlock } from "../shared/CitizenBlock";
import { FeeEstimate, SubmitDocuments, SubmitReview, SubmitSign } from "../submit/SubmitSteps";
import { parseStep, type SubmitStep } from "../submit/submitView";
import { InheritanceForm } from "./InheritanceForm";
import { LeaseForm } from "./LeaseForm";
import { MortgageForm } from "./MortgageForm";
import { useCaseDetail, useProcedure } from "./queries";
import { ReviewExtra, useSavedShareTotal } from "./ReviewExtra";
import { ShareTotalBlock } from "./ShareTotalBlock";
import { TypedStart } from "./TypedStart";
import { appliedSteps, draftHref, shareMessage, slaText, type TypedCaseType } from "./typeView";
import "./submit-types.css";

type Detail = components["schemas"]["CitizenCaseDetail"];

interface TypeMeta {
  title: string;
  lead: string;
  step1: string;
  step2: string;
}

/** Tiêu đề, lời dẫn và nhãn bước chép từ ba artboard SubmitMortgage, SubmitInheritance, SubmitLease. */
export const TYPE_META: Readonly<Record<TypedCaseType, TypeMeta>> = {
  mortgage: {
    title: "Nộp hồ sơ thế chấp",
    lead: "Thế chấp không chuyển quyền sử dụng đất cho ai, nên hồ sơ này không có bước đặt cọc qua sàn và không có bước công bố tin rao bán. Quy trình gồm 5 bước khai và 6 bước xử lý.",
    step1: "Chọn thửa đất",
    step2: "Thông tin thế chấp",
  },
  inheritance: {
    title: "Nộp hồ sơ thừa kế",
    lead: "Một thửa đất thừa kế có thể chia cho nhiều người nhận. Khai đủ từng người và phần được nhận của họ, tổng phải bằng đúng 100% mới gửi được hồ sơ.",
    step1: "Chọn thửa di sản",
    step2: "Người nhận thừa kế",
  },
  lease: {
    title: "Nộp hồ sơ cho thuê quyền sử dụng đất",
    lead: "Cho thuê không chuyển quyền sử dụng đất, nên hồ sơ này không có bước đặt cọc qua sàn và không có bước công bố tin rao bán. Trên một thửa có thể mở nhiều hợp đồng thuê cho các phần đất khác nhau.",
    step1: "Chọn thửa đất",
    step2: "Thông tin cho thuê",
  },
};

function Stepper({ caseType, step, parcelCode }: { caseType: TypedCaseType; step: SubmitStep; parcelCode: string | null }) {
  const m = TYPE_META[caseType];
  const labels = [m.step1, m.step2, "Giấy tờ kèm theo", "Xem lại và phí", "Ký số và gửi"];
  return (
    <ol className="cd sb-stepper" aria-label="Các bước khai hồ sơ">
      {labels.map((label, i) => {
        const n = i + 1;
        const cls = n < step ? "sb-stepper__item is-done" : n === step ? "sb-stepper__item is-current" : "sb-stepper__item";
        return (
          <li key={label} className={cls} aria-current={n === step ? "step" : undefined}>
            <span className="sb-stepper__n" aria-hidden="true">
              {n < step ? <Check size={13} /> : n}
            </span>
            <span>
              {label}
              {n === 1 && parcelCode ? <span className="st-stepper__sub mono">{parcelCode}</span> : null}
              {n === step ? <span className="st-stepper__sub">Đang khai</span> : null}
            </span>
          </li>
        );
      })}
    </ol>
  );
}

function ProcedureTimes({ caseType }: { caseType: TypedCaseType }) {
  const q = useProcedure(caseType);
  return (
    <CitizenBlock query={q} blockName="Thời hạn từng bước" forbiddenWhat="xem thời hạn">
      {(d) => (
        <dl className="sb-fees">
          {appliedSteps(d)
            .filter((s) => s.stepNo > 1 && s.stepNo < 8)
            .map((s) => (
              <div key={s.stepNo}>
                <dt>{s.label}</dt>
                <dd className="tn">{slaText(s.slaWorkingDays)}</dd>
              </div>
            ))}
        </dl>
      )}
    </CitizenBlock>
  );
}

function SavedShareTotal({ detail }: { detail: Detail }) {
  const { total, parcelUnits } = useSavedShareTotal(detail);
  return <ShareTotalBlock total={total} parcelAreaUnits={parcelUnits} compact />;
}

interface ReviewProps {
  detail: Detail;
  caseType: TypedCaseType;
  onBack: () => void;
  onNext: () => void;
}

/** Bước 4: thừa kế mà tổng phần nhận đã lưu chưa đúng 100% thì khoá bước gửi (UI-20). */
function TypedReview({ detail, caseType, onBack, onNext }: ReviewProps) {
  const { total } = useSavedShareTotal(detail);
  const block = caseType === "inheritance" && !total.ok ? `${shareMessage(total)} Quay lại bước 2 để sửa phần được nhận trước khi gửi.` : null;
  return (
    <SubmitReview detail={detail} caseType={caseType} onBack={onBack} onNext={onNext} blockReason={block} extra={<ReviewExtra detail={detail} caseType={caseType} />} />
  );
}

function Side({ caseType, detail }: { caseType: TypedCaseType; detail: Detail | undefined }) {
  return (
    <aside className="p-side sb-side">
      {detail?.id && caseType === "inheritance" ? (
        <section className="cd sb-side__box" aria-labelledby="st-side-total">
          <h2 id="st-side-total" className="cc-h4">
            Kiểm tổng phần được nhận (đã lưu)
          </h2>
          <SavedShareTotal detail={detail} />
        </section>
      ) : null}
      {detail?.id ? (
        <section className="cd sb-side__box" aria-labelledby="st-side-fee">
          <h2 id="st-side-fee" className="cc-h4">
            Phí và nghĩa vụ tài chính
          </h2>
          <FeeEstimate caseId={detail.id} caseType={caseType} compact />
        </section>
      ) : null}
      <section className="cd sb-side__box" aria-labelledby="st-side-times">
        <h2 id="st-side-times" className="cc-h4">
          Thời hạn từng bước
        </h2>
        <ProcedureTimes caseType={caseType} />
        <p className="cc-sub">Tính theo ngày làm việc.</p>
      </section>
      <section className="cd sb-side__box" aria-labelledby="st-side-help">
        <h2 id="st-side-help" className="cc-h4">
          Cần giúp đỡ?
        </h2>
        <p className="cc-sub">Bạn có thể đến Trung tâm Phục vụ hành chính công phường, xã nơi có đất để cán bộ hỗ trợ khai hồ sơ trực tiếp.</p>
        <p className="cc-sub">
          <Phone size={13} aria-hidden="true" /> Số điện thoại hỗ trợ đang chờ công bố.
        </p>
      </section>
    </aside>
  );
}

function useLeaveGuard(dirty: boolean) {
  useEffect(() => {
    if (!dirty) return undefined;
    const warn = (e: BeforeUnloadEvent) => {
      e.preventDefault();
      e.returnValue = "";
    };
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty]);
}

function DraftSteps({ caseType, caseId, step }: { caseType: TypedCaseType; caseId: string; step: SubmitStep }) {
  const router = useRouter();
  const pathname = usePathname();
  const [dirty, setDirty] = useState(false);
  const onDirty = useCallback((v: boolean) => setDirty(v), []);
  useLeaveGuard(dirty);
  const q = useCaseDetail(caseId);
  const go = (n: SubmitStep) => router.replace(`${pathname}?ho_so=${encodeURIComponent(caseId)}&buoc=${n}`);
  return (
    <CitizenBlock query={q} blockName="Hồ sơ nháp" forbiddenWhat="khai hồ sơ này">
      {(d) => {
        const detail = d.data;
        if (!detail) return null;
        if (detail.state !== "draft") {
          return (
            <EmptyState
              title="Hồ sơ đã gửi, không khai tiếp được"
              reason="Chỉ hồ sơ nháp mới sửa được. Mở trang hồ sơ để theo dõi tiến độ."
              action={<ButtonLink href={`/ho-so/${encodeURIComponent(detail.case_code ?? "")}`} size="sm">Xem hồ sơ</ButtonLink>}
            />
          );
        }
        if (detail.case_type !== caseType) {
          return (
            <EmptyState
              title="Hồ sơ này thuộc hình thức khác"
              reason="Mỗi hình thức có màn khai riêng."
              action={<ButtonLink href={draftHref(detail.case_type, detail.id ?? "")} size="sm">Mở màn khai đúng hình thức</ButtonLink>}
            />
          );
        }
        return (
          <div className="p-grid">
            <div className="p-col">
              <p className="sb-draft">
                Hồ sơ nháp <span className="mono">{detail.case_code}</span> · thửa <span className="mono">{detail.parcel_code}</span> <MockNote />
              </p>
              {step === 2 && caseType === "mortgage" ? <MortgageForm detail={detail} onDirty={onDirty} onNext={() => go(3)} /> : null}
              {step === 2 && caseType === "lease" ? <LeaseForm detail={detail} onDirty={onDirty} onNext={() => go(3)} /> : null}
              {step === 2 && caseType === "inheritance" ? <InheritanceForm detail={detail} onDirty={onDirty} onNext={() => go(3)} /> : null}
              {step === 3 ? <SubmitDocuments detail={detail} caseType={caseType} onBack={() => go(2)} onNext={() => go(4)} /> : null}
              {step === 4 ? <TypedReview detail={detail} caseType={caseType} onBack={() => go(3)} onNext={() => go(5)} /> : null}
              {step === 5 ? <SubmitSign detail={detail} onBack={() => go(4)} /> : null}
            </div>
            <Side caseType={caseType} detail={detail} />
          </div>
        );
      }}
    </CitizenBlock>
  );
}

/** C-18, C-19, C-20 — Nộp hồ sơ thế chấp, thừa kế, cho thuê. Dùng lại khung C-09: năm bước, lưu nháp, ký số ở bước 5. */
export function TypedSubmitPage({ caseType }: { caseType: TypedCaseType }) {
  const params = useSearchParams();
  const caseId = params.get("ho_so");
  const parcelCode = params.get("thua");
  const step = parseStep(params.get("buoc"), Boolean(caseId));
  const meta = TYPE_META[caseType];
  return (
    <div className="p-wide sb-page">
      <nav className="crumbs" aria-label="Đường dẫn">
        <Link href="/ho-so">Hồ sơ của tôi</Link> / <Link href="/ho-so/chon-hinh-thuc">Chọn hình thức giao dịch</Link> /{" "}
        <span aria-current="page">{meta.title}</span>
      </nav>
      <header className="p-head p-head--row">
        <div>
          <h1 className="c-page-title">{meta.title}</h1>
          <p className="p-lead">{meta.lead}</p>
        </div>
        {caseId ? (
          <ButtonLink href="/ho-so" variant="secondary">
            Lưu nháp và thoát
          </ButtonLink>
        ) : null}
      </header>
      <div className="sb-layout">
        <div className="st-rail">
          <Stepper caseType={caseType} step={step} parcelCode={parcelCode} />
          <p className="cc-sub st-rail__note">
            {caseType === "inheritance"
              ? "Hồ sơ nháp được lưu sau mỗi lần bấm lưu. Người khai hồ sơ là một trong những người nhận di sản."
              : "Hồ sơ nháp được lưu sau mỗi lần bấm lưu. Bạn có thể thoát và quay lại hoàn thiện sau."}
          </p>
        </div>
        <div className="sb-main">
          {caseId ? (
            <DraftSteps caseType={caseType} caseId={caseId} step={step} />
          ) : (
            <div className="p-grid">
              <div className="p-col">
                <TypedStart caseType={caseType} parcelCode={parcelCode} />
              </div>
              <Side caseType={caseType} detail={undefined} />
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
