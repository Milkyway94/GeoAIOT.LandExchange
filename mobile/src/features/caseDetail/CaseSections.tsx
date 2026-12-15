import { useRouter } from "expo-router";
import type { components } from "@/api/generated/transaction-service";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { AmountRow } from "@/design/components/KeyValue";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { canPay, isMine } from "@/features/payment/paymentView";
import { ROUTES } from "@/layout/routes";
import { formatDate, formatDateTime, formatVnd } from "@/lib/format";
import { COMPLAINT_WINDOW_DAYS, documentRowView, type ClosureView } from "./caseDetailView";

type CaseFees = components["schemas"]["CaseFees"];
type CaseDocument = components["schemas"]["CaseDocument"];

/**
 * Khối dừng hoặc đóng hồ sơ. rejected (từ chối về nội dung, được khiếu nại 30 ngày) và returned (trả lại vì quá hạn
 * bổ sung, nộp hồ sơ mới) kéo theo nghĩa vụ khác nhau — không dùng lẫn (CLAUDE.md).
 */
export function ClosureBlock({ v, caseCode }: { v: ClosureView; caseCode: string }) {
  const router = useRouter();
  if (v.kind === "rejected") {
    return (
      <Card edge="e" testID="closure-rejected">
        <Stack gap={8}>
          <Txt v="field" c="err">
            Hồ sơ bị từ chối
          </Txt>
          <Txt v="body" c="tx">
            Lý do: {v.reasonName ?? "Chưa nhận được văn bản nêu lý do"}
          </Txt>
          {v.legalBasis ? <Txt v="cap">Căn cứ: {v.legalBasis}</Txt> : null}
          <Txt v="body" tn>
            {v.appealDeadlineAt
              ? `Bạn được khiếu nại đến hết ngày ${formatDate(v.appealDeadlineAt)}.`
              : `Bạn được khiếu nại trong ${COMPLAINT_WINDOW_DAYS} ngày kể từ ngày nhận quyết định${v.decidedAt ? ` (${formatDate(v.decidedAt)})` : ""}.`}
          </Txt>
          <Button label="Gửi khiếu nại" variant="secondary" compact onPress={() => router.push(`${ROUTES.complaints}?loai=appeal&ho_so=${encodeURIComponent(caseCode)}`)} />
        </Stack>
      </Card>
    );
  }
  if (v.kind === "returned") {
    return (
      <Card edge="w" testID="closure-returned">
        <Stack gap={8}>
          <Txt v="field" c="warn">
            Hồ sơ bị trả lại
          </Txt>
          <Txt v="body" c="tx">
            Hồ sơ trả lại vì quá hạn bổ sung giấy tờ{v.decidedAt ? ` (${formatDate(v.decidedAt)})` : ""}. Đây không phải quyết định từ chối; bạn có thể nộp
            hồ sơ mới.
          </Txt>
          {v.note ? <Txt v="cap">{v.note}</Txt> : null}
          <Button label="Nộp hồ sơ mới" variant="secondary" compact onPress={() => router.push(ROUTES.myParcels)} />
        </Stack>
      </Card>
    );
  }
  if (v.kind === "suspended") {
    return (
      <Card edge="w" testID="closure-suspended">
        <Txt v="field" c="warn">
          Hồ sơ tạm dừng
        </Txt>
        <Txt v="body" c="tx">
          {v.note ?? "Hồ sơ tạm dừng theo văn bản của cơ quan có thẩm quyền."} Tiền đã nộp được giữ nguyên tại Kho bạc Nhà nước.
        </Txt>
      </Card>
    );
  }
  return (
    <Card testID="closure-cancelled">
      <Txt v="field">Bạn đã rút hồ sơ{v.decidedAt ? ` ngày ${formatDate(v.decidedAt)}` : ""}</Txt>
    </Card>
  );
}

/** Khoản phải nộp của công dân trên chi tiết hồ sơ; nộp ở màn M-10 khi cơ quan thuế đã có thông báo. */
export function FeesBlock({ fees, caseCode }: { fees: CaseFees; caseCode: string }) {
  const router = useRouter();
  const payable = canPay(fees);
  const mine = (fees.items ?? []).filter((i) => isMine(i) !== false);
  return (
    <Card testID="case-fees">
      <Stack gap={6}>
        <Row style={{ justifyContent: "space-between" }}>
          <Txt v="sec">Khoản phải nộp</Txt>
          <Badge tone={payable ? "w" : "n"} label={payable ? "Đến hạn nộp" : "Chưa đến hạn"} />
        </Row>
        <Txt v="cap">{payable ? `Cơ quan thuế đã xác định ${fees.tax_notice?.determined_at ? `ngày ${formatDate(fees.tax_notice.determined_at)}` : ""}.` : "Nộp ở bước 7, hệ thống sẽ thông báo trước."}</Txt>
        {mine.map((i) => (
          <AmountRow key={i.id} label={i.name ?? ""} value={i.status === "paid" ? "Đã nộp" : formatVnd(i.amount_vnd)} />
        ))}
        <Divider />
        <AmountRow label="Phần bạn nộp" value={formatVnd(fees.totals?.my_payable_vnd)} strong />
        {payable ? <Button label="Nộp nghĩa vụ tài chính" onPress={() => router.push(ROUTES.payment(caseCode))} /> : null}
      </Stack>
    </Card>
  );
}

/** Hồ sơ đã nộp. Giấy tờ nhân thân lấy từ VNeID, công dân không nộp (ràng buộc 8). */
export function DocumentsBlock({ docs }: { docs: readonly CaseDocument[] }) {
  return (
    <Card testID="case-documents">
      <Stack gap={8}>
        <Txt v="sec">Hồ sơ đã nộp ({docs.length + 1})</Txt>
        {docs.map((d) => {
          const v = documentRowView(d.review_status);
          return (
            <Row key={d.id} gap={8} style={{ justifyContent: "space-between", alignItems: "flex-start" }}>
              <Stack gap={2} style={{ flex: 1 }}>
                <Txt v="body" c="tx">
                  {d.document_type?.name ?? d.file_name ?? ""}
                </Txt>
                {d.uploaded_at ? (
                  <Txt v="cap" tn>
                    Tải lên {formatDateTime(d.uploaded_at)}
                  </Txt>
                ) : null}
              </Stack>
              <Badge tone={v.tone} label={v.label} />
            </Row>
          );
        })}
        <Row gap={8} style={{ justifyContent: "space-between" }}>
          <Txt v="body" c="tx" style={{ flex: 1 }}>
            Giấy tờ nhân thân — từ VNeID
          </Txt>
          <Badge tone="ok" label="Tự lấy" />
        </Row>
      </Stack>
    </Card>
  );
}
