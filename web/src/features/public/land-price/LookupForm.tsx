"use client";

import { Search as SearchIcon } from "lucide-react";
import Link from "next/link";
import type { FormEvent } from "react";
import { Button, SelectField } from "@/design";
import { ParcelPriceLookup } from "./ParcelPriceLookup";
import { ALL_ZONES } from "./landPriceView";
import type { LandPriceLookup } from "./useLandPriceLookup";

/**
 * Bộ lọc "Phường / Xã — Đường / Khu vực — Loại đất" của LandPriceLookup.dc.html, nguồn ba danh mục công khai.
 * Danh mục chưa tải được thì ô chọn ghi rõ, không viết cứng lựa chọn.
 */
export function LookupForm({ lookup }: { lookup: LandPriceLookup }) {
  const { units, zones, landTypes, draft, setDraft, submit } = lookup;
  const zoneOptions = [
    ...(zones.data?.data ?? []).map((z) => ({ value: z.zone_code, label: z.name })),
    ...((zones.data?.data ?? []).length > 1 ? [{ value: ALL_ZONES, label: "Tất cả các đường" }] : []),
  ];

  function handleSubmit(e: FormEvent<HTMLFormElement>): void {
    e.preventDefault();
    submit();
  }

  return (
    <section className="cd lp-form" aria-label="Chọn khu vực tra giá đất">
      <form className="lp-form__row" onSubmit={handleSubmit}>
        <SelectField
          id="lp-unit"
          label="Phường / Xã"
          required
          value={draft.unit}
          onChange={(e) => setDraft({ unit: e.target.value, zone: "" })}
          hint={units.isError ? "Không tải được danh mục phường, xã." : undefined}
          options={
            (units.data?.data ?? []).length > 0
              ? (units.data?.data ?? []).map((u) => ({ value: u.code, label: u.name ?? u.code }))
              : [{ value: "", label: units.isPending ? "Đang tải danh mục…" : "Chưa có danh mục" }]
          }
        />
        <SelectField
          id="lp-zone"
          label="Đường / Khu vực"
          value={draft.zone}
          onChange={(e) => setDraft({ zone: e.target.value })}
          hint={zones.isError ? "Không tải được danh sách đường." : undefined}
          options={
            zoneOptions.length > 0
              ? zoneOptions
              : [{ value: "", label: zones.isFetching ? "Đang tải danh sách đường…" : "Chưa có đường trong bảng giá" }]
          }
        />
        <SelectField
          id="lp-type"
          label="Loại đất"
          value={draft.landType}
          onChange={(e) => setDraft({ landType: e.target.value, zone: "" })}
          hint={landTypes.isError ? "Không tải được danh mục loại đất." : undefined}
          options={
            (landTypes.data?.data ?? []).length > 0
              ? (landTypes.data?.data ?? []).map((t) => ({ value: t.code, label: t.name }))
              : [{ value: "", label: landTypes.isPending ? "Đang tải danh mục…" : "Chưa có danh mục" }]
          }
        />
        <Button type="submit" size="lg" icon={<SearchIcon size={15} aria-hidden="true" />} disabled={zoneOptions.length === 0}>
          Tra cứu
        </Button>
      </form>
      <div className="lp-form__alt">
        <ParcelPriceLookup />
        <Link href="/ban-do" className="h-more">
          Tra cứu trên bản đồ →
        </Link>
      </div>
    </section>
  );
}
