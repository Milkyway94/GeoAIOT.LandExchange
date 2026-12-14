import type { components } from "@/api/generated/transaction-service";
import "./submit-types.css";
import { FEE_PLACEHOLDER } from "./typeView";

type CaseType = components["schemas"]["CaseType"];

interface FeePlaceholderListProps {
  caseType: Exclude<CaseType, "transfer">;
  compact?: boolean;
}

/**
 * Phí và nghĩa vụ tài chính khi máy chủ chưa có số tạm tính cho hình thức này (fee-estimate trả rỗng).
 * Mỗi khoản ghi bằng chữ; không bao giờ hiện số 0. CẦN CHỐT: T3.2-FEE-OTHER-TYPES.
 */
export function FeePlaceholderList({ caseType, compact }: FeePlaceholderListProps) {
  const p = FEE_PLACEHOLDER[caseType];
  return (
    <div className="st-fees">
      <p className="cc-sub">Hình thức này chưa có số tạm tính trên sàn. Số tiền chính thức do cơ quan có thẩm quyền xác định khi xử lý hồ sơ.</p>
      <dl className="sb-fees">
        {p.lines.map((l) => (
          <div key={l.name}>
            <dt>{l.name}</dt>
            <dd className="st-fees__v">{l.value}</dd>
          </div>
        ))}
      </dl>
      {compact ? null : <p className="cc-sub">{p.note}</p>}
    </div>
  );
}
