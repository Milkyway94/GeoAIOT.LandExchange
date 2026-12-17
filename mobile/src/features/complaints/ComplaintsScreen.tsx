import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import * as Crypto from "expo-crypto";
import { useLocalSearchParams } from "expo-router";
import { useState } from "react";
import { View } from "react-native";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/transaction-service";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { ChoiceCard } from "@/design/components/Choice";
import { CheckBox, SelectField, TextField } from "@/design/components/Field";
import { MockNote } from "@/design/components/MockNote";
import { QueryBlock } from "@/design/components/States";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { SUBMIT_CASE_TYPE_LABEL_ALL as CASE_TYPE_LABEL } from "@/features/submit/caseTypes";
import { useSession } from "@/features/session/SessionProvider";
import { RequireLogin } from "@/layout/RequireLogin";
import { Screen } from "@/layout/Screen";
import { formatDate } from "@/lib/format";
import { COMPLAINT_STATUS_VIEW, COMPLAINT_TYPES, COMPLAINT_TYPE_SHORT, lateFilingNote, parseComplaintType, validateComplaint, type ComplaintErrors, type ComplaintType } from "./complaintView";
import { HotlineLink } from "@/features/shared/HotlineLink";
import { LOCALITY, operatorName } from "@/lib/locality";

type Complaint = components["schemas"]["Complaint"];
const NO_CASE = "__khong";

function LateNote({ c, testID }: { c: Complaint; testID?: string }) {
  const note = lateFilingNote(c, formatDate);
  return note ? (
    <Txt v="cap" c="warn" testID={testID}>
      {note}
    </Txt>
  ) : null;
}

function Receipt({ c }: { c: Complaint }) {
  return (
    <Card edge="ok" testID="complaint-receipt">
      <Stack gap={6}>
        <Txt v="field" c="ok">
          Đã gửi. Giấy biên nhận số {c.receipt_no ?? c.complaint_code}
        </Txt>
        <Txt v="body" tn>
          Mã tra cứu {c.complaint_code} · hạn trả lời {formatDate(c.due_at)}
        </Txt>
        <LateNote c={c} testID="complaint-receipt-late" />
      </Stack>
    </Card>
  );
}

function SentList() {
  const q = useQuery({ queryKey: ["complaints"], queryFn: () => unwrap(api.transaction.GET("/complaints", { params: { query: { page_size: 20 } } })) });
  return (
    <QueryBlock query={q} blockName="Văn bản bạn đã gửi" isEmpty={(d) => (d.data ?? []).length === 0} empty={{ title: "Chưa gửi văn bản nào", reason: "Văn bản bạn gửi sẽ hiện ở đây kèm hạn trả lời." }}>
      {(d) => (
        <Card testID="complaint-list">
          <Stack gap={8}>
            <Row gap={8}>
              <Txt v="sec">Văn bản bạn đã gửi</Txt>
              <Txt v="cap" tn>
                {(d.data ?? []).length}
              </Txt>
            </Row>
            {(d.data ?? []).map((c, i) => {
              const st = c.status ? COMPLAINT_STATUS_VIEW[c.status] : null;
              const answer = c.responses?.[c.responses.length - 1];
              return (
                <View key={c.id}>
                  {i > 0 ? <Divider /> : null}
                  <Stack gap={4} style={{ paddingVertical: 6 }}>
                    <Row gap={8} style={{ flexWrap: "wrap" }}>
                      <Txt v="cap" mono>
                        {c.complaint_code}
                      </Txt>
                      {c.complaint_type ? <Badge tone="n" label={COMPLAINT_TYPE_SHORT[c.complaint_type]} /> : null}
                      {st ? <Badge tone={st.tone} label={st.label} /> : null}
                    </Row>
                    <Txt v="body" w={600} c="tx">
                      {c.title}
                    </Txt>
                    <Txt v="cap" tn>
                      Gửi ngày {formatDate(c.submitted_at)} · Hạn trả lời {formatDate(c.due_at)}
                    </Txt>
                    <LateNote c={c} />
                    {answer?.content ? <Txt v="body">{answer.content}</Txt> : null}
                    {answer?.legal_basis ? <Txt v="cap">Căn cứ: {answer.legal_basis}</Txt> : null}
                  </Stack>
                </View>
              );
            })}
          </Stack>
        </Card>
      )}
    </QueryBlock>
  );
}

/** M-13 Phản ánh và khiếu nại (C-14). Sàn chuyển văn bản tới cơ quan có thẩm quyền; sàn không phán quyết tranh chấp. */
export function ComplaintsScreen() {
  const qc = useQueryClient();
  const { signedIn } = useSession();
  const params = useLocalSearchParams<{ loai?: string; ho_so?: string }>();
  const [type, setType] = useState<ComplaintType>(parseComplaintType(params.loai));
  const [caseCode, setCaseCode] = useState<string>(params.ho_so ?? NO_CASE);
  const [title, setTitle] = useState("");
  const [content, setContent] = useState("");
  const [declared, setDeclared] = useState(false);
  const [errors, setErrors] = useState<ComplaintErrors>({});
  const [idem, setIdem] = useState(() => Crypto.randomUUID());
  const cases = useQuery({
    queryKey: ["cases", "mine"],
    queryFn: () => unwrap(api.transaction.GET("/cases", { params: { query: { page_size: 20 } } })),
    enabled: signedIn,
  });
  const caseList = cases.data?.data ?? [];
  const send = useMutation({
    mutationFn: () => {
      const caseId = caseList.find((x) => x.case_code === caseCode)?.id ?? null;
      return unwrap(api.transaction.POST("/complaints", { params: { header: { "Idempotency-Key": idem } }, body: { complaint_type: type, case_id: caseId, title: title.trim(), content: content.trim(), declaration_confirmed: true } }));
    },
    onSuccess: () => {
      setTitle("");
      setContent("");
      setDeclared(false);
      setIdem(Crypto.randomUUID());
      void qc.invalidateQueries({ queryKey: ["complaints"] });
    },
  });
  const submit = () => {
    const e = validateComplaint({ type, caseId: null, title, content, declared });
    setErrors(e);
    if (Object.keys(e).length === 0) send.mutate();
  };
  return (
    <Screen title="Phản ánh và khiếu nại" back tab="account" testID="screen-complaints">
      <RequireLogin>
        <MockNote />
        {send.data?.data ? <Receipt c={send.data.data} /> : null}
        <Card>
          <Stack gap={10}>
            <Txt v="sec">Nội dung bạn muốn gửi</Txt>
            <Txt v="cap">Chọn đúng loại để văn bản được chuyển tới đúng bộ phận và áp đúng thời hạn trả lời theo quy định.</Txt>
            {COMPLAINT_TYPES.map((t) => (
              <ChoiceCard key={t.type} title={t.label} sub={t.sub} meta={t.due} on={type === t.type} onPress={() => setType(t.type)} testID={`ctype-${t.type}`} />
            ))}
          </Stack>
        </Card>
        <Card>
          <Stack gap={6}>
            <Txt v="sec">Khi nào dùng loại nào</Txt>
            <Txt v="body">Phản ánh, kiến nghị — góp ý về cách phục vụ, thủ tục rườm rà, xử lý chậm. Không nhằm thay đổi một quyết định cụ thể.</Txt>
            <Txt v="body">Khiếu nại — khi bạn cho rằng một quyết định hành chính xâm phạm quyền lợi của mình, ví dụ hồ sơ bị từ chối. Phải gửi trong 30 ngày kể từ ngày nhận quyết định.</Txt>
            <Txt v="body">Tố cáo — khi phát hiện cán bộ có hành vi vi phạm pháp luật. Danh tính người tố cáo được bảo vệ theo quy định.</Txt>
          </Stack>
        </Card>
        <Card>
          <Stack gap={12}>
            <SelectField
              label="Liên quan đến hồ sơ nào"
              value={caseCode}
              options={[
                ...caseList.map((x) => ({ value: x.case_code ?? "", label: `${x.case_code} — ${x.case_type ? CASE_TYPE_LABEL[x.case_type] : ""}` })),
                { value: NO_CASE, label: "Không liên quan hồ sơ cụ thể" },
              ]}
              onChange={setCaseCode}
              testID="complaint-case"
            />
            <TextField label="Tiêu đề" required value={title} onChangeText={setTitle} error={errors.title} testID="complaint-title" />
            <TextField
              label="Nội dung chi tiết"
              required
              multiline
              value={content}
              onChangeText={setContent}
              error={errors.content}
              hint="Nêu càng cụ thể thì cơ quan càng xử lý nhanh. Tránh thông tin không liên quan tới sự việc."
              testID="complaint-content"
            />
            {/* CẦN CHỐT: MOB-06 — ComplaintCreateRequest chưa có tài liệu kèm theo và bản nháp; artboard có "Tài liệu kèm theo", "Lưu nháp". */}
            <Txt v="cap">Tài liệu kèm theo chưa gửi được qua ứng dụng; bạn nộp bổ sung khi cơ quan yêu cầu.</Txt>
            <CheckBox
              label="Tôi cam đoan nội dung trình bày là đúng sự thật và chịu trách nhiệm trước pháp luật về nội dung đã gửi."
              checked={declared}
              onChange={setDeclared}
              testID="complaint-declare"
            />
            {errors.declared ? (
              <Txt v="cap" c="err">
                {errors.declared}
              </Txt>
            ) : null}
            {send.isError ? (
              <Txt v="body" c="err" accessibilityRole="alert">
                {errorMessage(send.error)}
              </Txt>
            ) : null}
            <Button label="Gửi đi" loading={send.isPending} onPress={submit} testID="complaint-submit" />
          </Stack>
        </Card>
        <Card>
          <Stack gap={6}>
            <Txt v="sec">Quyền của bạn</Txt>
            <Txt v="body">Được nhận giấy biên nhận ngay khi gửi, có mã tra cứu.</Txt>
            <Txt v="body">Được trả lời bằng văn bản trong thời hạn, nêu rõ căn cứ pháp lý.</Txt>
            <Txt v="body">Nếu không đồng ý kết quả, được khiếu nại lần hai hoặc khởi kiện hành chính ra toà.</Txt>
          </Stack>
        </Card>
        <SentList />
        <Card>
          <Stack gap={6}>
            <Txt v="sec">Kênh khác</Txt>
            <HotlineLink />
            <Txt v="cap">
              Tiếp công dân trực tiếp tại {operatorName()}
              {LOCALITY.supportAddress ? `, ${LOCALITY.supportAddress}` : ""}.
            </Txt>
          </Stack>
        </Card>
      </RequireLogin>
    </Screen>
  );
}
