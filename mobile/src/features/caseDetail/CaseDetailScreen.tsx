import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useLocalSearchParams, useRouter } from "expo-router";
import { Phone, MessageSquare } from "lucide-react-native";
import { Alert, Linking } from "react-native";
import { api } from "@/api/client";
import type { components } from "@/api/generated/transaction-service";
import { errorMessage, unwrap } from "@/api/errors";
import { Badge } from "@/design/components/Badge";
import { Button } from "@/design/components/Button";
import { MockNote } from "@/design/components/MockNote";
import { QueryBlock } from "@/design/components/States";
import { Card, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { caseStateView, displayStep, progressSteps } from "@/design/status";
import { SUBMIT_CASE_TYPE_LABEL_ALL } from "@/features/submit/caseTypes";
import { AnchorBlock } from "@/features/shared/AnchorBlock";
import { StepList } from "@/features/shared/StepList";
import { useSession } from "@/features/session/SessionProvider";
import { ROUTES } from "@/layout/routes";
import { RequireLogin } from "@/layout/RequireLogin";
import { Screen } from "@/layout/Screen";
import { formatDate, formatDateTime, unitName } from "@/lib/format";
import { agencyTelUrl, canWithdraw, caseAnchorView, closureView } from "./caseDetailView";
import { ClosureBlock, DocumentsBlock, FeesBlock } from "./CaseSections";
import { SupplementBlock } from "./SupplementBlock";
import { useCaseDetail } from "./useCaseByCode";

const ANCHOR_INTRO = "Quyết định về hồ sơ được ghi mốc lên sổ cái điện tử; dùng mã xác minh để tra cứu tính toàn vẹn.";

type HandlingAgency = components["schemas"]["CitizenCaseDetail"]["handling_agency"];

/** Khối "Cơ quan đang xử lý" (M-CitizenCaseDetail): tên, địa chỉ, nút "Gọi" khi chi nhánh có số công khai, nút "Hỏi". */
function AgencyBlock({ agency, onAsk }: { agency: HandlingAgency; onAsk: () => void }) {
  const { c } = useTheme();
  const branch = agency?.registry_branch;
  const tel = agencyTelUrl(branch?.phone);
  return (
    <Card testID="case-agency">
      <Stack gap={8}>
        <Txt v="lb">Cơ quan đang xử lý</Txt>
        <Txt v="field">{branch?.name ?? unitName(agency?.admin_unit)}</Txt>
        {branch?.address ? <Txt v="body">{branch.address}</Txt> : null}
        <Row gap={9}>
          {tel ? (
            <Button
              label="Gọi"
              variant="secondary"
              compact
              icon={<Phone size={16} color={c.tx2} />}
              style={{ flex: 1 }}
              accessibilityHint={`Gọi ${branch?.phone ?? ""}`}
              onPress={() => void Linking.openURL(tel).catch(() => Alert.alert("Không mở được ứng dụng gọi điện", branch?.phone ?? ""))}
              testID="agency-call"
            />
          ) : null}
          <Button label="Hỏi" variant="secondary" compact icon={<MessageSquare size={16} color={c.tx2} />} style={{ flex: 1 }} onPress={onAsk} testID="agency-ask" />
        </Row>
      </Stack>
    </Card>
  );
}

/** M-09 Chi tiết hồ sơ của tôi (C-10): GET /cases?case_code= → GET /cases/{id}. */
export function CaseDetailScreen() {
  const router = useRouter();
  const qc = useQueryClient();
  const { signedIn } = useSession();
  const { case_code = "" } = useLocalSearchParams<{ case_code: string }>();
  const q = useCaseDetail(case_code, signedIn);
  const d = q.data?.data;
  const cancel = useMutation({
    mutationFn: () => unwrap(api.transaction.POST("/cases/{id}/cancel", { params: { path: { id: d?.id ?? "" }, header: { "If-Match": String(d?.version ?? "") } }, body: {} })),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ["case"] }),
    onError: (e) => Alert.alert("Chưa rút được hồ sơ", errorMessage(e)),
  });
  const confirmCancel = () =>
    Alert.alert("Rút hồ sơ", "Hồ sơ sẽ dừng xử lý. Phí đã nộp không hoàn. Bạn chắc chắn rút hồ sơ?", [
      { text: "Không", style: "cancel" },
      { text: "Rút hồ sơ", style: "destructive", onPress: () => cancel.mutate() },
    ]);

  const subtitle = d ? `${d.case_type ? SUBMIT_CASE_TYPE_LABEL_ALL[d.case_type] : ""} · ${unitName(d.parcel?.admin_unit)}` : undefined;
  return (
    <Screen title={case_code} monoTitle subtitle={subtitle} back tab="cases" testID="screen-case">
      <RequireLogin>
        <QueryBlock query={q} blockName="Chi tiết hồ sơ">
          {() => {
            if (!d?.state || !d.case_type) return null;
            const st = caseStateView(d.state, d.case_type);
            const closure = closureView(d.state, d.timeline ?? [], d.reject_reason);
            const current = displayStep(d.state, d.step_no);
            const at = (s: string) => d.timeline?.find((e) => e.to_state === s)?.occurred_at;
            const meta: Record<number, string> = {};
            const sub = at("submitted");
            const rec = at("received");
            if (sub) meta[1] = formatDateTime(sub);
            if (rec) meta[2] = formatDateTime(rec);
            const docNames = Object.fromEntries((d.documents ?? []).map((x) => [x.document_type?.code ?? "", x.document_type?.name ?? ""]));
            return (
              <Stack gap={16}>
                <Row gap={8} style={{ flexWrap: "wrap" }}>
                  <Badge tone={st.tone} label={st.label} />
                  <MockNote />
                </Row>
                {closure ? <ClosureBlock v={closure} caseCode={case_code} /> : null}
                {d.open_supplement?.status === "open" && d.id ? <SupplementBlock caseId={d.id} sup={d.open_supplement} names={docNames} /> : null}

                <Card>
                  <Stack gap={10}>
                    <Txt v="sec">
                      Tiến độ{current ? ` — bước ${current} trong 8` : ""}
                    </Txt>
                    <StepList steps={progressSteps(d.case_type, current)} meta={meta} />
                  </Stack>
                </Card>

                {d.current_step_due_at && !closure ? (
                  <Card tint="i">
                    <Txt v="lb">Hạn xử lý bước hiện tại</Txt>
                    <Txt v="vl" tn>
                      {formatDate(d.current_step_due_at)}
                    </Txt>
                  </Card>
                ) : null}

                {d.fees ? <FeesBlock fees={d.fees} caseCode={case_code} /> : null}
                <DocumentsBlock docs={d.documents ?? []} />

                <AgencyBlock agency={d.handling_agency} onAsk={() => router.push(`${ROUTES.complaints}?ho_so=${encodeURIComponent(case_code)}`)} />

                <AnchorBlock view={caseAnchorView(d.decision_anchor)} intro={ANCHOR_INTRO} />

                <Card>
                  <Stack gap={8}>
                    <Txt v="sec">Quyền của bạn</Txt>
                    <Txt v="body">Hồ sơ xử lý quá thời hạn, bạn có quyền gửi phản ánh.</Txt>
                    <Txt v="body">Bị từ chối, bạn được nhận văn bản nêu lý do và khiếu nại trong 30 ngày.</Txt>
                    <Txt v="body">Có thể rút hồ sơ trước khi công chứng. Phí đã nộp không hoàn.</Txt>
                    {canWithdraw(d.state) ? <Button label="Rút hồ sơ" variant="secondary" compact loading={cancel.isPending} onPress={confirmCancel} /> : null}
                  </Stack>
                </Card>
              </Stack>
            );
          }}
        </QueryBlock>
      </RequireLogin>
    </Screen>
  );
}
