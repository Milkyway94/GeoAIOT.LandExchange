// Mô hình màn A-15 Biểu mẫu và mẫu thông báo (FormTemplates.dc.html), task T4.7. Hai nhóm mẫu gọi hai nhóm đường dẫn
// (docs/07 A-15, QT-TP9; đề xuất T4.C1, CẦN CHỐT: CC-152): mẫu thông báo /admin/templates/** (notification-service),
// biểu mẫu hành chính /admin/document-templates/** (document-service). Bảng gộp hai danh sách và ghi cột loại.
import type { components as Dc } from "@/api/generated/document-service";
import type { components as Nt } from "@/api/generated/notification-service";
import type { BadgeTone } from "@/design";

type DocTemplate = Dc["schemas"]["DocumentTemplate"];
type NotifyTemplate = Nt["schemas"]["ContentTemplate"];
export type TemplateGroup = "form" | "notify";
export type TemplateStatus = "draft" | "published" | "withdrawn";

export interface VersionLite {
  id: string;
  versionNo: number;
  version: number | null;
  title: string | null;
  body: string;
  placeholders: string[];
  sampleData: Record<string, unknown> | null;
  status: TemplateStatus;
  draftedById: string | null;
  draftedBy: string | null;
  draftedAt: string | null;
  publishedAt: string | null;
  effectiveFrom: string | null;
  withdrawnAt: string | null;
  changeNote: string | null;
}

export interface TemplateRow {
  group: TemplateGroup;
  code: string;
  name: string;
  kindLabel: string;
  status: TemplateStatus;
  publishedVersionNo: number | null;
  publishedAt: string | null;
  openDraftId: string | null;
  lastEditor: string | null;
  versions: VersionLite[];
}

export const TEMPLATE_STATUS_VIEW: Readonly<Record<TemplateStatus, { label: string; tone: BadgeTone }>> = {
  draft: { label: "Bản nháp", tone: "m" },
  published: { label: "Đang áp dụng", tone: "ok" },
  withdrawn: { label: "Đã ngừng áp dụng", tone: "w" },
};

export const CHANNEL_LABEL: Readonly<Record<string, string>> = {
  in_app: "Trong ứng dụng",
  sms: "Tin nhắn",
  email: "Thư điện tử",
  zalo: "Zalo",
};

function latestEditor(versions: readonly VersionLite[]): string | null {
  const sorted = [...versions].sort((a, b) => b.versionNo - a.versionNo);
  return sorted[0]?.draftedBy ?? null;
}

export function fromDocTemplate(t: DocTemplate): TemplateRow {
  const versions: VersionLite[] = (t.versions ?? []).map((v) => ({
    id: v.id,
    versionNo: v.version_no,
    version: v.version ?? null,
    title: null,
    body: v.body,
    placeholders: v.placeholders ?? [],
    sampleData: (v.sample_data as Record<string, unknown> | undefined) ?? null,
    status: v.status,
    draftedById: v.drafted_by?.id ?? null,
    draftedBy: v.drafted_by?.full_name ?? null,
    draftedAt: v.drafted_at ?? null,
    publishedAt: v.published_at ?? null,
    effectiveFrom: v.effective_from ?? null,
    withdrawnAt: v.withdrawn_at ?? null,
    changeNote: v.change_note ?? null,
  }));
  return {
    group: "form",
    code: t.code,
    name: t.name,
    kindLabel: "Biểu mẫu hành chính",
    status: t.status,
    publishedVersionNo: t.published_version_no ?? null,
    publishedAt: t.published_at ?? null,
    openDraftId: t.open_draft_id ?? null,
    lastEditor: latestEditor(versions),
    versions,
  };
}

export function fromNotifyTemplate(t: NotifyTemplate): TemplateRow {
  const versions: VersionLite[] = (t.versions ?? []).map((v) => ({
    id: v.id ?? "",
    versionNo: v.version_no ?? 0,
    version: v.version ?? null,
    title: v.title ?? null,
    body: v.body ?? "",
    placeholders: v.placeholders ?? [],
    sampleData: (v.sample_data as Record<string, unknown> | undefined) ?? null,
    status: v.status ?? "draft",
    draftedById: v.drafted_by?.id ?? null,
    draftedBy: v.drafted_by?.full_name ?? null,
    draftedAt: v.drafted_at ?? null,
    publishedAt: v.published_at ?? null,
    effectiveFrom: v.effective_from ?? null,
    withdrawnAt: v.withdrawn_at ?? null,
    changeNote: v.change_note ?? null,
  }));
  return {
    group: "notify",
    code: t.code ?? "",
    name: t.name ?? t.code ?? "",
    kindLabel: (t.channels ?? []).map((c) => CHANNEL_LABEL[c] ?? c).join(" · ") || "Mẫu thông báo",
    status: t.status ?? "draft",
    publishedVersionNo: t.published_version_no ?? null,
    publishedAt: t.published_at ?? null,
    openDraftId: t.open_draft_id ?? null,
    lastEditor: latestEditor(versions) ?? t.drafted_by?.full_name ?? null,
    versions,
  };
}

/** Phiên bản đang áp dụng, hoặc bản nháp đang mở khi chưa có bản phát hành. */
export function currentVersion(t: TemplateRow): VersionLite | undefined {
  return t.versions.find((v) => v.versionNo === t.publishedVersionNo && v.status === "published") ?? t.versions.find((v) => v.id === t.openDraftId);
}

export function openDraft(t: TemplateRow): VersionLite | undefined {
  return t.openDraftId ? t.versions.find((v) => v.id === t.openDraftId) : undefined;
}

/** Biến thay thế {{ten_bien}} trong nội dung. */
export function placeholdersIn(text: string): string[] {
  return [...new Set([...text.matchAll(/\{\{\s*(\w+)\s*\}\}/g)].map((m) => m[1] as string))];
}

/** Đếm số mẫu thông báo theo kênh gửi. */
export function channelCounts(rows: readonly NotifyTemplate[]): { channel: string; count: number }[] {
  const out = new Map<string, number>();
  for (const r of rows) for (const c of r.channels ?? []) out.set(c, (out.get(c) ?? 0) + 1);
  return [...out.entries()].map(([channel, count]) => ({ channel, count }));
}
