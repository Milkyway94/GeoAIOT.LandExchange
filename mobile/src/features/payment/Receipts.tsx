import { useMutation, useQuery } from "@tanstack/react-query";
import { Linking } from "react-native";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { TextLink } from "@/design/components/Button";
import { QueryBlock } from "@/design/components/States";
import { Card, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { isApiMocking } from "@/lib/env";
import { formatDate, formatVnd } from "@/lib/format";
import { receiptFeeLabel } from "./paymentView";

/** Biên lai điện tử của hồ sơ (GET /me/receipts); "Tải" lấy địa chỉ tải có hạn (GET /me/receipts/{id}/download). */
export function Receipts({ caseCode }: { caseCode: string }) {
  const q = useQuery({ queryKey: ["receipts"], queryFn: () => unwrap(api.transaction.GET("/me/receipts", { params: { query: { page: 1, page_size: 20 } } })) });
  const dl = useMutation({
    mutationFn: async (id: string) => (await unwrap(api.transaction.GET("/me/receipts/{id}/download", { params: { path: { id } } }))).data,
    onSuccess: (d) => {
      const url = d?.download_url;
      if (url && /^https?:\/\//.test(url) && !isApiMocking()) void Linking.openURL(url);
    },
  });
  return (
    <QueryBlock query={q} blockName="Biên lai điện tử">
      {(d) => {
        const rows = (d.data ?? []).filter((r) => r.case_code === caseCode);
        if (rows.length === 0) return null;
        return (
          <Card>
            <Stack gap={8}>
              <Txt v="sec">Biên lai điện tử</Txt>
              {rows.map((r) => (
                <Row key={r.id} gap={8} style={{ justifyContent: "space-between" }}>
                  <Stack gap={2} style={{ flex: 1 }}>
                    <Txt v="vl" mono>
                      {r.receipt_no}
                    </Txt>
                    <Txt v="cap" tn>
                      {receiptFeeLabel(r)} · {formatDate(r.settled_at)} · {formatVnd(r.amount_vnd)} đ
                    </Txt>
                  </Stack>
                  {r.has_document ? <TextLink label="Tải" onPress={() => dl.mutate(r.id)} /> : <Txt v="cap">Chưa có tệp</Txt>}
                </Row>
              ))}
              {dl.isError ? <Txt v="cap" c="err">{errorMessage(dl.error)}</Txt> : null}
              <Txt v="cap">Biên lai điện tử có giá trị như biên lai giấy, dùng được để quyết toán thuế.</Txt>
            </Stack>
          </Card>
        );
      }}
    </QueryBlock>
  );
}
