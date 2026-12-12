import { CircleCheck, CircleHelp, CircleX, Clock, ShieldCheck } from "lucide-react";
import Link from "next/link";
import type { components } from "@/api/generated/transaction-service";
import { ARTICLE55_LABELS, Badge, StepProgress, article55ResultView, caseStateView } from "@/design";
import { ARTICLE55_ORDER, countPassed } from "@/design/status/article55";
import { formatDate, formatDateTime } from "@/lib/format";
import { anchorView, detailSteps, legalSummary, restrictionCheck } from "./listingView";

type ListingDetail = components["schemas"]["ListingDetail"];
type Check = components["schemas"]["VerificationCheckPublic"];
type SupplementaryCheck = components["schemas"]["SupplementaryCheckPublic"];

const RESULT_ICON = { pass: CircleCheck, fail: CircleX, pending: Clock, manual_check: CircleHelp } as const;

function ConditionRow({ index, check }: { index: number; check: Check | undefined }) {
  const v = article55ResultView(check?.result);
  const Icon = check?.result ? RESULT_ICON[check.result] : Clock;
  const code = ARTICLE55_ORDER[index - 1];
  return (
    <li className={`ld-cond ld-cond--${v.tone}`}>
      <Icon size={18} aria-hidden="true" className="ld-cond__icon" />
      <div className="ld-cond__body">
        <span className="ld-cond__title">
          {index}. {code ? ARTICLE55_LABELS[code] : "—"}
        </span>
        {check?.source_reference ? <span className="ld-cond__src">{check.source_reference}</span> : null}
      </div>
      <Badge tone={v.tone}>{v.label}</Badge>
    </li>
  );
}

/** Dòng 5 — kiểm bổ sung "không bị hạn chế quyền", ngoài Điều 55. Chưa có kết quả thì ghi rõ chưa kiểm. */
function SupplementaryRow({ check }: { check: SupplementaryCheck | null }) {
  const v = check?.result ? article55ResultView(check.result) : { label: "Chưa kiểm", tone: "m" as const };
  const Icon = check?.result ? RESULT_ICON[check.result] : Clock;
  return (
    <li className={`ld-cond ld-cond--${v.tone}`}>
      <Icon size={18} aria-hidden="true" className="ld-cond__icon" />
      <div className="ld-cond__body">
        <span className="ld-cond__title">5. Không bị hạn chế quyền</span>
        <span className="ld-cond__src">
          {check
            ? [check.source_reference, check.legal_clause ? `Căn cứ: ${check.legal_clause}` : null].filter(Boolean).join(" · ") || "—"
            : "Chưa có kết quả kiểm bổ sung. Không được hiểu là đã đạt."}
        </span>
      </div>
      <Badge tone={v.tone}>{v.label}</Badge>
    </li>
  );
}

/** Khối kiểm 4 điều kiện Điều 55 (UI-04) và kiểm bổ sung thứ năm tách riêng (supplementary_checks, QT-L6). */
export function Article55Block({ listing }: { listing: ListingDetail }) {
  const checks = listing.article55 ?? [];
  const byCode = (code: string) => checks.find((c) => c.condition_code === code);
  // Chỉ đếm bốn khoản Điều 55; kiểm bổ sung không cộng vào (QT-V55-2).
  const passed = countPassed(ARTICLE55_ORDER.map((c) => byCode(c)?.result));
  const extra = restrictionCheck(listing.supplementary_checks);
  return (
    <section className="cd ld-block" aria-labelledby="ld-legal-title">
      <h2 id="ld-legal-title" className="ld-block__title">
        <ShieldCheck size={18} aria-hidden="true" /> Xác thực pháp lý — Điều 55 Luật KDBĐS 2023 và kiểm bổ sung
      </h2>
      <ol className="ld-conds">
        {ARTICLE55_ORDER.map((code, i) => (
          <ConditionRow key={code} index={i + 1} check={byCode(code)} />
        ))}
      </ol>
      <h3 className="ld-sub">Kiểm bổ sung — không thuộc Điều 55</h3>
      <ol className="ld-conds" start={5}>
        <SupplementaryRow check={extra} />
      </ol>
      <div className="ld-summary">
        <span className="tn">{legalSummary(passed, extra)}</span>
        <span className="tn ld-summary__by">
          Xác thực bởi: {listing.verified_by_agency ?? "—"} · {formatDate(listing.verified_at)}
        </span>
      </div>
    </section>
  );
}

/** Tiến trình giao dịch theo case_state và step_no máy chủ trả (UI-03). */
export function ProgressBlock({ listing }: { listing: ListingDetail }) {
  const p = listing.case_progress;
  const steps = detailSteps(p?.state, p?.step_no);
  return (
    <section className="cd ld-block" aria-labelledby="ld-progress-title">
      <h2 id="ld-progress-title" className="ld-block__title">
        Tiến trình giao dịch
      </h2>
      <StepProgress steps={steps} label="Tiến trình giao dịch" />
      <p className="ld-info">Trạng thái: {p?.state ? caseStateView(p.state, "transfer").label : "chưa có thông tin tiến trình"}</p>
    </section>
  );
}

/**
 * Mốc trên sổ cái (UI-13 bản công dân) theo PublicAnchorRef: trạng thái, mã xác minh, thời điểm ghi.
 * Không thao tác, không mã băm, không số khối, không tên lớp sổ cái, không số cơ quan xác nhận.
 * Mã xác minh chỉ hiển thị khi máy chủ trả khác null; không thì ghi "Đang chờ ghi mốc" (ràng buộc 6).
 */
export function AnchorBlock({ listing }: { listing: ListingDetail }) {
  const v = anchorView(listing.blockchain_anchor);
  return (
    <section className="cd ld-block" aria-labelledby="ld-anchor-title">
      <h2 id="ld-anchor-title" className="ld-block__title">
        Ghi mốc trên sổ cái điện tử
      </h2>
      <p className="ld-text">
        Các mốc xử lý hồ sơ được ghi lên sổ cái điện tử, nên không cơ quan nào sửa hay xoá được mốc đã ghi. Nội dung hồ sơ
        không đưa lên sổ cái, chỉ ghi một mã rút gọn tính ra từ nội dung để sau này đối chiếu được.
      </p>
      <dl className="ld-kv-rows">
        <div>
          <dt>Trạng thái ghi mốc</dt>
          <dd>
            <Badge tone={v.tone}>{v.label}</Badge>
          </dd>
        </div>
        <div>
          <dt>Mã xác minh</dt>
          <dd>
            {v.verificationCode ? (
              <>
                <span className="mono">{v.verificationCode}</span>{" "}
                <Link href={`/tra-cuu-ma-xac-minh?ma=${encodeURIComponent(v.verificationCode)}`}>Tra cứu mã xác minh →</Link>
              </>
            ) : (
              "Đang chờ ghi mốc"
            )}
          </dd>
        </div>
        {v.anchored ? (
          <div>
            <dt>Thời điểm ghi</dt>
            <dd className="tn">{formatDateTime(v.anchoredAt)} (giờ Việt Nam)</dd>
          </div>
        ) : null}
      </dl>
    </section>
  );
}
