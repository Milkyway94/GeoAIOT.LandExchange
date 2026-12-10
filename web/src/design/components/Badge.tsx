import type { ReactNode } from "react";
import { caseStateView, type BadgeTone, type CaseState, type CaseType } from "../status/caseState";

interface BadgeProps {
  tone: BadgeTone;
  children: ReactNode;
  title?: string;
}

/** Nhãn trạng thái (8.5): luôn chứa chữ, màu chỉ là dấu hiệu bổ trợ. */
export function Badge({ tone, children, title }: BadgeProps) {
  return (
    <span className={`bd bd-${tone}`} title={title}>
      {children}
    </span>
  );
}

interface CaseStateBadgeProps {
  state: CaseState;
  caseType: CaseType;
}

/** Thẻ trạng thái hồ sơ (UI-02) — dùng bảng ánh xạ duy nhất trong status/caseState.ts. */
export function CaseStateBadge({ state, caseType }: CaseStateBadgeProps) {
  const view = caseStateView(state, caseType);
  return (
    <Badge tone={view.tone} title={view.hint}>
      {view.label}
    </Badge>
  );
}

/** Nhãn "Đang phát triển" (8.7a quy tắc 2): nội dung cố định, chấm tròn rỗng. */
export function WipBadge() {
  return (
    <span className="bd bd-n">
      <i aria-hidden="true" />
      Đang phát triển
    </span>
  );
}
