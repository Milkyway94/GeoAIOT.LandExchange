import { useQuery } from "@tanstack/react-query";
import { useRouter } from "expo-router";
import { BadgeCheck, ChevronRight, Landmark, MapPinned, ReceiptText, Scale, Search } from "lucide-react-native";
import { useState } from "react";
import { Pressable, StyleSheet, TextInput, View } from "react-native";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { Card, Divider, Row, Stack } from "@/design/components/Surface";
import { QueryBlock } from "@/design/components/States";
import { Txt } from "@/design/components/Txt";
import { MockNote } from "@/design/components/MockNote";
import { useTheme } from "@/design/theme";
import { FONT_FAMILY, RADIUS, SPACE, TOUCH_MIN } from "@/design/tokens";
import { ListingRow } from "@/features/shared/ListingRow";
import { SectionHead } from "@/features/shared/SectionHead";
import { ROUTES } from "@/layout/routes";
import { Screen } from "@/layout/Screen";
import { formatInt, formatPercent } from "@/lib/format";
import { contactLine, operatorName, platformName } from "@/lib/locality";

const NEW_LISTINGS = 3;

/** Ba chỉ số tổng hợp (M-Main). "giao dịch" chưa có nguồn; tỷ lệ số hoá chờ D-07 — hiển thị dấu gạch, không số 0. */
function Stats() {
  const { c } = useTheme();
  const q = useQuery({ queryKey: ["digitization-coverage"], queryFn: () => unwrap(api.reporting.GET("/digitization-coverage")) });
  return (
    <QueryBlock query={q} blockName="Số liệu tổng hợp">
      {({ data }) => {
        const t = data.totals;
        const stats = [
          { label: "phường, xã", value: formatInt(t.admin_unit_count) },
          // CẦN CHỐT: docs/07 mục 2 (bảng endpoint còn thiếu, mục 2) — chỉ số "giao dịch trên sàn" chưa có nguồn.
          { label: "giao dịch", value: "—" },
          // CẦN CHỐT: D-07, CC-39 — mẫu số tỷ lệ số hoá; hợp đồng trả null tới khi chốt.
          { label: "đã số hoá", value: formatPercent(t.digitized_rate_pct) },
        ];
        return (
          <Stack gap={6}>
            <View style={[styles.stats, { borderColor: c.bd, backgroundColor: c.sf }]}>
              {stats.map((s, i) => (
                <View key={s.label} style={[styles.stat, i > 0 ? { borderLeftWidth: 1, borderLeftColor: c.bd2 } : null]}>
                  <Txt v="title" tn accessibilityLabel={s.value === "—" ? `${s.label}: chưa có số liệu` : undefined}>
                    {s.value}
                  </Txt>
                  <Txt v="cap">{s.label}</Txt>
                </View>
              ))}
            </View>
            <Row gap={8} style={{ flexWrap: "wrap" }}>
              <Txt v="cap">Dấu gạch là chỉ số chưa có số liệu, không phải số 0.</Txt>
              <MockNote />
            </Row>
          </Stack>
        );
      }}
    </QueryBlock>
  );
}

function QuickAction({ icon, title, sub, onPress }: { icon: React.ReactNode; title: string; sub: string; onPress: () => void }) {
  const { c } = useTheme();
  return (
    <Pressable accessibilityRole="button" accessibilityLabel={`${title}. ${sub}`} onPress={onPress} style={({ pressed }) => [styles.action, { backgroundColor: pressed ? c.pril : "transparent" }]}>
      {icon}
      <View style={{ flex: 1 }}>
        <Txt v="field">{title}</Txt>
        <Txt v="cap" tn>
          {sub}
        </Txt>
      </View>
      <ChevronRight size={18} color={c.tx3} />
    </Pressable>
  );
}

export function HomeScreen() {
  const { c } = useTheme();
  const router = useRouter();
  const [q, setQ] = useState("");
  const listings = useQuery({
    queryKey: ["listings", "home"],
    queryFn: () => unwrap(api.transaction.GET("/listings", { params: { query: { sort: "-published_at", status: ["published"], page_size: NEW_LISTINGS } } })),
  });
  const total = listings.data?.meta?.total_items;
  const contact = contactLine();
  const search = () => router.push(q.trim() ? `${ROUTES.search}?q=${encodeURIComponent(q.trim())}` : ROUTES.search);

  return (
    <Screen title={platformName()} subtitle="Sở Nông nghiệp và Môi trường" tab="home" testID="screen-home">
      <Stack gap={12}>
        <Txt v="hero" accessibilityRole="header">
          Giao dịch đất đai minh bạch, đúng pháp luật
        </Txt>
        <Txt v="body">Nền tảng chính thức của thành phố. Mọi thửa đất đều được đối chiếu hồ sơ gốc trước khi đăng.</Txt>
        <View style={[styles.search, { borderColor: c.bd, backgroundColor: c.sf }]}>
          <Search size={18} color={c.tx3} />
          <TextInput
            accessibilityLabel="Tìm theo địa chỉ, phường, xã hoặc số thửa"
            placeholder="Địa chỉ, phường/xã, số thửa..."
            placeholderTextColor={c.tx3}
            value={q}
            onChangeText={setQ}
            onSubmitEditing={search}
            returnKeyType="search"
            style={[styles.input, { color: c.tx }]}
            testID="home-search"
          />
        </View>
      </Stack>

      <Stats />

      <Stack gap={8}>
        <Txt v="sec" accessibilityRole="header">
          Bạn muốn làm gì?
        </Txt>
        <Card pad={0}>
          <QuickAction icon={<Landmark size={20} color={c.pri} />} title="Thửa đất của tôi" sub="Xem GCN đứng tên bạn" onPress={() => router.push(ROUTES.myParcels)} />
          <Divider inset={48} />
          <QuickAction
            icon={<MapPinned size={20} color={c.pri} />}
            title="Tìm đất"
            sub={total !== undefined ? `${formatInt(total)} thửa đang rao` : "Tin rao bán đã xác thực"}
            onPress={() => router.push(ROUTES.search)}
          />
          <Divider inset={48} />
          <QuickAction icon={<ReceiptText size={20} color={c.pri} />} title="Tra giá đất" sub="Bảng giá nhà nước" onPress={() => router.push(ROUTES.landPrice)} />
          <Divider inset={48} />
          <QuickAction icon={<Scale size={20} color={c.pri} />} title="Hướng dẫn" sub="Thủ tục, hồ sơ, phí" onPress={() => router.push(ROUTES.guide)} />
        </Card>
      </Stack>

      <Stack gap={8}>
        <SectionHead title="Tin mới đăng" mock link={{ label: "Xem tất cả", onPress: () => router.push(ROUTES.search) }} />
        <QueryBlock
          query={listings}
          blockName="Tin mới đăng"
          isEmpty={(d) => (d.data ?? []).length === 0}
          empty={{ title: "Chưa có tin rao bán nào", reason: "Tin chỉ được đăng sau khi cán bộ xác thực đủ bốn khoản Điều 55." }}
        >
          {(d) => (
            <Card pad={0}>
              {(d.data ?? []).map((l, i) => (
                <View key={l.id}>
                  {i > 0 ? <Divider /> : null}
                  <ListingRow item={l} compact from="tra-cuu" />
                </View>
              ))}
            </Card>
          )}
        </QueryBlock>
      </Stack>

      <Stack gap={10}>
        <Txt v="sec" accessibilityRole="header">
          Vì sao giao dịch qua sàn
        </Txt>
        {[
          "Thửa đất được kiểm tra trước theo 4 khoản Điều 55 Luật Kinh doanh bất động sản 2023.",
          "Giá công khai, đối chiếu bảng giá đất của thành phố để chống tình trạng hai giá.",
          "Mốc xử lý ghi lên sổ cái điện tử do nhiều cơ quan cùng vận hành và xác nhận, không cơ quan nào sửa hay xoá được về sau.",
        ].map((t) => (
          <Row key={t} gap={10} style={{ alignItems: "flex-start" }}>
            <BadgeCheck size={18} color={c.ok} />
            <Txt v="body" style={{ flex: 1 }}>
              {t}
            </Txt>
          </Row>
        ))}
      </Stack>

      <View style={[styles.footer, { borderTopColor: c.bd }]}>
        <Txt v="field">{operatorName()}</Txt>
        {contact ? <Txt v="cap">{contact}</Txt> : null}
        <Row gap={20} style={{ flexWrap: "wrap", marginTop: SPACE.s8 }}>
          {[
            { label: "Điều khoản", href: ROUTES.legal },
            { label: "Bảo mật", href: `${ROUTES.legal}?van_ban=chinh-sach-bao-mat` },
            { label: "Phản ánh", href: ROUTES.complaints },
            { label: "Hướng dẫn", href: ROUTES.guide },
          ].map((l) => (
            <Pressable key={l.label} accessibilityRole="link" onPress={() => router.push(l.href)} hitSlop={12} style={{ minHeight: 32, justifyContent: "center" }}>
              <Txt v="body" w={600} c="pri">
                {l.label}
              </Txt>
            </Pressable>
          ))}
        </Row>
      </View>
    </Screen>
  );
}

const styles = StyleSheet.create({
  search: { flexDirection: "row", alignItems: "center", gap: SPACE.s8, borderWidth: 1, borderRadius: RADIUS.card, paddingHorizontal: 14, minHeight: TOUCH_MIN + 6 },
  input: { flex: 1, fontSize: 16, fontFamily: FONT_FAMILY[400], paddingVertical: 12 },
  stats: { flexDirection: "row", borderWidth: 1, borderRadius: RADIUS.card, paddingVertical: SPACE.s12 },
  stat: { flex: 1, paddingHorizontal: SPACE.s12, gap: 2 },
  action: { flexDirection: "row", alignItems: "center", gap: SPACE.s12, paddingHorizontal: SPACE.s16, minHeight: 60 },
  footer: { borderTopWidth: 1, paddingTop: SPACE.s16, gap: 4 },
});
