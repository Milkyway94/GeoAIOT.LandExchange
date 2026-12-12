"use client";

import { useRef, type KeyboardEvent } from "react";

export interface TabItem<K extends string> {
  key: K;
  label: string;
  /** Số mục kèm nhãn (chip chuyên mục tin); không truyền thì không hiển thị số. */
  count?: number;
}

interface TabsProps<K extends string> {
  items: readonly TabItem<K>[];
  value: K;
  onChange: (key: K) => void;
  label: string;
  /** Tiền tố id để gắn aria-controls với vùng nội dung. */
  idPrefix: string;
  /** "tb": tab gạch chân (8.5 .tb); "chip": nút lọc dạng viên (News.dc.html, .chip). */
  variant?: "tb" | "chip";
}

/** Tab ngang (8.5 `.tb`): mũi tên trái phải chuyển tab, Home/End về đầu cuối (8.8). */
export function Tabs<K extends string>({ items, value, onChange, label, idPrefix, variant = "tb" }: TabsProps<K>) {
  const refs = useRef<(HTMLButtonElement | null)[]>([]);

  function handleKey(e: KeyboardEvent<HTMLButtonElement>, index: number): void {
    const last = items.length - 1;
    const next =
      e.key === "ArrowRight" ? (index === last ? 0 : index + 1)
      : e.key === "ArrowLeft" ? (index === 0 ? last : index - 1)
      : e.key === "Home" ? 0
      : e.key === "End" ? last
      : null;
    if (next === null) return;
    e.preventDefault();
    const item = items[next];
    if (!item) return;
    onChange(item.key);
    refs.current[next]?.focus();
  }

  return (
    <div className={variant === "chip" ? "chips" : "tabs"} role="tablist" aria-label={label}>
      {items.map((t, i) => {
        const on = t.key === value;
        const base = variant === "chip" ? "chip" : "tb";
        return (
          <button
            key={t.key}
            ref={(el) => {
              refs.current[i] = el;
            }}
            type="button"
            role="tab"
            id={`${idPrefix}-tab-${t.key}`}
            aria-selected={on}
            aria-controls={`${idPrefix}-panel`}
            tabIndex={on ? 0 : -1}
            className={on ? `${base} on` : base}
            onClick={() => onChange(t.key)}
            onKeyDown={(e) => handleKey(e, i)}
          >
            {t.label}
            {t.count !== undefined ? <span className="chip__n tn">{t.count}</span> : null}
          </button>
        );
      })}
    </div>
  );
}
