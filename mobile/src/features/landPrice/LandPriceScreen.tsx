import { useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { View } from "react-native";
import { api } from "@/api/client";
import { errorMessage, isPriceReferenceUnavailable, unwrap } from "@/api/errors";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { SelectField, TextField } from "@/design/components/Field";
import { MockNote } from "@/design/components/MockNote";
import { EmptyState, LoadingState, QueryBlock } from "@/design/components/States";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useAdminUnits, useLandTypes } from "@/features/search/useCatalog";
import { Screen } from "@/layout/Screen";
import { formatArea, formatInt, formatVnd, unitName } from "@/lib/format";
import { formatK, periodLabel, positionLabel, resolveSelection, type PriceSelection } from "./landPriceView";

const MILLION = 1_000_000;
const fmtMillion = (v: number | null | undefined) =>
  v === null || v === undefined ? "—" : new Intl.NumberFormat("vi-VN", { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(v / MILLION);

function PriceTable({ sel, typeName }: { sel: PriceSelection; typeName: string }) {
  const q = useQuery({
    queryKey: ["land-prices", sel.zone, sel.landType],
    queryFn: () => unwrap(api.pricing.GET("/land-prices", { params: { query: { zone_code: sel.zone, land_type_code: sel.landType } } })),
    retry: false,
  });
  if (q.isPending) return <LoadingState label="Đang tra bảng giá đất" />;
  if (q.isError) {
    // 422 PRICE_REFERENCE_UNAVAILABLE: nêu rõ chưa có giá, không hiển thị số thay thế (docs/04 mục 1.5).
    return isPriceReferenceUnavailable(q.error) ? (
      <EmptyState title="Chưa có giá tham chiếu" reason={errorMessage(q.error)} />
    ) : (
      <EmptyState title="Chưa tra được bảng giá" reason={errorMessage(q.error)} />
    );
  }
  const d = q.data.data;
  const period = periodLabel(d?.period);
  return (
    <Card testID="price-table">
      <Stack gap={8}>
        <Txt v="sec">{d?.zone?.name ?? ""}</Txt>
        <Txt v="cap">
          {unitName(d?.zone?.admin_unit)} · {d?.land_type?.name ?? typeName} · hệ số K {formatK(d?.k_coefficient)}
        </Txt>
        {period ? <Badge tone="i" label={`Áp dụng từ ${period.effectiveFrom}`} /> : null}
        {(d?.positions ?? []).map((p, i) => (
          <View key={p.position_code}>
            {i > 0 ? <Divider /> : null}
            <Row gap={8} style={{ alignItems: "flex-start", paddingVertical: 6 }}>
              <Stack gap={2} style={{ flex: 1 }}>
                <Txt v="body" w={600} c="tx">
                  {positionLabel(p.position_code)}
                </Txt>
                {p.position_desc ? <Txt v="cap">{p.position_desc}</Txt> : null}
              </Stack>
              <Stack gap={2} style={{ alignItems: "flex-end" }}>
                <Txt v="lb">Giá bảng</Txt>
                <Txt v="body" tn>
                  {formatVnd(p.price_per_m2)}
                </Txt>
              </Stack>
              <Stack gap={2} style={{ alignItems: "flex-end", minWidth: 96 }}>
                <Txt v="lb">Sau hệ số K</Txt>
                <Txt v="body" w={700} c="tx" tn>
                  {formatVnd(p.price_after_k_per_m2)}
                </Txt>
              </Stack>
            </Row>
          </View>
        ))}
        <Txt v="cap">Đơn vị: đồng/m². Giá bảng là căn cứ tính thuế và lệ phí, không phải giá thị trường.</Txt>
      </Stack>
    </Card>
  );
}

function MarketBlock({ unit }: { unit: string }) {
  const q = useQuery({
    queryKey: ["market-prices", unit],
    queryFn: () => unwrap(api.reporting.GET("/market-prices", { params: { query: { admin_unit_code: unit } } })),
  });
  return (
    <QueryBlock
      query={q}
      blockName="Giá giao dịch thực tế"
      isEmpty={(d) => (d.data.transaction_count ?? 0) === 0}
      empty={{ title: "Chưa đủ giao dịch để công bố", reason: "Giá giao dịch chỉ công bố khi có giao dịch hoàn tất được người giao dịch đồng ý công bố." }}
    >
      {(d) => (
        <Card testID="market-block">
          <Stack gap={8}>
            <Row style={{ justifyContent: "space-between" }}>
              <Txt v="sec">Giá giao dịch thực tế</Txt>
              <Badge tone="i" label="Từ sàn" />
            </Row>
            <Txt v="cap">Giao dịch đã hoàn tất tại {unitName(d.data.admin_unit)}, do người giao dịch đồng ý công bố.</Txt>
            <Row style={{ justifyContent: "space-between" }}>
              {[
                { label: "Thấp nhất", v: d.data.min_price_per_m2_vnd },
                { label: "Trung vị", v: d.data.median_price_per_m2_vnd },
                { label: "Cao nhất", v: d.data.max_price_per_m2_vnd },
              ].map((x) => (
                <Stack key={x.label} gap={2}>
                  <Txt v="lb">{x.label}</Txt>
                  <Txt v="sec" tn>
                    {fmtMillion(x.v)}
                  </Txt>
                </Stack>
              ))}
            </Row>
            <Txt v="cap" tn>
              triệu đồng / m² · {formatInt(d.data.transaction_count)} giao dịch
            </Txt>
            <MockNote />
          </Stack>
        </Card>
      )}
    </QueryBlock>
  );
}

function PlanningLookup() {
  const [draft, setDraft] = useState("");
  const [code, setCode] = useState("");
  const q = useQuery({
    queryKey: ["map", "planning", code],
    queryFn: () => unwrap(api.landParcel.GET("/map/parcels/{parcel_code}/planning", { params: { path: { parcel_code: code } } })),
    enabled: code !== "",
    retry: false,
  });
  const p = q.data?.data;
  return (
    <Card>
      <Stack gap={10}>
        <Txt v="sec">Tra cứu quy hoạch thửa đất</Txt>
        <TextField label="Mã thửa đất" value={draft} onChangeText={setDraft} placeholder="Ví dụ 148-GL-2026" testID="planning-code" />
        <Button label="Tra cứu quy hoạch" variant="secondary" disabled={draft.trim() === ""} onPress={() => setCode(draft.trim().slice(0, 64))} />
        {code === "" ? null : q.isPending ? (
          <LoadingState label="Đang tra quy hoạch" />
        ) : q.isError ? (
          <Txt v="body" c="err">
            {errorMessage(q.error)}
          </Txt>
        ) : (
          <Txt v="body" c="tx" testID="planning-result">
            {p?.is_affected === true
              ? `Vướng quy hoạch${p.planning_affected_area_m2 ? `, diện tích ảnh hưởng ${formatArea(p.planning_affected_area_m2)}` : ""}`
              : p?.is_affected === false
                ? "Không vướng quy hoạch"
                : "Chưa có dữ liệu quy hoạch"}
          </Txt>
        )}
      </Stack>
    </Card>
  );
}

/** M-11 Tra cứu giá đất (C-12): công khai, không cần đăng nhập. Danh mục phường, xã, đường, loại đất lấy từ API. */
export function LandPriceScreen() {
  const units = useAdminUnits();
  const types = useLandTypes();
  const [draft, setDraft] = useState<PriceSelection>({ unit: "", zone: "", landType: "" });
  const unit = draft.unit || units.data?.[0]?.code || "";
  const landType = draft.landType || (types.data?.find((t) => t.code === "ODT") ?? types.data?.[0])?.code || "";
  const zones = useQuery({
    queryKey: ["land-prices", "zones", unit, landType],
    queryFn: () => unwrap(api.pricing.GET("/land-prices/zones", { params: { query: { admin_unit_code: unit, ...(landType ? { land_type_code: landType } : {}), page_size: 100 } } })),
    enabled: unit !== "",
  });
  const sel = resolveSelection({ unit, landType, zone: draft.zone }, units.data ?? [], zones.data?.data ?? [], types.data ?? []);
  return (
    <Screen title="Tra cứu giá đất" back tab="search" testID="screen-land-price">
      <Txt v="body">Bảng giá đất do UBND thành phố ban hành, thông tin quy hoạch và giá giao dịch thực tế. Không cần đăng nhập.</Txt>
      <Card>
        <Stack gap={12}>
          <SelectField
            label="Phường / Xã"
            value={unit || null}
            options={(units.data ?? []).map((u) => ({ value: u.code, label: u.name ?? u.code }))}
            onChange={(v) => setDraft({ unit: v, zone: "", landType })}
            testID="lp-unit"
          />
          <SelectField
            label="Đường / Khu vực"
            value={sel?.zone ?? null}
            options={(zones.data?.data ?? []).map((z) => ({ value: z.zone_code, label: z.name }))}
            onChange={(v) => setDraft({ unit, landType, zone: v })}
            placeholder={zones.isPending ? "Đang tải" : "Chưa có khu vực"}
            testID="lp-zone"
          />
          <SelectField
            label="Loại đất"
            value={landType || null}
            options={(types.data ?? []).map((t) => ({ value: t.code, label: t.name }))}
            onChange={(v) => setDraft({ unit, landType: v, zone: "" })}
            testID="lp-type"
          />
        </Stack>
      </Card>
      {sel ? <PriceTable sel={sel} typeName={types.data?.find((t) => t.code === sel.landType)?.name ?? sel.landType} /> : null}
      {unit ? <MarketBlock unit={unit} /> : null}
      <Card>
        <Stack gap={6}>
          <Txt v="sec">Ba loại giá, đừng lẫn</Txt>
          <Txt v="body">Giá bảng — nhà nước ban hành, tính thuế và lệ phí.</Txt>
          <Txt v="body">Giá cụ thể — xác định riêng khi thu hồi, giao đất; do Chủ tịch UBND cấp xã quyết định.</Txt>
          <Txt v="body">Giá giao dịch — hai bên thỏa thuận thật, công bố trên sàn.</Txt>
        </Stack>
      </Card>
      <PlanningLookup />
    </Screen>
  );
}
