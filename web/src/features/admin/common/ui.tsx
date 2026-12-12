"use client";

import { useEffect, useId, useRef, type ReactNode } from "react";
import { Button } from "@/design";
import { MockNote } from "@/components/MockNote";

interface DialogProps {
  title: string;
  onClose: () => void;
  children: ReactNode;
  footer: ReactNode;
  /** Không cho đóng khi đang gửi hoặc đang ký (UI-11). */
  busy?: boolean;
}

/** Hộp thoại hành động (UI-11): Esc để đóng, nhận tiêu điểm khi mở, trả tiêu điểm khi đóng. */
export function Dialog({ title, onClose, children, footer, busy }: DialogProps) {
  const titleId = useId();
  const ref = useRef<HTMLDivElement>(null);
  useEffect(() => {
    const prev = document.activeElement as HTMLElement | null;
    ref.current?.focus();
    return () => prev?.focus();
  }, []);
  return (
    <div className="a-modal__backdrop">
      <div
        ref={ref}
        className="a-modal"
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        tabIndex={-1}
        onKeyDown={(e) => {
          if (e.key === "Escape" && !busy) onClose();
        }}
      >
        <h2 id={titleId} className="a-modal__title">
          {title}
        </h2>
        <div className="a-modal__body">{children}</div>
        <div className="a-modal__foot">{footer}</div>
      </div>
    </div>
  );
}

interface DisabledActionProps {
  label: string;
  reason: string;
  variant?: "primary" | "secondary";
}

/**
 * Nút có trên thiết kế nhưng hợp đồng chưa có endpoint hoặc chưa chốt lược đồ (V1 G7):
 * hiển thị vô hiệu kèm lý do đọc được, không giả lập chức năng.
 */
export function DisabledAction({ label, reason, variant = "secondary" }: DisabledActionProps) {
  const id = useId();
  return (
    <span className="a-disabled">
      <Button variant={variant} size="sm" disabled aria-describedby={id}>
        {label}
      </Button>
      <span id={id} className="a-disabled__why">
        {reason}
      </span>
    </span>
  );
}

export interface StatItem {
  label: string;
  /** Đã định dạng; null hoặc dấu gạch khi chưa có số (UI-09 — không hiển thị 0 thay cho không biết). */
  value: string;
  note?: string;
  tone?: "e" | "w";
}

/** Hàng số liệu tổng hợp (UI-09). */
export function StatRow({ items, label }: { items: readonly StatItem[]; label: string }) {
  return (
    <dl className="a-stats a-stats--tight" aria-label={label}>
      {items.map((s) => (
        <div key={s.label} className={s.tone ? `cd a-stat a-stat--${s.tone}` : "cd a-stat"}>
          <dt className="a-stat__label">{s.label}</dt>
          <dd className="tn a-stat__value">{s.value}</dd>
          {s.note ? <dd className="a-stat__note">{s.note}</dd> : null}
        </div>
      ))}
    </dl>
  );
}

interface PanelProps {
  title: string;
  id: string;
  aside?: ReactNode;
  children: ReactNode;
  mock?: boolean;
  className?: string;
}

/** Khối có tiêu đề của cổng quản trị (.cd .a-block). */
export function Panel({ title, id, aside, children, mock = true, className }: PanelProps) {
  return (
    <section className={["cd a-block", className ?? ""].join(" ").trim()} aria-labelledby={id}>
      <div className="a-block__head">
        <h2 id={id} className="sec">
          {title}
        </h2>
        <span className="a-block__aside">
          {aside}
          {mock ? <MockNote /> : null}
        </span>
      </div>
      {children}
    </section>
  );
}

/** Thanh tiêu đề trang bên trong vùng nội dung: tiêu đề phụ và hành động chính. */
export function PageBar({ lead, actions }: { lead?: ReactNode; actions?: ReactNode }) {
  return (
    <div className="a-pagebar">
      <div className="a-pagebar__lead">{lead}</div>
      {actions ? <div className="a-pagebar__actions">{actions}</div> : null}
    </div>
  );
}
