import type { ProgressStep } from "../status/caseStep";

interface StepProgressProps {
  steps: readonly ProgressStep[];
  /** Nhãn cho trình đọc màn hình, ví dụ "Tiến trình giao dịch". */
  label: string;
  /** Ghi chú dưới mỗi bước (Main.dc.html: "Tạo hồ sơ", "Nộp hồ sơ"...). */
  notes?: readonly string[];
}

const STATUS_SR: Record<ProgressStep["status"], string> = {
  done: "đã qua",
  current: "đang xử lý",
  todo: "chưa tới",
};

/** Dòng các bước giao dịch (UI-03): bước đã qua, đang xử lý, chưa tới ở trạng thái mờ. */
export function StepProgress({ steps, label, notes }: StepProgressProps) {
  return (
    <ol className="steps" aria-label={label}>
      {steps.map((s, i) => (
        <li key={s.no} className={`steps__item steps__item--${s.status}`} aria-current={s.status === "current" ? "step" : undefined}>
          <span className="tn steps__no" aria-hidden="true">
            {s.no}
          </span>
          <span className="steps__label">
            {s.label}
            <span className="sr-only"> — {STATUS_SR[s.status]}</span>
          </span>
          {notes?.[i] ? <span className="steps__note">{notes[i]}</span> : null}
        </li>
      ))}
    </ol>
  );
}
