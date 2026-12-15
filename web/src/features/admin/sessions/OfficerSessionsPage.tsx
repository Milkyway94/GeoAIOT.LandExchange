"use client";

import { useQuery, useQueryClient } from "@tanstack/react-query";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components as Id } from "@/api/generated/identity-service";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable } from "@/design";
import { formatDateTime, formatInt } from "@/lib/format";
import { Flash, FormDialog, ReasonField, requireText } from "../common/FormDialog";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel, StatRow } from "../common/ui";
import { SettingRows } from "../settings/SettingRows";
import { useSettings } from "../settings/queries";
import { byGroup } from "../settings/settingsModel";

type Session = Id["schemas"]["OfficerSession"];
type Officer = Id["schemas"]["OfficerSelf"];
const REASON_MIN = 10;
const SESSIONS_KEY = ["admin", "sessions"] as const;

const FACTOR_LABEL: Readonly<Record<string, string>> = { totp: "Ứng dụng sinh mã", security_key: "Khoá bảo mật", sms: "Tin nhắn" };

type Dialog =
  | { kind: "revoke-own"; s: Session }
  | { kind: "revoke"; user: Officer; s: Session }
  | { kind: "revoke-all"; user: Officer }
  | { kind: "unlock"; user: Officer };

function sessionColumns(onRevoke: ((s: Session) => void) | null) {
  return [
    { key: "d", header: "Thiết bị", render: (s: Session) => s.device_label ?? "—" },
    { key: "ip", header: "Địa chỉ IP", render: (s: Session) => <span className="mono">{s.client_ip_masked ?? "—"}</span> },
    { key: "f", header: "Yếu tố thứ hai", render: (s: Session) => FACTOR_LABEL[s.second_factor_method ?? ""] ?? "—" },
    { key: "st", header: "Đăng nhập", render: (s: Session) => <span className="tn">{formatDateTime(s.started_at)}</span> },
    { key: "ls", header: "Hoạt động cuối", render: (s: Session) => <span className="tn">{formatDateTime(s.last_seen_at)}</span> },
    {
      key: "x",
      header: "Thao tác",
      render: (s: Session) => (
        <span className="a-actions">
          {s.is_current ? <Badge tone="ok">Phiên hiện tại</Badge> : null}
          {s.needs_review ? <Badge tone="w">Cần xem xét</Badge> : null}
          {onRevoke && !s.is_current ? (
            <Button variant="secondary" size="sm" className="btn--danger" onClick={() => onRevoke(s)}>Buộc đăng xuất</Button>
          ) : null}
        </span>
      ),
    },
  ];
}

function ReasonActionDialog({ d, onClose, onDone }: { d: Dialog; onClose: () => void; onDone: (m: string) => void }) {
  const qc = useQueryClient();
  const [reason, setReason] = useState("");
  const needsReason = d.kind !== "revoke-own";
  const title =
    d.kind === "revoke-own" ? "Đăng xuất phiên trên thiết bị khác"
    : d.kind === "revoke" ? `Buộc đăng xuất một phiên của ${d.user.full_name ?? ""}`
    : d.kind === "revoke-all" ? `Buộc đăng xuất mọi phiên của ${d.user.full_name ?? ""}`
    : `Mở khoá tài khoản ${d.user.full_name ?? ""}`;
  return (
    <FormDialog
      title={title}
      lead={
        <p>
          {d.kind === "unlock"
            ? "Tài khoản bị khoá tự động: phải xác minh với cán bộ trước khi mở khoá. Ghi rõ cách đã xác minh."
            : "Phiên bị thu hồi ở cả sàn và Keycloak; cán bộ phải đăng nhập lại kèm yếu tố thứ hai. Thao tác được ghi nhật ký kèm người thực hiện."}
        </p>
      }
      submitLabel={d.kind === "unlock" ? "Mở khoá" : "Buộc đăng xuất"}
      danger={d.kind !== "unlock"}
      onClose={onClose}
      validate={() => (needsReason ? requireText(reason, d.kind === "unlock" ? "Nội dung xác minh" : "Lý do", REASON_MIN) : null)}
      onSubmit={() => {
        if (d.kind === "revoke-own") return unwrap(api.identity.POST("/admin/me/sessions/{sid}/revoke", { params: { path: { sid: d.s.sid ?? "" } } }));
        const id = d.user.id ?? "";
        if (d.kind === "revoke") return unwrap(api.identity.POST("/admin/users/{id}/sessions/{sid}/revoke", { params: { path: { id, sid: d.s.sid ?? "" } }, body: { reason: reason.trim() } }));
        if (d.kind === "revoke-all") return unwrap(api.identity.POST("/admin/users/{id}/sessions/revoke-all", { params: { path: { id } }, body: { reason: reason.trim() } }));
        return unwrap(
          api.identity.POST("/admin/users/{id}/unlock", {
            params: { path: { id }, header: { "If-Match": String(d.user.version ?? "") } },
            body: { reason: reason.trim() },
          }),
        );
      }}
      onDone={() => {
        void qc.invalidateQueries({ queryKey: SESSIONS_KEY });
        void qc.invalidateQueries({ queryKey: ["admin", "users"] });
        onDone(d.kind === "unlock" ? `Đã mở khoá tài khoản ${d.user.full_name ?? ""}.` : "Đã thu hồi phiên đăng nhập.");
      }}
    >
      {needsReason ? <ReasonField label={d.kind === "unlock" ? "Nội dung xác minh" : "Lý do"} value={reason} onChange={setReason} /> : null}
    </FormDialog>
  );
}

function OtherAccounts({ onAction }: { onAction: (d: Dialog) => void }) {
  const can = useCan();
  const users = useQuery({ queryKey: ["admin", "users", "sessions-page"], queryFn: () => unwrap(api.identity.GET("/admin/users", { params: { query: { page: 1, page_size: 100 } } })) });
  const [pick, setPick] = useState("");
  const user = users.data?.data?.find((u) => u.id === pick);
  const sessions = useQuery({
    queryKey: [...SESSIONS_KEY, "user", pick],
    queryFn: () => unwrap(api.identity.GET("/admin/users/{id}/sessions", { params: { path: { id: pick } } })),
    enabled: Boolean(pick),
  });
  const canRevoke = can("session.revoke_any");
  return (
    <Panel title="Phiên của tài khoản cán bộ khác" id="os-others">
      <div className="a-filters">
        <select className="field__control" aria-label="Chọn tài khoản cán bộ" value={pick} onChange={(e) => setPick(e.target.value)}>
          <option value="">Chọn tài khoản cán bộ</option>
          {(users.data?.data ?? []).map((u) => (
            <option key={u.id} value={u.id}>
              {u.full_name} — {u.unit_name ?? ""}{u.account_status === "locked" ? " (đang bị khoá)" : ""}
            </option>
          ))}
        </select>
        {user && canRevoke ? <Button variant="secondary" size="sm" className="btn--danger" onClick={() => onAction({ kind: "revoke-all", user })}>Buộc đăng xuất mọi phiên</Button> : null}
        {user?.account_status === "locked" && can("user.manage") ? <Button variant="secondary" size="sm" onClick={() => onAction({ kind: "unlock", user })}>Mở khoá</Button> : null}
      </div>
      {pick ? (
        <QueryBlock query={sessions} blockName="Phiên của tài khoản" isEmpty={(d) => (d.data ?? []).length === 0} empty={{ title: "Tài khoản không có phiên nào đang hoạt động", reason: "Cán bộ chưa đăng nhập hoặc mọi phiên đã hết hạn." }}>
          {(d) => (
            <DataTable
              caption="Phiên của tài khoản"
              rows={d.data ?? []}
              rowKey={(s) => s.sid ?? ""}
              unitLabel="phiên"
              empty={{ title: "", reason: "" }}
              columns={sessionColumns(canRevoke && user ? (s) => onAction({ kind: "revoke", user, s }) : null)}
            />
          )}
        </QueryBlock>
      ) : (
        <p className="a-pad a-hint">Chọn một tài khoản để xem phiên đang hoạt động. Một tài khoản đăng nhập từ hai dải mạng thì hệ thống không tự đóng phiên; quản trị quyết định.</p>
      )}
      <p className="a-pad a-sub">Bảng phiên của toàn bộ tài khoản cán bộ chưa có nguồn dữ liệu (docs/07 mục 3, việc số 5).</p>
    </Panel>
  );
}

function Alerts() {
  const q = useQuery({
    queryKey: ["admin", "security-alerts", "login"],
    queryFn: () => unwrap(api.blockchain.GET("/admin/audit-logs/security-alerts", { params: { query: { reviewed: false, limit: 20 } } })),
  });
  return (
    <Panel title="Cảnh báo đăng nhập cần xử lý" id="os-alerts" aside={q.data ? <Badge tone={q.data.data.length ? "w" : "ok"}>{formatInt(q.data.data.length)} cảnh báo</Badge> : null}>
      <div className="a-pad">
        <QueryBlock query={q} blockName="Cảnh báo đăng nhập" forbiddenWhat="xem cảnh báo an toàn" isEmpty={(d) => d.data.length === 0} empty={{ title: "Không có cảnh báo đăng nhập nào cần xử lý", reason: "Việc không có cảnh báo cũng là thông tin: mọi lần đăng nhập gần đây đều bình thường." }}>
          {(d) => (
            <ul className="a-list">
              {d.data.map((a) => (
                <li key={a.id} className="a-alerts__row">
                  <p className="a-alert__title">{a.title}</p>
                  <p className="a-sub tn">{formatDateTime(a.occurred_at)}{a.detail ? ` · ${a.detail}` : ""}</p>
                </li>
              ))}
            </ul>
          )}
        </QueryBlock>
        <Link className="a-link" href="/admin/nhat-ky">Xử lý cảnh báo ở Nhật ký kiểm toán →</Link>
      </div>
    </Panel>
  );
}

function SecurityPolicy({ onDone }: { onDone: (m: string) => void }) {
  const q = useSettings();
  return (
    <Panel title="Chính sách phiên và dải IP được phép" id="os-policy">
      <QueryBlock query={q} blockName="Chính sách phiên" forbiddenWhat="xem chính sách phiên (chỉ quản trị hệ thống)">
        {(s) => <SettingRows settings={byGroup(s, "security")} onDone={onDone} emptyText="Chưa khai báo khoá cấu hình nhóm bảo mật." />}
      </QueryBlock>
      <p className="a-pad a-hint">Thời hạn tối đa một phiên, số phiên đồng thời, ngưỡng và thời gian khoá tài khoản chưa có khoá cấu hình. Cổng công dân không áp giới hạn dải IP và không có đăng nhập mật khẩu — công dân đăng nhập bằng VNeID.</p>
    </Panel>
  );
}

/** A-16 Phiên và thiết bị của cán bộ — theo OfficerSessions.dc.html. Phiên của mình và phiên người khác là hai mã quyền (PM-2). */
export function OfficerSessionsPage() {
  const can = useCan();
  const own = useQuery({ queryKey: [...SESSIONS_KEY, "me"], queryFn: () => unwrap(api.identity.GET("/admin/me/sessions")) });
  const users = useQuery({
    queryKey: ["admin", "users", "locked-count"],
    queryFn: () => unwrap(api.identity.GET("/admin/users", { params: { query: { page: 1, page_size: 100 } } })),
    enabled: can("user.list"),
  });
  const [dialog, setDialog] = useState<Dialog | null>(null);
  const [flash, setFlash] = useState<string | null>(null);
  const locked = users.data?.data ? users.data.data.filter((u) => u.account_status === "locked").length : null;
  return (
    <>
      <PageBar
        lead={<p className="a-sub">Phiên là phiên đăng nhập cổng quản trị của sàn, khoá theo phiên Keycloak; buộc đăng xuất thu hồi ở cả sàn và Keycloak.</p>}
        actions={can("session.revoke_any") ? <DisabledAction label="Buộc đăng xuất toàn hệ thống" reason="Chưa có endpoint đóng toàn bộ phiên (docs/07 mục 3, việc số 5)." /> : null}
      />
      <Flash text={flash} onClose={() => setFlash(null)} />
      <StatRow
        label="Số liệu phiên đăng nhập"
        items={[
          { label: "Phiên đang hoạt động", value: "—", note: "Chưa có nguồn số liệu toàn hệ thống" },
          { label: "Phiên của bạn", value: own.data ? formatInt(own.data.data?.length ?? 0) : "—" },
          { label: "Đăng nhập thất bại 24 giờ", value: "—", note: "Lấy từ sự kiện Keycloak, chưa có nguồn" },
          { label: "Tài khoản đang bị khoá", value: formatInt(locked), tone: locked ? "w" : undefined },
        ]}
      />
      <div className="a-cases">
        <div className="a-stack">
          {can("security.alert.read") ? <Alerts /> : null}
          <Panel title="Phiên của bạn" id="os-own">
            <QueryBlock query={own} blockName="Phiên của bạn" isEmpty={(d) => (d.data ?? []).length === 0} empty={{ title: "Không có phiên nào đang hoạt động", reason: "Phiên hiện tại chưa được ghi nhận." }}>
              {(d) => (
                <DataTable
                  caption="Phiên của bạn"
                  rows={d.data ?? []}
                  rowKey={(s) => s.sid ?? ""}
                  unitLabel="phiên"
                  empty={{ title: "", reason: "" }}
                  columns={sessionColumns(can("session.revoke_own") ? (s) => setDialog({ kind: "revoke-own", s }) : null)}
                />
              )}
            </QueryBlock>
          </Panel>
          {can("session.read_any") ? <OtherAccounts onAction={setDialog} /> : null}
        </div>
        <aside className="a-cases__side">
          {can("config.business_rule") ? <SecurityPolicy onDone={setFlash} /> : null}
          <Panel title="Rủi ro còn lại của đăng nhập cán bộ qua Keycloak" id="os-risk" aside={<Badge tone="w">P5-21</Badge>} mock={false}>
            <ul className="a-list a-pad a-hint">
              <li><strong>Điểm phụ thuộc chung.</strong> Keycloak ngừng thì không cán bộ nào đăng nhập mới được.</li>
              <li><strong>Thu hồi quyền không tự động.</strong> Khi cán bộ chuyển công tác hoặc nghỉ việc, việc thu hồi phụ thuộc quy trình hành chính, không theo dữ liệu nhân sự.</li>
              <li>Bắt buộc yếu tố thứ hai; mật khẩu không bao giờ là yếu tố duy nhất.</li>
            </ul>
            <p className="a-pad"><Link className="a-link" href="/admin/nguoi-dung">Mở màn Người dùng và phân quyền →</Link></p>
          </Panel>
        </aside>
      </div>
      {dialog ? (
        <ReasonActionDialog
          d={dialog}
          onClose={() => setDialog(null)}
          onDone={(m) => {
            setDialog(null);
            setFlash(m);
          }}
        />
      ) : null}
    </>
  );
}
