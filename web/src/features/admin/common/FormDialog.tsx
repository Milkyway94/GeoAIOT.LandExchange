"use client";

// Hộp thoại thao tác có lý do (UI-11) dùng chung cho các màn quản trị T4.7: tóm tắt việc sắp làm, trường bắt buộc,
// lỗi hiện tại hộp thoại và giữ nguyên nội dung đã nhập khi gửi thất bại. Không có nút gộp hai bước.
import { useMutation } from "@tanstack/react-query";
import { useId, useState, type ReactNode } from "react";
import { errorMessage } from "@/api/errors";
import { Button } from "@/design";
import { Dialog } from "./ui";

interface FormDialogProps {
  title: string;
  lead?: ReactNode;
  submitLabel: string;
  onClose: () => void;
  /** Gọi API; ném lỗi thì hộp thoại hiện lỗi và giữ nội dung. */
  onSubmit: () => Promise<unknown>;
  /** Trả câu lỗi khi dữ liệu nhập chưa đủ; null là hợp lệ. */
  validate?: () => string | null;
  /** Câu báo kết quả sau khi thành công (đóng hộp thoại). */
  onDone: () => void;
  /** Đổi câu lỗi theo mã lỗi riêng của thao tác (ví dụ LEDGER_CUTOVER_NOT_READY). */
  describeError?: (e: unknown) => string | null;
  danger?: boolean;
  children?: ReactNode;
}

export function FormDialog({ title, lead, submitLabel, onClose, onSubmit, validate, onDone, describeError, danger, children }: FormDialogProps) {
  const [err, setErr] = useState<string | null>(null);
  const m = useMutation({
    mutationFn: onSubmit,
    onSuccess: () => onDone(),
    onError: (e: unknown) => setErr(describeError?.(e) ?? errorMessage(e)),
  });
  return (
    <Dialog
      title={title}
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
            Huỷ
          </Button>
          <Button
            size="sm"
            className={danger ? "btn--danger" : undefined}
            variant={danger ? "secondary" : "primary"}
            disabled={m.isPending}
            onClick={() => {
              const v = validate?.() ?? null;
              setErr(v);
              if (!v) m.mutate();
            }}
          >
            {m.isPending ? "Đang gửi…" : submitLabel}
          </Button>
        </>
      }
    >
      {lead ? <div className="a-modal__lead">{lead}</div> : null}
      {children}
      {err ? (
        <p className="field__error" role="alert">
          {err}
        </p>
      ) : null}
    </Dialog>
  );
}

interface ReasonFieldProps {
  label: string;
  value: string;
  onChange: (v: string) => void;
  hint?: string;
  rows?: number;
}

/** Ô lý do bắt buộc (textarea) có nhãn luôn hiển thị. */
export function ReasonField({ label, value, onChange, hint, rows = 3 }: ReasonFieldProps) {
  const id = useId();
  return (
    <div className="field">
      <label className="field__label" htmlFor={id}>
        {label} <span className="field__req">(bắt buộc)</span>
      </label>
      <textarea id={id} className="field__control a-textarea" rows={rows} value={value} onChange={(e) => onChange(e.target.value)} />
      {hint ? <span className="field__hint">{hint}</span> : null}
    </div>
  );
}

/** Kiểm độ dài tối thiểu của lý do; trả câu lỗi hoặc null. */
export function requireText(value: string, label: string, min = 1): string | null {
  const n = value.trim().length;
  if (n === 0) return `Nhập ${label.toLowerCase()}.`;
  if (n < min) return `${label} cần tối thiểu ${min} ký tự.`;
  return null;
}

/** Dòng báo kết quả sau thao tác (vùng thông báo cho trình đọc màn hình). */
export function Flash({ text, onClose }: { text: string | null; onClose: () => void }) {
  if (!text) return null;
  return (
    <div className="cd a-outcome" role="status">
      <p className="a-outcome__title">{text}</p>
      <Button variant="secondary" size="sm" onClick={onClose}>
        Đóng thông báo
      </Button>
    </div>
  );
}
