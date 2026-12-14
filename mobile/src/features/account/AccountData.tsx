import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import * as Crypto from "expo-crypto";
import { useState } from "react";
import { View } from "react-native";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { TextField } from "@/design/components/Field";
import { QueryBlock } from "@/design/components/States";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { formatDate, formatDateTime } from "@/lib/format";
import { PRIVACY_STATUS_VIEW, PRIVACY_TYPE_LABEL, canWithdrawConsent, privacyDueView } from "./accountView";

const PRIVACY_KEY = ["me-privacy-requests"] as const;
const CONSENT_KEY = ["me-consents"] as const;
// CẦN CHỐT: T2.13-SUBJECT-SCOPE — chưa có danh mục subject_scope; dùng nhóm ví dụ của docs/03 như cổng web.
const DELETION_SCOPE = "notification_contact";

function Consents() {
  const qc = useQueryClient();
  const q = useQuery({ queryKey: CONSENT_KEY, queryFn: () => unwrap(api.identity.GET("/me/consents")) });
  const withdraw = useMutation({
    mutationFn: (purpose: string) => unwrap(api.identity.DELETE("/me/consents/{purpose}", { params: { path: { purpose: purpose as never } } })),
    onSuccess: () => void qc.invalidateQueries({ queryKey: CONSENT_KEY }),
  });
  return (
    <QueryBlock query={q} blockName="Đồng ý xử lý dữ liệu" isEmpty={(d) => (d.data ?? []).length === 0} empty={{ title: "Chưa có đồng ý nào được ghi nhận", reason: "Đồng ý được ghi khi bạn hoàn thiện hồ sơ lần đầu." }}>
      {(d) => (
        <Stack gap={8}>
          {(d.data ?? []).map((c) => (
            <Stack key={c.id} gap={4}>
              <Txt v="body" w={600} c="tx">
                {c.purpose_text ?? c.purpose}
              </Txt>
              <Txt v="cap" tn>
                {c.status === "granted" ? `Đồng ý từ ${formatDate(c.granted_at)}` : `Đã rút ngày ${formatDate(c.withdrawn_at)}`}
              </Txt>
              {c.status === "granted" && canWithdrawConsent(c.purpose, c.is_mandatory) ? (
                <Button label="Rút lại đồng ý" variant="secondary" compact disabled={withdraw.isPending} onPress={() => withdraw.mutate(c.purpose)} testID={`withdraw-${c.purpose}`} />
              ) : c.status === "granted" ? (
                <Txt v="cap">Bắt buộc để giải quyết hồ sơ, không rút được</Txt>
              ) : null}
            </Stack>
          ))}
          {withdraw.isError ? (
            <Txt v="cap" c="err">
              {errorMessage(withdraw.error)}
            </Txt>
          ) : null}
        </Stack>
      )}
    </QueryBlock>
  );
}

function PrivacyRequests() {
  const q = useQuery({ queryKey: PRIVACY_KEY, queryFn: () => unwrap(api.identity.GET("/me/privacy-requests")) });
  const now = new Date();
  return (
    <QueryBlock query={q} blockName="Yêu cầu về dữ liệu cá nhân" isEmpty={(d) => (d.data ?? []).length === 0} empty={{ title: "Chưa có yêu cầu nào", reason: "Yêu cầu tải bản sao hoặc xoá dữ liệu bạn gửi sẽ hiện ở đây kèm hạn trả lời." }}>
      {(d) => (
        <Stack gap={8}>
          {(d.data ?? []).map((r) => {
            const due = privacyDueView(r, now);
            const st = r.status ? PRIVACY_STATUS_VIEW[r.status] : null;
            return (
              <Stack key={r.id} gap={2}>
                <Row gap={8} style={{ flexWrap: "wrap" }}>
                  <Txt v="cap" mono>
                    {r.request_code}
                  </Txt>
                  <Txt v="body" c="tx">
                    {r.request_type ? PRIVACY_TYPE_LABEL[r.request_type] : "—"}
                  </Txt>
                  {st ? <Badge tone={st.tone} label={st.label} /> : null}
                </Row>
                <Txt v="cap" tn c={due?.overdue ? "err" : "tx2"}>
                  Hạn trả lời {formatDateTime(r.due_at)}
                  {due ? ` · ${due.text}` : ""}
                </Txt>
              </Stack>
            );
          })}
        </Stack>
      )}
    </QueryBlock>
  );
}

/** "Dữ liệu của tôi": quyền của chủ thể dữ liệu theo Nghị định 13/2023/NĐ-CP. Hạn 72 giờ do máy chủ tính, không nới. */
export function MyDataSection() {
  const qc = useQueryClient();
  const [confirm, setConfirm] = useState(false);
  const [text, setText] = useState("");
  const [deleteKey] = useState(() => Crypto.randomUUID());
  const exportReq = useMutation({ mutationFn: () => unwrap(api.identity.GET("/me/data-export")), onSuccess: () => void qc.invalidateQueries({ queryKey: PRIVACY_KEY }) });
  const deletion = useMutation({
    mutationFn: () => unwrap(api.identity.POST("/me/deletion-request", { params: { header: { "Idempotency-Key": deleteKey } }, body: { subject_scope: DELETION_SCOPE, request_text: text.trim() } })),
    onSuccess: () => {
      setConfirm(false);
      void qc.invalidateQueries({ queryKey: PRIVACY_KEY });
    },
  });
  return (
    <Card testID="my-data">
      <Stack gap={12}>
        <Stack gap={2}>
          <Txt v="sec">Dữ liệu của tôi</Txt>
          <Txt v="cap">Quyền của chủ thể dữ liệu theo Nghị định 13/2023/NĐ-CP</Txt>
        </Stack>
        <Stack gap={6}>
          <Txt v="field">Tải bản sao</Txt>
          <Txt v="cap">Kết xuất dạng máy đọc được. Hạn trả lời 72 giờ kể từ khi tiếp nhận.</Txt>
          <Button label={exportReq.isSuccess ? "Đã gửi yêu cầu" : "Yêu cầu bản sao"} variant="secondary" compact disabled={exportReq.isPending || exportReq.isSuccess} onPress={() => exportReq.mutate()} testID="data-export" />
          {exportReq.isError ? <Txt v="cap" c="err">{errorMessage(exportReq.error)}</Txt> : null}
        </Stack>
        <Divider />
        <Stack gap={6}>
          <Txt v="field">Rút lại đồng ý</Txt>
          <Consents />
        </Stack>
        <Divider />
        <Stack gap={6}>
          <Txt v="field">Yêu cầu xoá</Txt>
          {confirm ? (
            <View style={{ gap: 8 }}>
              <TextField label="Dữ liệu bạn muốn xoá" required multiline value={text} onChangeText={setText} testID="deletion-text" />
              <Row gap={8}>
                <Button label="Gửi yêu cầu xoá" compact disabled={deletion.isPending || text.trim() === ""} onPress={() => deletion.mutate()} testID="deletion-submit" />
                <Button label="Huỷ" variant="secondary" compact onPress={() => setConfirm(false)} />
              </Row>
            </View>
          ) : (
            <Button label={deletion.isSuccess ? "Đã gửi yêu cầu" : "Yêu cầu xoá dữ liệu"} variant="secondary" compact disabled={deletion.isSuccess} onPress={() => setConfirm(true)} testID="deletion-open" />
          )}
          {deletion.isError ? <Txt v="cap" c="err">{errorMessage(deletion.error)}</Txt> : null}
          <Card tint="w">
            <Txt v="body" c="tx">
              Lưu ý: hồ sơ đã nộp và kết quả giải quyết thuộc tài liệu lưu trữ nhà nước, phải giữ theo quy định về lưu trữ nên không thể xoá theo yêu cầu.
            </Txt>
          </Card>
        </Stack>
        <Divider />
        <Stack gap={6}>
          <Txt v="field">Yêu cầu đã gửi</Txt>
          <PrivacyRequests />
        </Stack>
      </Stack>
    </Card>
  );
}
