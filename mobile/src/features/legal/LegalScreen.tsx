import { useQuery } from "@tanstack/react-query";
import { useLocalSearchParams } from "expo-router";
import { useState } from "react";
import { Linking, StyleSheet, View } from "react-native";
import { api } from "@/api/client";
import { ApiError, unwrap } from "@/api/errors";
import { Button } from "@/design/components/Button";
import { MockNote } from "@/design/components/MockNote";
import { EmptyState, QueryBlock } from "@/design/components/States";
import { Card, Row, Stack } from "@/design/components/Surface";
import { Tabs } from "@/design/components/Tabs";
import { Txt } from "@/design/components/Txt";
import { useTheme } from "@/design/theme";
import { RADIUS } from "@/design/tokens";
import { Screen } from "@/layout/Screen";
import { formatDate } from "@/lib/format";
import { LEGAL_DOCS, parseArticle, readLegalKey, splitHeading, type LegalKey } from "./legalView";
import { operatorName } from "@/lib/locality";

function safePdf(url: string | null | undefined): string | null {
  return url && /^https?:\/\//.test(url) ? url : null;
}

function LegalDoc({ slug }: { slug: LegalKey }) {
  const { c } = useTheme();
  const q = useQuery({
    queryKey: ["news", "slug", slug],
    queryFn: () => unwrap(api.notification.GET("/news/{slug}", { params: { path: { slug } } })),
    retry: false,
  });
  const label = LEGAL_DOCS.find((d) => d.key === slug)?.label ?? "";
  if (q.error instanceof ApiError && q.error.kind === "not_found") {
    return <EmptyState title={`${label} chưa được công bố`} reason="Văn bản sẽ hiển thị tại đây sau khi cơ quan chủ quản ký ban hành." />;
  }
  return (
    <QueryBlock query={q} blockName={label}>
      {(d) => {
        const item = d.data;
        if (!item) return null;
        const pdf = safePdf(item.pdf_url);
        return (
          <Stack gap={16}>
            <Card tint="i" testID="legal-meta">
              <Stack gap={4}>
                <Txt v="field">
                  {item.title} — {item.effective_from ? `hiệu lực từ ${formatDate(item.effective_from)}` : "chưa công bố ngày hiệu lực"}
                </Txt>
                <Txt v="cap">Đơn vị vận hành: {operatorName()}</Txt>
                <MockNote />
              </Stack>
            </Card>
            {parseArticle(item.body).map((s) => {
              const h = s.heading ? splitHeading(s.heading) : null;
              return (
                <Stack key={s.id} gap={6}>
                  {h ? (
                    <Row gap={10}>
                      {h.no ? (
                        <View style={[styles.no, { backgroundColor: c.pril }]}>
                          <Txt v="cap" w={700} c="pri" tn>
                            {h.no}
                          </Txt>
                        </View>
                      ) : null}
                      <Txt v="sec">{h.text}</Txt>
                    </Row>
                  ) : null}
                  {s.paragraphs.map((p, i) => (
                    <Txt key={i} v="body" c="tx">
                      {p}
                    </Txt>
                  ))}
                </Stack>
              );
            })}
            <Txt v="cap" tn>
              Phiên bản {item.version_no ?? "—"} · công bố ngày {formatDate(item.published_at)}
            </Txt>
            {pdf ? <Button label="Tải bản PDF" variant="secondary" compact onPress={() => void Linking.openURL(pdf)} /> : <Txt v="cap">Bản PDF chưa được công bố.</Txt>}
          </Stack>
        );
      }}
    </QueryBlock>
  );
}

/** M-15 Điều khoản và chính sách (C-16): công khai, không cần đăng nhập. */
export function LegalScreen() {
  const params = useLocalSearchParams<{ van_ban?: string }>();
  const [key, setKey] = useState<LegalKey>(readLegalKey(params.van_ban));
  return (
    <Screen title="Điều khoản và chính sách" back tab="account" testID="screen-legal" header={<Tabs items={LEGAL_DOCS} active={key} onChange={setKey} />}>
      <LegalDoc slug={key} />
    </Screen>
  );
}

const styles = StyleSheet.create({
  no: { width: 24, height: 24, borderRadius: RADIUS.tiny, alignItems: "center", justifyContent: "center" },
});
