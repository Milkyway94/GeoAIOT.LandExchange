import { useQuery } from "@tanstack/react-query";
import { useRouter } from "expo-router";
import { useState } from "react";
import { Linking, View } from "react-native";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { Button, TextLink } from "@/design/components/Button";
import { Chip } from "@/design/components/Chip";
import { MockNote } from "@/design/components/MockNote";
import { EmptyState, QueryBlock } from "@/design/components/States";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { Tabs } from "@/design/components/Tabs";
import { Txt } from "@/design/components/Txt";
import type { CaseType } from "@/design/status";
import { documentTypesFor } from "@/features/submit/documents";
import { SUBMIT_CASE_TYPE_LABEL_ALL } from "@/features/submit/caseTypes";
import { ROUTES } from "@/layout/routes";
import { Screen } from "@/layout/Screen";
import { formatDate } from "@/lib/format";

type GuideTab = "thu-tuc" | "huong-dan" | "hoi-dap" | "diem-tiep-nhan";
const TABS: readonly { key: GuideTab; label: string }[] = [
  { key: "thu-tuc", label: "Thủ tục hành chính" },
  { key: "huong-dan", label: "Hướng dẫn sử dụng sàn" },
  { key: "hoi-dap", label: "Câu hỏi thường gặp" },
  { key: "diem-tiep-nhan", label: "Điểm tiếp nhận hồ sơ" },
];
const CASE_TYPES: readonly CaseType[] = ["transfer", "mortgage", "gift", "lease", "inheritance"];

const LEGAL_BASES: readonly { title: string; note: string }[] = [
  { title: "Luật Đất đai 2024 (số 31/2024/QH15)", note: "Quyền và nghĩa vụ người sử dụng đất, thủ tục đăng ký" },
  { title: "Luật Kinh doanh bất động sản 2023", note: "Điều 55 — điều kiện đưa bất động sản vào kinh doanh" },
  { title: "Nghị định 151/2025/NĐ-CP", note: "Phân định thẩm quyền đất đai giữa chính quyền hai cấp" },
  { title: "Nghị quyết 1668/NQ-UBTVQH15", note: "Sắp xếp đơn vị hành chính, hiệu lực 01/7/2025" },
  { title: "Nghị định 13/2023/NĐ-CP", note: "Bảo vệ dữ liệu cá nhân" },
];

/** Thủ tục theo hình thức: bước và thời hạn (GET /case-procedures), thành phần hồ sơ (GET /document-types). */
function Procedures() {
  const router = useRouter();
  const [t, setT] = useState<CaseType>("transfer");
  const proc = useQuery({ queryKey: ["case-procedures", t], queryFn: () => unwrap(api.transaction.GET("/case-procedures", { params: { query: { case_type: t } } })) });
  const docs = useQuery({ queryKey: ["document-types", t], queryFn: () => unwrap(api.document.GET("/document-types", { params: { query: { case_type: t } } })) });
  return (
    <Stack gap={12}>
      <Txt v="body">Thành phần hồ sơ, thời hạn giải quyết của từng thủ tục đất đai, công khai theo quy định.</Txt>
      <Row gap={0} style={{ flexWrap: "wrap" }}>
        {CASE_TYPES.map((x) => (
          <Chip key={x} label={SUBMIT_CASE_TYPE_LABEL_ALL[x]} on={t === x} onPress={() => setT(x)} testID={`proc-${x}`} />
        ))}
      </Row>
      <QueryBlock query={proc} blockName="Các bước xử lý">
        {(d) => (
          <Card>
            <Stack gap={8}>
              <Row gap={8}>
                <Txt v="sec">Các bước và thời hạn</Txt>
                <MockNote />
              </Row>
              {(d.data?.steps ?? [])
                .filter((s) => s.applies)
                .map((s, i) => (
                  <View key={s.step_no}>
                    {i > 0 ? <Divider /> : null}
                    <Row gap={10} style={{ alignItems: "flex-start", paddingVertical: 6 }}>
                      <Txt v="body" w={700} c="pri" tn>
                        {i + 1}
                      </Txt>
                      <Stack gap={2} style={{ flex: 1 }}>
                        <Txt v="body" w={600} c="tx">
                          {s.step_label}
                        </Txt>
                        {s.handled_by ? <Txt v="cap">{s.handled_by}</Txt> : null}
                      </Stack>
                      <Txt v="cap" tn>
                        {typeof s.sla_working_days === "number" ? `${s.sla_working_days} ngày làm việc` : "Không quy định"}
                      </Txt>
                    </Row>
                  </View>
                ))}
            </Stack>
          </Card>
        )}
      </QueryBlock>
      <QueryBlock query={docs} blockName="Thành phần hồ sơ">
        {(d) => (
          <Card>
            <Stack gap={6}>
              <Txt v="sec">Thành phần hồ sơ</Txt>
              {documentTypesFor(t, d.data ?? []).map((x) => (
                <Txt key={x.code} v="body" c="tx">
                  • {x.name}
                  {x.is_required ? "" : " (nếu có)"}
                </Txt>
              ))}
              <Txt v="body" c="tx">
                • Giấy tờ nhân thân các bên — hệ thống tự lấy từ VNeID, công dân không phải nộp
              </Txt>
              <Button label="Nộp hồ sơ trực tuyến" compact onPress={() => router.push(ROUTES.myParcels)} />
            </Stack>
          </Card>
        )}
      </QueryBlock>
      <Txt v="cap">Mức phí, lệ phí theo nghị quyết của HĐND thành phố; số tạm tính hiển thị khi bạn lập hồ sơ.</Txt>
    </Stack>
  );
}

/** Hướng dẫn sử dụng sàn: tin chuyên mục "guide" (GET /news?category=guide). */
function PlatformGuides() {
  const q = useQuery({ queryKey: ["news", "guide"], queryFn: () => unwrap(api.notification.GET("/news", { params: { query: { category: ["guide"], page_size: 20 } } })) });
  return (
    <QueryBlock
      query={q}
      blockName="Hướng dẫn sử dụng sàn"
      isEmpty={(d) => (d.data ?? []).length === 0}
      empty={{ title: "Chưa có hướng dẫn nào được công bố", reason: "Hướng dẫn do Sở biên soạn sẽ hiển thị tại đây." }}
    >
      {(d) => (
        <Card>
          <Stack gap={8}>
            <MockNote />
            {(d.data ?? []).map((n, i) => (
              <View key={n.id ?? n.slug}>
                {i > 0 ? <Divider /> : null}
                <Stack gap={4} style={{ paddingVertical: 6 }}>
                  <Txt v="field">{n.title}</Txt>
                  {n.summary ? <Txt v="body">{n.summary}</Txt> : null}
                  {n.body ? <Txt v="body" c="tx">{n.body.replace(/^#+\s*/gm, "")}</Txt> : null}
                  <Txt v="cap" tn>
                    Cập nhật {formatDate(n.published_at)}
                  </Txt>
                </Stack>
              </View>
            ))}
          </Stack>
        </Card>
      )}
    </QueryBlock>
  );
}

/** M-12 Hướng dẫn và thủ tục (C-13). */
export function GuideScreen() {
  const router = useRouter();
  const [tab, setTab] = useState<GuideTab>("thu-tuc");
  return (
    <Screen title="Hướng dẫn và thủ tục" back tab="account" testID="screen-guide" header={<Tabs items={TABS} active={tab} onChange={setTab} />}>
      {tab === "thu-tuc" ? <Procedures /> : null}
      {tab === "huong-dan" ? <PlatformGuides /> : null}
      {/* CẦN CHỐT: docs/07 mục 2 (bảng endpoint còn thiếu) — câu hỏi thường gặp và điểm tiếp nhận chưa có endpoint. */}
      {tab === "hoi-dap" ? <EmptyState title="Chưa có câu hỏi thường gặp" reason="Bộ câu hỏi và trả lời do Sở biên soạn sẽ hiển thị tại đây sau khi được duyệt." /> : null}
      {tab === "diem-tiep-nhan" ? (
        <EmptyState title="Danh sách điểm tiếp nhận chưa có nguồn dữ liệu" reason="Hồ sơ nộp trực tiếp tại Trung tâm Phục vụ hành chính công phường, xã nơi có đất." />
      ) : null}

      <Card>
        <Stack gap={6}>
          <Txt v="sec">Nộp hồ sơ ở đâu</Txt>
          <Txt v="body" c="tx">
            Từ 01/7/2025 thủ tục đất đai nộp tại cấp xã, không còn cấp huyện.
          </Txt>
          <Txt v="body">Trực tuyến trên sàn — mọi lúc, xác thực bằng VNeID mức 2.</Txt>
          <Txt v="body">Trung tâm Phục vụ hành chính công tại phường, xã nơi có đất.</Txt>
        </Stack>
      </Card>

      <Card>
        <Stack gap={8}>
          <Txt v="sec">Căn cứ pháp lý</Txt>
          {LEGAL_BASES.map((b) => (
            <Stack key={b.title} gap={2}>
              <Txt v="body" w={600} c="tx">
                {b.title}
              </Txt>
              <Txt v="cap">{b.note}</Txt>
            </Stack>
          ))}
        </Stack>
      </Card>

      <Card>
        <Stack gap={8}>
          <Txt v="sec">Cần hỗ trợ trực tiếp</Txt>
          <TextLink label="Tổng đài 1022 nhánh 4" onPress={() => void Linking.openURL("tel:1022")} />
          <Txt v="cap">Giờ làm việc 7:30 – 17:00 các ngày trong tuần</Txt>
          <Button label="Gửi câu hỏi cho cơ quan" variant="secondary" compact onPress={() => router.push(ROUTES.complaints)} />
        </Stack>
      </Card>
    </Screen>
  );
}
