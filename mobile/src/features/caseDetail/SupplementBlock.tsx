import { useMutation, useQueryClient } from "@tanstack/react-query";
import * as DocumentPicker from "expo-document-picker";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { Card, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { uploadDocument, validateFile, type PickedFile } from "@/features/submit/documents";
import { isApiMocking } from "@/lib/env";
import { formatDate } from "@/lib/format";
import { daysLeft } from "./caseDetailView";

type Supplement = components["schemas"]["SupplementRequest"];

/** Chọn một tệp PDF, JPG hoặc PNG từ thiết bị. Ở chế độ giả lập trả tệp giả lập, không mở trình chọn. */
export async function pickFile(): Promise<PickedFile | null> {
  if (isApiMocking()) return { uri: "file:///gia-lap.pdf", name: "giay-to-gia-lap.pdf", type: "application/pdf", size: 120_000 };
  const r = await DocumentPicker.getDocumentAsync({ type: ["application/pdf", "image/jpeg", "image/png"], copyToCacheDirectory: true });
  const a = r.canceled ? null : r.assets[0];
  if (!a) return null;
  return { uri: a.uri, name: a.name, type: a.mimeType ?? "application/octet-stream", size: a.size ?? 0 };
}

/**
 * Yêu cầu bổ sung đang mở (M-09 khối "Bạn cần nộp lại"): tải từng giấy tờ được yêu cầu rồi gửi bằng
 * POST /cases/{id}/supplements/{sup_id}/fulfil. Không có ô tải giấy tờ nhân thân (ràng buộc 8).
 */
export function SupplementBlock({ caseId, sup, names }: { caseId: string; sup: Supplement; names: Readonly<Record<string, string>> }) {
  const qc = useQueryClient();
  const codes = sup.requested_document_types ?? [];
  const [done, setDone] = useState<Readonly<Record<string, string>>>({});
  const [err, setErr] = useState<string | null>(null);
  const upload = useMutation({
    mutationFn: async (code: string) => {
      const f = await pickFile();
      if (!f) return null;
      const bad = validateFile({ size: f.size, type: f.type });
      if (bad) throw new Error(bad);
      await uploadDocument(caseId, code, f, sup.id);
      return { code, name: f.name };
    },
    onSuccess: (r) => {
      setErr(null);
      if (r) setDone((d) => ({ ...d, [r.code]: r.name }));
    },
    onError: (e) => setErr(e instanceof Error && !("status" in e) ? e.message : errorMessage(e)),
  });
  const fulfil = useMutation({
    mutationFn: () => unwrap(api.transaction.POST("/cases/{id}/supplements/{sup_id}/fulfil", { params: { path: { id: caseId, sup_id: sup.id ?? "" } } })),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ["case"] }),
    onError: (e) => setErr(errorMessage(e)),
  });
  const left = daysLeft(sup.due_at, new Date());
  const allDone = codes.length > 0 && codes.every((c) => done[c]);
  if (fulfil.isSuccess) {
    return (
      <Card edge="ok" testID="supplement-sent">
        <Txt v="field">Đã gửi giấy tờ bổ sung. Cơ quan sẽ tiếp tục xử lý hồ sơ.</Txt>
      </Card>
    );
  }
  return (
    <Card tint="e" testID="supplement-block">
      <Stack gap={10}>
        <Txt v="field" c="err">
          Bạn cần nộp lại {codes.length} giấy tờ
        </Txt>
        {sup.reason_text ? (
          <Txt v="body" c="tx">
            {sup.reason_text}
          </Txt>
        ) : null}
        {sup.due_at ? (
          <Txt v="body" w={600} c="err" tn>
            Hạn {formatDate(sup.due_at)}
            {left !== null ? (left > 0 ? ` — còn ${left} ngày` : " — đã quá hạn") : ""}
          </Txt>
        ) : null}
        {codes.map((code) => (
          <Row key={code} gap={8} style={{ justifyContent: "space-between", flexWrap: "wrap" }}>
            <Txt v="body" c="tx" style={{ flex: 1 }}>
              {names[code] ?? code}
            </Txt>
            {done[code] ? (
              <Badge tone="ok" label="Đã tải lên" />
            ) : (
              <Button label="Chọn tệp" variant="secondary" compact loading={upload.isPending && upload.variables === code} onPress={() => upload.mutate(code)} testID={`pick-${code}`} />
            )}
          </Row>
        ))}
        {err ? (
          <Txt v="body" c="err" accessibilityRole="alert">
            {err}
          </Txt>
        ) : null}
        <Button label="Gửi giấy tờ bổ sung" disabled={!allDone} loading={fulfil.isPending} onPress={() => fulfil.mutate()} testID="supplement-fulfil" />
      </Stack>
    </Card>
  );
}
