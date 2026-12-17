import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import * as Crypto from "expo-crypto";
import { useLocalSearchParams, useRouter } from "expo-router";
import { useState } from "react";
import { Linking, View } from "react-native";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { TextField } from "@/design/components/Field";
import { MockNote } from "@/design/components/MockNote";
import { QueryBlock } from "@/design/components/States";
import { Card, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import type { CaseType } from "@/design/status";
import { tradeStatusView } from "@/features/parcels/parcelView";
import { LegalChecks } from "@/features/shared/LegalChecks";
import { ROUTES } from "@/layout/routes";
import { RequireLogin } from "@/layout/RequireLogin";
import { Screen } from "@/layout/Screen";
import { WEB_PORTAL_URL } from "@/lib/env";
import { formatArea, formatPricePerM2 } from "@/lib/format";
import { useSession } from "@/features/session/SessionProvider";
import { FeeEstimate, PriceCheck, StepHeader, TypeOption } from "./SubmitParts";
import { NATIONAL_ID_PATTERN, counterpartLabel, counterpartRole, formatPriceInput, isSubmitCaseType, parsePriceInput, precheckGate } from "./submitView";
import { registryOfficeName } from "@/lib/locality";

type Detail = components["schemas"]["CitizenCaseDetail"];

/** Bốn hình thức trên artboard M-SubmitTransaction. Thế chấp, cho thuê khai trên cổng web (C-18, C-20 chưa có bản điện thoại). */
const TYPES: readonly { t: CaseType; title: string; sub: string }[] = [
  { t: "transfer", title: "Chuyển nhượng", sub: "Bán cho người khác" },
  { t: "gift", title: "Tặng cho", sub: "Không lấy tiền" },
  { t: "mortgage", title: "Thế chấp", sub: "Vay ngân hàng" },
  { t: "lease", title: "Cho thuê", sub: "Thuê quyền SD" },
];
const WEB_ROUTE: Partial<Record<CaseType, string>> = { mortgage: "/ho-so/tao/the-chap", lease: "/ho-so/tao/cho-thue" };

function ParcelLine({ code, address, area, landType, status }: { code: string; address: string; area: number; landType: string; status?: Detail["parcel"] }) {
  const v = status ? tradeStatusView(status.trade_status) : null;
  return (
    <Card>
      <Stack gap={6}>
        <Row gap={8} style={{ flexWrap: "wrap" }}>
          <Txt v="field" mono>
            {code}
          </Txt>
          {v ? <Badge tone={v.tone} label={v.label} /> : null}
        </Row>
        <Txt v="cap" tn>
          {address} · {formatArea(area)} · {landType}
        </Txt>
      </Stack>
    </Card>
  );
}

/** Bước 1: chọn hình thức theo GET /me/parcels/{code}/allowed-case-types, tạo hồ sơ nháp bằng POST /cases. */
function StepOne({ parcelCode, onCreated }: { parcelCode: string; onCreated: (id: string) => void }) {
  const [picked, setPicked] = useState<CaseType | null>(null);
  const [idem] = useState(() => Crypto.randomUUID());
  const parcels = useQuery({ queryKey: ["me-parcels"], queryFn: () => unwrap(api.landParcel.GET("/me/parcels", { params: { query: { page_size: 50 } } })) });
  const allowed = useQuery({
    queryKey: ["allowed-case-types", parcelCode],
    queryFn: () => unwrap(api.transaction.GET("/me/parcels/{parcel_code}/allowed-case-types", { params: { path: { parcel_code: parcelCode } } })),
  });
  const create = useMutation({
    mutationFn: (t: CaseType) => unwrap(api.transaction.POST("/cases", { params: { header: { "Idempotency-Key": idem } }, body: { parcel_code: parcelCode, case_type: t } })),
    onSuccess: (r) => r.data?.id && onCreated(r.data.id),
  });
  const p = parcels.data?.data?.find((x) => x.parcel_code === parcelCode);
  const next = () => {
    if (!picked) return;
    const web = WEB_ROUTE[picked];
    if (web) {
      // CẦN CHỐT: MOB-02 — thế chấp, cho thuê chưa có bản điện thoại; mở cổng web cùng route.
      void Linking.openURL(`${WEB_PORTAL_URL}${web}?thua=${encodeURIComponent(parcelCode)}`);
      return;
    }
    create.mutate(picked);
  };
  return (
    <Stack gap={16}>
      {p ? <ParcelLine code={p.parcel_code} address={p.address_text ?? ""} area={p.area_m2} landType={p.land_type?.name ?? ""} status={p} /> : null}
      <QueryBlock query={allowed} blockName="Hình thức giao dịch">
        {(d) => (
          <Stack gap={8}>
            <Txt v="sec">Hình thức giao dịch</Txt>
            <Row gap={8} style={{ flexWrap: "wrap" }}>
              {TYPES.map((o) => {
                const a = d.data?.allowed?.find((x) => x.case_type === o.t);
                return <TypeOption key={o.t} title={o.title} sub={o.sub} on={picked === o.t} allowed={a?.allowed ?? false} reason={a?.reason} onPress={() => setPicked(o.t)} />;
              })}
            </Row>
          </Stack>
        )}
      </QueryBlock>
      {create.isError ? <Txt v="body" c="err">{errorMessage(create.error)}</Txt> : null}
      <Button label={picked && WEB_ROUTE[picked] ? "Tiếp tục trên cổng web" : "Tạo hồ sơ nháp"} disabled={!picked} loading={create.isPending} onPress={next} testID="submit-step1" />
    </Stack>
  );
}

/** Bước 2: giá, bên nhận; lưu bằng PATCH /cases/{id} (If-Match) rồi kiểm sơ bộ POST /cases/{id}/precheck. */
function StepTwo({ detail }: { detail: Detail }) {
  const qc = useQueryClient();
  const caseType = detail.case_type && isSubmitCaseType(detail.case_type) ? detail.case_type : "transfer";
  const hasCounterpart = Boolean(detail.parties?.some((x) => x.role === counterpartRole(caseType)));
  const [price, setPrice] = useState(formatPriceInput(detail.declared_price_vnd ?? null));
  const [nationalId, setNationalId] = useState("");
  const [errors, setErrors] = useState<{ price?: string; nationalId?: string }>({});
  const precheck = useMutation({ mutationFn: () => unwrap(api.transaction.POST("/cases/{id}/precheck", { params: { path: { id: detail.id ?? "" } } })) });
  const save = useMutation({
    mutationFn: (body: components["schemas"]["CasePatchRequest"]) =>
      unwrap(api.transaction.PATCH("/cases/{id}", { params: { path: { id: detail.id ?? "" }, header: { "If-Match": String(detail.version ?? "") } }, body })),
    onSuccess: () => {
      // Số định danh bên nhận chỉ gửi lên máy chủ, không giữ lại trên máy.
      setNationalId("");
      void qc.invalidateQueries({ queryKey: ["case-draft", detail.id] });
      // Phí tạm tính tính theo giá khai/hình thức vừa lưu: phải tải lại, không giữ bản cũ trong cache.
      void qc.invalidateQueries({ queryKey: ["fee-estimate", detail.id] });
      precheck.mutate();
    },
  });
  const value = parsePriceInput(price);
  const area = detail.parcel?.area_m2;
  const onSave = () => {
    const found: typeof errors = {};
    if (caseType === "transfer" && (value === null || value <= 0)) found.price = "Nhập giá chuyển nhượng ghi trên hợp đồng, đơn vị đồng.";
    if (!hasCounterpart && !NATIONAL_ID_PATTERN.test(nationalId)) found.nationalId = "Số định danh cá nhân gồm 12 chữ số.";
    setErrors(found);
    if (Object.keys(found).length > 0) return;
    save.mutate({
      ...(value !== null ? { declared_price_vnd: value } : {}),
      payment_mode: caseType === "transfer" ? "direct_transfer" : "other_agreement",
      publish_listing: caseType === "transfer",
      ...(hasCounterpart ? {} : { parties: [{ role: counterpartRole(caseType), party_kind: "citizen" as const, national_id: nationalId }] }),
    });
  };
  const gate = precheckGate(precheck.data?.data);
  const ready = save.isSuccess && precheck.isSuccess && !gate.blocked;
  return (
    <Stack gap={16}>
      {detail.parcel ? (
        <ParcelLine code={detail.parcel.parcel_code} address={detail.parcel.address_text ?? ""} area={detail.parcel.area_m2} landType={detail.parcel.land_type?.name ?? ""} status={detail.parcel} />
      ) : null}
      {caseType === "transfer" ? (
        <Stack gap={4}>
          <TextField label="Giá đề nghị (đồng)" required value={price} onChangeText={(t) => setPrice(formatPriceInput(parsePriceInput(t)))} keyboardType="number-pad" error={errors.price} testID="submit-price" />
          {value && area ? (
            <Txt v="cap" tn>
              {formatPricePerM2(Math.round(value / area))}
            </Txt>
          ) : null}
        </Stack>
      ) : null}
      {!hasCounterpart ? (
        <TextField
          label={counterpartLabel(caseType)}
          required
          value={nationalId}
          onChangeText={(t) => setNationalId(t.replace(/[^0-9]/g, "").slice(0, 12))}
          keyboardType="number-pad"
          error={errors.nationalId}
          hint="Hệ thống tra họ tên và giấy tờ nhân thân của bên nhận từ VNeID."
          testID="submit-counterpart"
        />
      ) : null}
      {save.isError ? <Txt v="body" c="err">{errorMessage(save.error)}</Txt> : null}
      <Button label="Lưu và kiểm tra điều kiện" variant="secondary" loading={save.isPending || precheck.isPending} onPress={onSave} testID="submit-save" />
      {save.data?.data && caseType === "transfer" ? <PriceCheck a={save.data.data} /> : null}
      {precheck.data?.data ? (
        <LegalChecks
          conditions={precheck.data.data.conditions ?? []}
          supplementary={precheck.data.data.supplementary_checks ?? []}
          lead="Hệ thống tự kiểm bốn khoản tại Điều 55 Luật KDBĐS 2023, ngay lúc này. Kết quả là sơ bộ."
          supplementaryLead="Sàn tự thêm để chặn sớm hồ sơ sẽ bị trả."
          showSources
        />
      ) : null}
      {gate.blocked ? (
        <Card edge="e">
          <Txt v="body" c="err">
            Có điều kiện không đạt nên chưa gửi được hồ sơ. Liên hệ chi nhánh {registryOfficeName()} nơi có đất để được hướng dẫn.
          </Txt>
        </Card>
      ) : null}
      {detail.id ? <FeeEstimate caseId={detail.id} /> : null}
      <Button
        label="Tiếp tục — Giấy tờ kèm theo"
        disabled={!ready}
        // CẦN CHỐT: MOB-02 — tải giấy tờ, ký số và gửi (bước 3–5) làm trên cổng công dân bản web, cùng route C-09.
        onPress={() => void Linking.openURL(`${WEB_PORTAL_URL}/ho-so/tao?ho_so=${encodeURIComponent(detail.id ?? "")}&buoc=3`)}
        testID="submit-next"
      />
      {!ready ? <Txt v="cap">Lưu và kiểm tra điều kiện trước khi sang bước giấy tờ. Bước 3–5 (giấy tờ, kiểm tra, ký số) mở trên cổng công dân bản web.</Txt> : null}
    </Stack>
  );
}

/** M-08 Nộp hồ sơ giao dịch (C-09): bước 1–2 trên ứng dụng; bước 3–5 trên cổng web. */
export function SubmitScreen() {
  const router = useRouter();
  const { signedIn } = useSession();
  const params = useLocalSearchParams<{ thua?: string; ho_so?: string }>();
  const [caseId, setCaseId] = useState<string | null>(params.ho_so ?? null);
  const draft = useQuery({
    queryKey: ["case-draft", caseId],
    queryFn: () => unwrap(api.transaction.GET("/cases/{id}", { params: { path: { id: caseId ?? "" } } })),
    enabled: signedIn && caseId !== null,
  });
  const step = caseId ? 2 : 1;
  return (
    <Screen title="Nộp hồ sơ giao dịch" back tab="parcels" testID="screen-submit" header={signedIn ? <StepHeader step={step} /> : undefined}>
      <RequireLogin>
        <MockNote />
        {caseId ? (
          <QueryBlock query={draft} blockName="Hồ sơ nháp">
            {(d) => (d.data ? <StepTwo detail={d.data} /> : null)}
          </QueryBlock>
        ) : params.thua ? (
          <StepOne parcelCode={params.thua} onCreated={setCaseId} />
        ) : (
          <View>
            <Card>
              <Stack gap={10}>
                <Txt v="sec">Chọn thửa đất</Txt>
                <Txt v="body">Vào “Thửa đất của tôi”, chọn thửa đủ điều kiện rồi bấm “Nộp hồ sơ giao dịch”.</Txt>
                <Button label="Mở Thửa đất của tôi" onPress={() => router.replace(ROUTES.myParcels)} />
              </Stack>
            </Card>
          </View>
        )}
      </RequireLogin>
    </Screen>
  );
}
