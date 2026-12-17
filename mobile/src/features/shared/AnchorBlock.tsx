import { Card, Row, Stack } from "@/design/components/Surface";
import { Badge } from "@/design/components/Badge";
import { Txt } from "@/design/components/Txt";
import type { AnchorView } from "@/features/listing/listingView";
import { formatDateTime } from "@/lib/format";

/**
 * Khối ghi mốc sổ cái (ràng buộc 6): chỉ hiện mã xác minh khi máy chủ trả status confirmed VÀ có mã; mọi trường hợp
 * khác ghi "Đang chờ ghi mốc". Không bao giờ dựng mã giả, không hiện mã băm hay số khối.
 */
export function AnchorBlock({ view, intro }: { view: AnchorView; intro: string }) {
  return (
    <Card testID="anchor-block">
      <Stack gap={8}>
        <Row style={{ justifyContent: "space-between" }}>
          <Txt v="sec" style={{ flex: 1 }}>
            Ghi mốc trên sổ cái điện tử
          </Txt>
          <Badge tone={view.tone === "m" ? "m" : view.tone} label={view.label} />
        </Row>
        <Txt v="body">{intro}</Txt>
        {view.anchored && view.verificationCode ? (
          <Stack gap={2}>
            <Txt v="lb">Mã xác minh</Txt>
            <Txt v="vl" mono selectable testID="anchor-code">
              {view.verificationCode}
            </Txt>
            <Txt v="cap" tn>
              Ghi mốc lúc {formatDateTime(view.anchoredAt)}
            </Txt>
          </Stack>
        ) : (
          <Txt v="cap" testID="anchor-pending">
            Mã xác minh sẽ hiển thị sau khi mốc được ghi xong. Hồ sơ vẫn được xử lý bình thường trong lúc chờ.
          </Txt>
        )}
      </Stack>
    </Card>
  );
}
