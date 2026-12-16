import { useQuery } from "@tanstack/react-query";
import { useLocalSearchParams, useRouter } from "expo-router";
import { useEffect } from "react";
import { Linking } from "react-native";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { KeyValueGrid } from "@/design/components/KeyValue";
import { MockNote } from "@/design/components/MockNote";
import { QueryBlock } from "@/design/components/States";
import { Card, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { WipBlock } from "@/design/components/Wip";
import { listingStatusView } from "@/design/status";
import { AnchorBlock } from "@/features/shared/AnchorBlock";
import { LegalChecks } from "@/features/shared/LegalChecks";
import { useSession } from "@/features/session/SessionProvider";
import { ROUTES } from "@/layout/routes";
import { Screen } from "@/layout/Screen";
import { WEB_PORTAL_URL } from "@/lib/env";
import { formatArea, formatPricePerM2, formatPriceShort, unitName } from "@/lib/format";
import { TERM_LABEL, anchorView, isListingInactive, viewSource } from "./listingView";
import { operatorName } from "@/lib/locality";

const ANCHOR_INTRO =
  "Mọi mốc xử lý được ghi lên sổ cái điện tử do nhiều cơ quan cùng vận hành và xác nhận, không cơ quan nào sửa hay xoá được về sau.";

/** M-05 Chi tiết thửa đất và tin rao bán (C-04): GET /listings/{id}. */
export function ListingScreen() {
  const router = useRouter();
  const { signedIn } = useSession();
  const { id = "", nguon } = useLocalSearchParams<{ id: string; nguon?: string }>();
  const q = useQuery({
    queryKey: ["listing", id],
    queryFn: () => unwrap(api.transaction.GET("/listings/{id}", { params: { path: { id } } })),
    enabled: id !== "",
  });

  useEffect(() => {
    if (!id) return;
    // Ghi lượt xem (máy chủ trả 204); lỗi không ảnh hưởng hiển thị, không lưu IP.
    void api.transaction.POST("/listings/{id}/views", { params: { path: { id } }, body: { source: viewSource(nguon) } }).catch(() => undefined);
  }, [id, nguon]);

  const l = q.data?.data;
  const canRegister = l?.status === "published";
  const register = () => {
    if (!signedIn) {
      router.push(`${ROUTES.login}?quay_lai=${encodeURIComponent(ROUTES.listing(id))}`);
      return;
    }
    // CẦN CHỐT: MOB-02 — chọn hình thức (C-17) chưa có bản điện thoại; mở cổng công dân bản web cùng route.
    void Linking.openURL(`${WEB_PORTAL_URL}/ho-so/chon-hinh-thuc`);
  };

  return (
    <Screen
      title="Chi tiết thửa đất"
      subtitle={l?.case_code}
      back
      tab="search"
      testID="screen-listing"
      footer={canRegister ? <Button label="Gửi đề nghị giao dịch" onPress={register} testID="listing-register" /> : undefined}
    >
      <QueryBlock query={q} blockName="Chi tiết thửa đất">
        {(d) => {
          const x = d.data;
          if (!x) return null;
          const st = x.status ? listingStatusView(x.status) : null;
          return (
            <Stack gap={16}>
              <Stack gap={8}>
                <Row gap={8} style={{ flexWrap: "wrap" }}>
                  {st ? <Badge tone={st.tone} label={st.label} /> : null}
                  <MockNote />
                </Row>
                {x.status && isListingInactive(x.status) ? (
                  <Txt v="body" c="warn">
                    Tin không còn hiệu lực.
                  </Txt>
                ) : null}
                <Txt v="title">{x.title}</Txt>
                <Txt v="body">{x.address_display ?? unitName(x.admin_unit)}</Txt>
              </Stack>

              <Card>
                <Txt v="lb">Giá rao</Txt>
                <Row gap={10} style={{ alignItems: "baseline" }}>
                  <Txt v="big" c="pri" tn>
                    {formatPriceShort(x.price_vnd)}
                  </Txt>
                  <Txt v="body" tn>
                    {formatPricePerM2(x.price_per_m2)}
                  </Txt>
                </Row>
                <Txt v="cap">Giá do bên bán khai, không phải giá do cơ quan nhà nước xác định. Đối chiếu bảng giá đất: chưa đối chiếu.</Txt>
              </Card>

              <Card>
                <KeyValueGrid
                  items={[
                    { label: "Diện tích", value: formatArea(x.area_m2), tn: true },
                    { label: "Loại đất", value: x.land_type?.name ?? x.land_type?.code ?? "—" },
                    { label: "Số tờ bản đồ", value: x.map_sheet_no ?? "—", tn: true },
                    { label: "Thời hạn", value: x.term_type ? TERM_LABEL[x.term_type] : "—" },
                    { label: "Số GCN", value: x.certificate_no ?? "—", tn: true },
                    { label: "Hình thức", value: "Chuyển nhượng" },
                  ]}
                />
              </Card>

              <LegalChecks
                conditions={x.article55 ?? []}
                supplementary={x.supplementary_checks ?? []}
                lead={
                  x.verified_by_agency
                    ? "Cán bộ đã xác thực bốn khoản tại Điều 55 Luật KDBĐS 2023."
                    : "Tin đang chờ cán bộ xác thực bốn khoản tại Điều 55 Luật KDBĐS 2023."
                }
              />

              <AnchorBlock view={anchorView(x.blockchain_anchor)} intro={ANCHOR_INTRO} />

              <WipBlock
                title="AI định giá"
                text="Ước lượng giá tham khảo cho thửa đất từ dữ liệu giao dịch đã công bố, để đối chiếu với giá bên bán rao."
              />

              <Card>
                <Stack gap={4}>
                  <Txt v="lb">Cơ quan quản lý hồ sơ</Txt>
                  <Txt v="vl">{x.verified_by_agency ?? "Chưa có đơn vị xác thực"}</Txt>
                  <Txt v="cap">{operatorName()}</Txt>
                  {x.contact_phone_masked ? (
                    <Txt v="cap" tn>
                      Liên hệ người đăng: {x.contact_phone_masked}
                    </Txt>
                  ) : null}
                </Stack>
              </Card>
            </Stack>
          );
        }}
      </QueryBlock>
    </Screen>
  );
}
