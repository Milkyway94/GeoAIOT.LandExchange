"use client";

import { TextField } from "@/design";
import { formatArea } from "@/lib/format";
import { AREA_DECIMALS, formatAreaUnits, formatPctUnits, parseScaled, pctOfArea, type ScopeValue } from "./typeView";

interface ScopeFieldsProps {
  idPrefix: string;
  /** "thế chấp" hoặc "cho thuê" để ghép nhãn. */
  noun: string;
  value: ScopeValue;
  onChange: (v: ScopeValue) => void;
  parcelAreaM2: number;
  /** Phần còn trống tối đa (0,01 m²); null là chưa biết. */
  maxUnits: number | null;
  /** Không được chọn toàn bộ thửa (thửa đang có hồ sơ một phần khác). */
  wholeDisabledReason?: string | null;
  errors: { area?: string; description?: string };
}

/** Phạm vi toàn bộ thửa hoặc một phần thửa kèm diện tích và mô tả vị trí, ranh giới (is_partial, partial_*). */
export function ScopeFields({ idPrefix, noun, value, onChange, parcelAreaM2, maxUnits, wholeDisabledReason, errors }: ScopeFieldsProps) {
  const units = parseScaled(value.area, AREA_DECIMALS);
  const parcelUnits = Math.round(parcelAreaM2 * 100);
  const set = (patch: Partial<ScopeValue>) => onChange({ ...value, ...patch });
  return (
    <fieldset className="ac-fs st-scope">
      <legend className="lb">Phạm vi {noun}</legend>
      <div className="st-scope__opts">
        <label className={wholeDisabledReason ? "st-opt is-disabled" : "st-opt"}>
          <input type="radio" name={`${idPrefix}-scope`} checked={!value.isPartial} disabled={Boolean(wholeDisabledReason)} onChange={() => set({ isPartial: false })} />
          <span>
            <strong>Toàn bộ thửa đất</strong>
            <span className="cc-sub">{wholeDisabledReason ?? `Cả ${formatArea(parcelAreaM2)}`}</span>
          </span>
        </label>
        <label className="st-opt">
          <input type="radio" name={`${idPrefix}-scope`} checked={value.isPartial} onChange={() => set({ isPartial: true })} />
          <span>
            <strong>Một phần thửa đất</strong>
            <span className="cc-sub">Khai diện tích và vị trí phần {noun}</span>
          </span>
        </label>
      </div>
      {value.isPartial ? (
        <div className="st-scope__fields">
          <TextField
            id={`${idPrefix}-area`}
            label={`Diện tích phần ${noun} (m²)`}
            required
            inputMode="decimal"
            value={value.area}
            onChange={(e) => set({ area: e.target.value })}
            error={errors.area}
            hint={
              units !== null && units > 0
                ? `Chiếm ${formatPctUnits(pctOfArea(units, parcelUnits))} diện tích thửa${maxUnits !== null ? ` · phần còn trống ${formatAreaUnits(maxUnits)}` : ""}`
                : maxUnits !== null
                  ? `Phần còn trống ${formatAreaUnits(maxUnits)}`
                  : undefined
            }
          />
          <div className="field">
            <label className="field__label" htmlFor={`${idPrefix}-desc`}>
              Vị trí, ranh giới phần {noun}
              <span className="field__req"> (bắt buộc)</span>
            </label>
            <textarea
              id={`${idPrefix}-desc`}
              className="field__control st-textarea"
              rows={3}
              value={value.description}
              aria-invalid={errors.description ? true : undefined}
              aria-describedby={errors.description ? `${idPrefix}-desc-error` : `${idPrefix}-desc-hint`}
              onChange={(e) => set({ description: e.target.value })}
            />
            {errors.description ? (
              <span id={`${idPrefix}-desc-error`} className="field__error" role="alert">
                {errors.description}
              </span>
            ) : (
              <span id={`${idPrefix}-desc-hint`} className="field__hint">
                Sơ đồ phần đất do đơn vị đo đạc lập, bạn nộp ở bước 3.
              </span>
            )}
          </div>
        </div>
      ) : null}
    </fieldset>
  );
}
