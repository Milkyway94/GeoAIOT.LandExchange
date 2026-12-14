"use client";

import { ArrowRight } from "lucide-react";
import Link from "next/link";
import type { components } from "@/api/generated/transaction-service";
import { Badge, Button, ButtonLink } from "@/design";
import { CASE_TYPE_LABEL } from "@/features/cases/caseListView";
import { CITIZEN_FORBIDDEN_REASON } from "../shared/CitizenBlock";
import { documentTypesFor, useDocumentTypes } from "../shared/documents";
import { useProcedure } from "./queries";
import { SUBMIT_ROUTE, TYPE_ACTION, TYPE_DESCRIPTION, TYPE_NOTE, appliedSteps, handlingAgencies, submitHref } from "./typeView";

type CaseType = components["schemas"]["CaseType"];
type AllowedRow = NonNullable<components["schemas"]["AllowedCaseTypes"]["allowed"]>[number];

/** forbidden: allowed-case-types trả 403 (QT-ATC6: chỉ chủ sử dụng đang đứng tên gọi được), hiện câu chung không có quyền. */
export type AllowedState = "loading" | "error" | "forbidden" | "ready";

interface TypeCardProps {
  caseType: CaseType;
  parcelCode: string;
  row: AllowedRow | undefined;
  allowedState: AllowedState;
}

/**
 * G-11: C-17 chỉ liệt kê thửa đứng tên người đang đăng nhập (/me/parcels), nên thừa kế luôn "không áp dụng" cho thửa đang
 * chọn (docs/07 C-17: "không hiển thị như lỗi dữ liệu"; artboard TransactionTypeSelect). Người nhận di sản khai ở C-19 bằng
 * mã thửa di sản và số định danh người để lại di sản (QT-C2a), không qua thửa của chính mình.
 */
export function isOwnParcelInheritance(caseType: CaseType): boolean {
  return caseType === "inheritance";
}

function InheritanceNotApplicable({ parcelCode }: { parcelCode: string }) {
  return (
    <p className="st-card__verdict is-na">
      Không áp dụng cho thửa {parcelCode} vì bạn đang là người sử dụng đất của thửa này. Nếu bạn đang nhận thừa kế một thửa
      khác, hãy{" "}
      <Link href={SUBMIT_ROUTE.inheritance} className="cc-link">
        khai hồ sơ thừa kế bằng mã thửa di sản
      </Link>
      .
    </p>
  );
}

function Verdict({ caseType, parcelCode, row, allowedState }: TypeCardProps) {
  if (isOwnParcelInheritance(caseType)) return <InheritanceNotApplicable parcelCode={parcelCode} />;
  if (allowedState === "loading") return <p className="st-card__verdict">Đang kiểm hình thức này trên thửa {parcelCode}…</p>;
  if (allowedState === "forbidden") {
    return (
      <p className="st-card__verdict is-err" role="alert">
        Bạn không có quyền lập hồ sơ trên thửa đất này. {CITIZEN_FORBIDDEN_REASON}
      </p>
    );
  }
  if (allowedState === "error" || !row) {
    return (
      <p className="st-card__verdict is-err" role="alert">
        Chưa đọc được hình thức mở được trên thửa đất, nên tạm khoá nút khai hồ sơ. Tải lại trang để thử lại.
      </p>
    );
  }
  if (row.allowed) {
    return (
      <p className="st-card__verdict is-ok">
        Thửa {parcelCode} mở được hình thức này.
        {row.requires_partial ? " Thửa đang có hồ sơ một phần khác nên hồ sơ này phải là hồ sơ một phần thửa." : ""}
      </p>
    );
  }
  const notApplicable = caseType === "inheritance";
  return (
    <p className={notApplicable ? "st-card__verdict is-na" : "st-card__verdict is-warn"}>
      {row.reason ?? "Hình thức này chưa mở được trên thửa đất."}
      {row.blocking_case_code ? <> (hồ sơ <span className="mono">{row.blocking_case_code}</span>)</> : null}
    </p>
  );
}

/** UI-21 Thẻ chọn hình thức giao dịch: thẻ không mở được vẫn hiện đầy đủ nội dung, chỉ khoá nút. */
export function TypeCard(props: TypeCardProps) {
  const { caseType, parcelCode, row, allowedState } = props;
  const proc = useProcedure(caseType);
  const docs = useDocumentTypes(caseType);
  const steps = appliedSteps(proc.data);
  const agencies = handlingAgencies(proc.data);
  const mainDocs = documentTypesFor(caseType, docs.data ?? []).filter((d) => d.is_required);
  const open = allowedState === "ready" && row?.allowed === true && !isOwnParcelInheritance(caseType);
  const tone = open ? "ok" : caseType === "inheritance" && allowedState === "ready" ? "m" : "w";
  const titleId = `st-card-${caseType}`;
  return (
    <article className={open ? "cd st-card" : "cd st-card is-locked"} aria-labelledby={titleId}>
      <header className="st-card__head">
        <h2 id={titleId} className="cc-h3">
          {CASE_TYPE_LABEL[caseType]}
        </h2>
        {allowedState === "ready" ? (
          <Badge tone={tone}>{open ? `Thửa ${parcelCode} đủ điều kiện` : `Thửa ${parcelCode} chưa đủ điều kiện`}</Badge>
        ) : null}
      </header>
      <p className="st-card__desc">{TYPE_DESCRIPTION[caseType]}</p>
      <dl className="st-card__facts">
        <div>
          <dt className="lb">Cơ quan giải quyết</dt>
          <dd>
            {proc.isError ? "Chưa tải được thông tin thủ tục." : agencies.length > 0 ? agencies.join(" · ") : proc.isPending ? "Đang tải…" : "—"}
          </dd>
        </div>
        <div>
          <dt className="lb">Giấy tờ chính cần có</dt>
          <dd>
            {docs.isError ? (
              "Chưa tải được danh mục giấy tờ."
            ) : docs.isPending ? (
              "Đang tải…"
            ) : (
              <ul className="st-card__docs">
                {mainDocs.map((d) => (
                  <li key={d.code}>{d.name}</li>
                ))}
              </ul>
            )}
          </dd>
        </div>
        <div>
          <dt className="lb">Các bước sẽ phải qua{steps.length > 0 ? ` — ${steps.length} bước` : ""}</dt>
          <dd>
            {proc.isError ? (
              "Chưa tải được các bước."
            ) : (
              <ol className="st-steps">
                {steps.map((s) => (
                  <li key={s.stepNo}>
                    <span className="st-steps__n tn">{s.n}</span> {s.label}
                  </li>
                ))}
              </ol>
            )}
          </dd>
        </div>
      </dl>
      <Verdict {...props} />
      {TYPE_NOTE[caseType] ? <p className="cc-sub">{TYPE_NOTE[caseType]}</p> : null}
      <div className="st-card__act">
        {open ? (
          <ButtonLink href={submitHref(caseType, parcelCode)} icon={<ArrowRight size={15} aria-hidden="true" />}>
            {TYPE_ACTION[caseType]}
          </ButtonLink>
        ) : (
          <Button disabled>Chưa mở được hình thức này</Button>
        )}
      </div>
    </article>
  );
}
