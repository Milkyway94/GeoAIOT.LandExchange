import { CircleAlert, CircleCheck, CircleDashed, CircleX } from "lucide-react-native";
import { View } from "react-native";
import type { components } from "@/api/generated/transaction-service";
import { Badge } from "@/design/components/Badge";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { Txt } from "@/design/components/Txt";
import { ARTICLE55_LABELS, article55ResultView } from "@/design/status";
import { ARTICLE55_ORDER, countPassed } from "@/design/status/article55";
import { useTheme } from "@/design/theme";

type Result = components["schemas"]["VerificationResult"];
type Condition = { condition_code?: components["schemas"]["VerificationConditionCode"]; result?: Result; source_reference?: string | null };
type Supplementary = { check_code?: string; result?: Result; source_reference?: string | null };

function ResultIcon({ result }: { result: Result | undefined }) {
  const { c } = useTheme();
  if (result === "pass") return <CircleCheck size={18} color={c.ok} />;
  if (result === "fail") return <CircleX size={18} color={c.err} />;
  if (result === "manual_check") return <CircleAlert size={18} color={c.warn} />;
  return <CircleDashed size={18} color={c.tx3} />;
}

function Line({ no, text, result, source }: { no: number; text: string; result: Result | undefined; source?: string | null }) {
  const view = article55ResultView(result);
  return (
    <Row gap={10} style={{ alignItems: "flex-start", paddingVertical: 6 }}>
      <View style={{ paddingTop: 2 }}>
        <ResultIcon result={result} />
      </View>
      <Stack gap={4} style={{ flex: 1 }}>
        <Txt v="body" c="tx">
          {no}. {text}
        </Txt>
        {source ? <Txt v="cap">{source}</Txt> : null}
        {result !== "pass" ? <Badge tone={view.tone} label={view.label} /> : null}
      </Stack>
    </Row>
  );
}

interface LegalChecksProps {
  conditions: readonly Condition[];
  supplementary: readonly Supplementary[];
  /** Câu dẫn dưới tiêu đề (ai đã kiểm, kết quả sơ bộ hay chính thức). */
  lead: string;
  /** Câu giải thích dưới tiêu đề kiểm bổ sung (màn nộp hồ sơ). */
  supplementaryLead?: string;
  showSources?: boolean;
}

/**
 * Bốn khoản Điều 55 Luật KDBĐS 2023 (đúng 4 khoản) và kiểm bổ sung thứ năm "không bị hạn chế quyền" — tách riêng,
 * không cộng vào số khoản Điều 55. manual_check không bao giờ hiển thị như đạt (docs/07 C-04, UI-04).
 */
export function LegalChecks({ conditions, supplementary, lead, supplementaryLead, showSources }: LegalChecksProps) {
  const byCode = new Map(conditions.map((x) => [x.condition_code, x]));
  const passed = countPassed(ARTICLE55_ORDER.map((code) => byCode.get(code)?.result));
  const extra = supplementary.find((s) => s.check_code === "no_right_restriction");
  return (
    <Card testID="legal-checks">
      <Stack gap={8}>
        <Row style={{ justifyContent: "space-between" }}>
          <Txt v="sec">Bốn khoản của Điều 55</Txt>
          <Badge tone={passed === 4 ? "ok" : "w"} label={`${passed}/4 đạt`} />
        </Row>
        <Txt v="cap">{lead}</Txt>
        {ARTICLE55_ORDER.map((code, i) => {
          const item = byCode.get(code);
          return <Line key={code} no={i + 1} text={ARTICLE55_LABELS[code]} result={item?.result} source={showSources ? item?.source_reference : null} />;
        })}
        <Divider />
        <Txt v="field" c="tx2">
          Kiểm bổ sung — không thuộc Điều 55
        </Txt>
        {supplementaryLead ? <Txt v="cap">{supplementaryLead}</Txt> : null}
        <Line
          no={5}
          text="Không bị hạn chế quyền — không đang thế chấp, không thuộc quy hoạch thu hồi, không có quyết định hạn chế quyền"
          result={extra?.result}
          source={showSources ? (extra?.source_reference ?? "Chưa kiểm") : null}
        />
      </Stack>
    </Card>
  );
}
