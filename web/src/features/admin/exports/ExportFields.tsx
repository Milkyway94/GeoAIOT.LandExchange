"use client";

import type { ExportDraft, ExportFormat } from "./exportRequest";

const FORMATS: readonly { value: ExportFormat; label: string }[] = [
  { value: "xlsx", label: "Bảng tính (XLSX)" },
  { value: "csv", label: "Văn bản phân cách (CSV)" },
];

/** Hai trường của khối kết xuất (UI-12): định dạng và mục đích kết xuất hiển thị cho người duyệt. */
export function ExportFields({ idPrefix, value, onChange }: { idPrefix: string; value: ExportDraft; onChange: (d: ExportDraft) => void }) {
  return (
    <>
      <div className="field">
        <label className="field__label" htmlFor={`${idPrefix}-fmt`}>
          Định dạng
        </label>
        <select
          id={`${idPrefix}-fmt`}
          className="field__control"
          value={value.format}
          onChange={(e) => onChange({ ...value, format: e.target.value as ExportFormat })}
        >
          {FORMATS.map((f) => (
            <option key={f.value} value={f.value}>
              {f.label}
            </option>
          ))}
        </select>
      </div>
      <div className="field">
        <label className="field__label" htmlFor={`${idPrefix}-purpose`}>
          Mục đích kết xuất <span className="field__req">(bắt buộc)</span>
        </label>
        <textarea
          id={`${idPrefix}-purpose`}
          className="field__control a-textarea"
          rows={3}
          value={value.purpose}
          onChange={(e) => onChange({ ...value, purpose: e.target.value })}
        />
      </div>
    </>
  );
}
