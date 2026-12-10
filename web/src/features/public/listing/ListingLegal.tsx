import { CircleCheck, CircleHelp, CircleX, Clock, ShieldCheck } from "lucide-react";
import Link from "next/link";
import type { components } from "@/api/generated/transaction-service";
import { ARTICLE55_LABELS, Badge, StepProgress, article55ResultView, caseStateView } from "@/design";
import { ARTICLE55_ORDER, countPassed } from "@/design/status/article55";
import { formatDate } from "@/lib/format";
import { anchorView, detailSteps } from "./listingView";

type ListingDetail = components["schemas"]["ListingDetail"];
type Check = components["schemas"]["VerificationCheckPublic"];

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

/** Khối kiểm 4 điều kiện Điều 55 (UI-04) và kiểm bổ sung thứ năm tách riêng. */
export function Article55Block({ listing }: { listing: ListingDetail }) {
  const checks = listing.article55 ?? [];
  const byCode = (code: string) => checks.find((c) => c.condition_code === code);
  const passed = countPassed(ARTICLE55_ORDER.map((c) => byCode(c)?.result));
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
      {/* CẦN CHỐT: hợp đồng ListingDetail chưa trả supplementary_checks ở vùng công khai (xem báo cáo T1.10). */}
      <p className="ld-note">
        5. Không bị hạn chế quyền — kết quả kiểm bổ sung chưa có trong dữ liệu công khai của tin. Không được hiểu là đã đạt.
      </p>
      <div className="ld-summary">
        <span className="tn">
          Đạt {passed}/4 khoản Điều 55{passed < 4 ? " — chưa đủ điều kiện công bố" : ""}
        </span>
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

/** Mốc trên sổ cái (UI-13 bản công dân): không thao tác, không mã băm, không số khối, không tên lớp. */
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
            {/* CẦN CHỐT: AnchorRef công khai chưa có trường mã xác minh (xem báo cáo T1.10, Cần sửa hợp đồng). */}
            In trên biên nhận của hồ sơ. <Link href="/tra-cuu-ma-xac-minh">Tra cứu mã xác minh →</Link>
          </dd>
        </div>
      </dl>
    </section>
  );
}
