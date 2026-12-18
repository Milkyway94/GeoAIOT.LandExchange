"use client";

import { useQuery } from "@tanstack/react-query";
import { Check, Phone } from "lucide-react";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { useCallback, useEffect, useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { MockNote } from "@/components/MockNote";
import { ButtonLink, EmptyState } from "@/design";
import { formatPricePerM2 } from "@/lib/format";
import { lastMonths } from "@/lib/period";
import { CitizenBlock } from "../shared/CitizenBlock";
import { draftHref } from "../submit-types/typeView";
import { SubmitPrice } from "./SubmitPrice";
import { SubmitStart } from "./SubmitStart";
import { FeeEstimate, SubmitDocuments, SubmitReview, SubmitSign } from "./SubmitSteps";
import { SUBMIT_CASE_TYPE_LABEL, SUBMIT_STEPS, isSubmitCaseType, parseStep, type SubmitStep } from "./submitView";

type Detail = components["schemas"]["CitizenCaseDetail"];

function Stepper({ step }: { step: SubmitStep }) {
  return (
    <ol className="cd sb-stepper" aria-label="Các bước nộp hồ sơ">
      {SUBMIT_STEPS.map((label, i) => {
        const n = i + 1;
        const cls = n < step ? "sb-stepper__item is-done" : n === step ? "sb-stepper__item is-current" : "sb-stepper__item";
        return (
          <li key={label} className={cls} aria-current={n === step ? "step" : undefined}>
            <span className="sb-stepper__n" aria-hidden="true">
              {n < step ? <Check size={13} /> : n}
            </span>
            {label}
          </li>
        );
      })}
    </ol>
  );
}

const AREA_PRICE_MONTHS = 6;

function AreaPrices({ adminUnitCode }: { adminUnitCode: string | undefined }) {
  // Hợp đồng /market-prices yêu cầu period_from, period_to tường minh (cùng kỳ 6 tháng như C-12).
  const [period] = useState(() => lastMonths(AREA_PRICE_MONTHS, new Date()));
  const q = useQuery({
    queryKey: ["market-prices", adminUnitCode, period],
    queryFn: () =>
      unwrap(
        api.reporting.GET("/market-prices", {
          params: { query: { admin_unit_code: adminUnitCode, period_from: period.from, period_to: period.to } },
        }),
      ),
    enabled: Boolean(adminUnitCode),
  });
  if (!adminUnitCode) return <p className="cc-sub">Chọn thửa đất để xem giá khu vực.</p>;
  return (
    <CitizenBlock
      query={q}
      blockName="Giá khu vực tham khảo"
      forbiddenWhat="xem giá khu vực"
      isEmpty={(d) => d.data.transaction_count === 0}
      empty={{ title: "Chưa đủ giao dịch để công bố", reason: "Giá khu vực chỉ công bố khi có đủ giao dịch hoàn tất trong kỳ." }}
    >
      {(d) => (
        <dl className="sb-fees">
          <div>
            <dt>Thấp nhất</dt>
            <dd className="tn">{formatPricePerM2(d.data.min_price_per_m2_vnd)}</dd>
          </div>
          <div>
            <dt>Trung vị</dt>
            <dd className="tn">{formatPricePerM2(d.data.median_price_per_m2_vnd)}</dd>
          </div>
          <div>
            <dt>Cao nhất</dt>
            <dd className="tn">{formatPricePerM2(d.data.max_price_per_m2_vnd)}</dd>
          </div>
        </dl>
      )}
    </CitizenBlock>
  );
}

function Side({ detail }: { detail: Detail | undefined }) {
  return (
    <aside className="p-side sb-side">
      {detail?.id ? (
        <section className="cd sb-side__box" aria-labelledby="sb-side-fee">
          <h2 id="sb-side-fee" className="cc-h4">
            Phí và thuế tạm tính
          </h2>
          <FeeEstimate caseId={detail.id} caseType={detail.case_type} compact />
        </section>
      ) : null}
      <section className="cd sb-side__box" aria-labelledby="sb-side-area">
        <h2 id="sb-side-area" className="cc-h4">
          Giá khu vực tham khảo
        </h2>
        <AreaPrices adminUnitCode={detail?.parcel?.admin_unit?.code} />
      </section>
      <section className="cd sb-side__box" aria-labelledby="sb-side-help">
        <h2 id="sb-side-help" className="cc-h4">
          Cần giúp đỡ?
        </h2>
        <p className="cc-sub">
          Xem <Link href="/huong-dan" className="cc-link">hướng dẫn thủ tục</Link> hoặc liên hệ chi nhánh Văn phòng Đăng ký đất
          đai nơi có đất.
        </p>
        <p className="cc-sub">
          <Phone size={13} aria-hidden="true" /> Số điện thoại hỗ trợ đang chờ công bố.
        </p>
      </section>
    </aside>
  );
}

function DraftSteps({ caseId, step }: { caseId: string; step: SubmitStep }) {
  const router = useRouter();
  const pathname = usePathname();
  const [dirty, setDirty] = useState(false);
  const onDirty = useCallback((v: boolean) => setDirty(v), []);
  const q = useQuery({
    queryKey: ["case", caseId],
    queryFn: () => unwrap(api.transaction.GET("/cases/{id}", { params: { path: { id: caseId } } })),
  });
  useEffect(() => {
    if (!dirty) return undefined;
    const warn = (e: BeforeUnloadEvent) => {
      e.preventDefault();
      e.returnValue = "";
    };
    window.addEventListener("beforeunload", warn);
    return () => window.removeEventListener("beforeunload", warn);
  }, [dirty]);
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
        if (!isSubmitCaseType(detail.case_type)) {
          return (
            <EmptyState
              title="Màn này dành cho chuyển nhượng và tặng cho"
              reason="Hình thức này có màn khai riêng."
              action={<ButtonLink href={draftHref(detail.case_type, detail.id ?? "")} size="sm">Mở màn khai đúng hình thức</ButtonLink>}
            />
          );
        }
        const t = detail.case_type;
        return (
          <div className="p-grid">
            <div className="p-col">
              <p className="sb-draft">
                Hồ sơ nháp <span className="mono">{detail.case_code}</span> · {SUBMIT_CASE_TYPE_LABEL[t]} · thửa{" "}
                <span className="mono">{detail.parcel_code}</span> <MockNote />
              </p>
              {step === 2 ? <SubmitPrice detail={detail} caseType={t} onDirty={onDirty} onNext={() => go(3)} /> : null}
              {step === 3 ? <SubmitDocuments detail={detail} caseType={t} onBack={() => go(2)} onNext={() => go(4)} /> : null}
              {step === 4 ? <SubmitReview detail={detail} caseType={t} onBack={() => go(3)} onNext={() => go(5)} /> : null}
              {step === 5 ? <SubmitSign detail={detail} onBack={() => go(4)} /> : null}
            </div>
            <Side detail={detail} />
          </div>
        );
      }}
    </CitizenBlock>
  );
}

/** C-09 — Nộp hồ sơ giao dịch (SubmitTransaction.dc.html), chuyển nhượng và tặng cho. */
export function SubmitPage() {
  const params = useSearchParams();
  const caseId = params.get("ho_so");
  const step = parseStep(params.get("buoc"), Boolean(caseId));
  return (
    <div className="p-wide sb-page">
      <nav className="crumbs" aria-label="Đường dẫn">
        <Link href="/ho-so">Hồ sơ của tôi</Link> / <Link href="/ho-so/chon-hinh-thuc">Chọn hình thức giao dịch</Link> /{" "}
        <span aria-current="page">Nộp hồ sơ giao dịch</span>
      </nav>
      <header className="p-head p-head--row">
        <div>
          <h1 className="c-page-title">Nộp hồ sơ giao dịch</h1>
          <p className="p-lead">Chuyển nhượng hoặc tặng cho quyền sử dụng đất. Hồ sơ nháp được lưu sau mỗi bước.</p>
        </div>
        {caseId ? (
          <ButtonLink href="/ho-so" variant="secondary">
            Lưu nháp và thoát
          </ButtonLink>
        ) : null}
      </header>
      <div className="sb-layout">
        <Stepper step={step} />
        <div className="sb-main">
          {caseId ? (
            <DraftSteps caseId={caseId} step={step} />
          ) : (
            <div className="p-grid">
              <div className="p-col">
                <SubmitStart parcelCode={params.get("thua")} initialType={params.get("hinh_thuc")} />
              </div>
              <Side detail={undefined} />
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
