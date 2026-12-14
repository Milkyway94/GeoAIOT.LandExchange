"use client";

import { useQuery } from "@tanstack/react-query";
import { LogOut } from "lucide-react";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { Badge, Button, listingStatusView } from "@/design";
import { formatArea, formatDate, formatDateTime, formatPriceShort, unitName } from "@/lib/format";
import { CitizenBlock } from "../shared/CitizenBlock";
import { useLogout } from "../session/useCitizenSession";

function ListingStatusBadge({ status }: { status: Parameters<typeof listingStatusView>[0] }) {
  const v = listingStatusView(status);
  return <Badge tone={v.tone}>{v.label}</Badge>;
}

export function SavedListingsSection() {
  const q = useQuery({ queryKey: ["me-saved-listings"], queryFn: () => unwrap(api.transaction.GET("/me/saved-listings")) });
  return (
    <section className="cd ac-sec" aria-labelledby="ac-saved">
      <h2 id="ac-saved" className="cc-h3">
        Tin đã lưu
      </h2>
      <CitizenBlock
        query={q}
        blockName="Tin đã lưu"
        forbiddenWhat="xem tin đã lưu"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{
          title: "Chưa lưu tin rao bán nào",
          reason: "Bấm Lưu tin trên trang chi tiết tin rao bán để theo dõi thay đổi giá.",
          action: <Link href="/tra-cuu" className="cc-link">Tra cứu tin rao bán</Link>,
        }}
      >
        {(d) => (
          <ul className="ac-list">
            {(d.data ?? []).map((s) => (
              <li key={s.id} className="ac-list__row">
                <Link href={`/tin/${encodeURIComponent(s.id)}`} className="cc-link">
                  {s.title}
                </Link>
                <span className="cc-muted">
                  {s.address_display ?? unitName(s.admin_unit)} · {formatArea(s.area_m2)} · {formatPriceShort(s.price_vnd)}
                </span>
                <ListingStatusBadge status={s.status} />
              </li>
            ))}
          </ul>
        )}
      </CitizenBlock>
    </section>
  );
}

const DELEGATION_STATUS: Readonly<Record<string, { label: string; tone: "ok" | "w" | "m" | "e" }>> = {
  pending_verification: { label: "Chờ cán bộ kiểm tra văn bản", tone: "w" },
  active: { label: "Đang hiệu lực", tone: "ok" },
  expired: { label: "Hết hiệu lực", tone: "m" },
  revoked: { label: "Đã thu hồi", tone: "e" },
};

const SCOPE_ACTION_LABEL: Readonly<Record<string, string>> = {
  submit_case: "nộp hồ sơ",
  upload_document: "tải giấy tờ",
  pay_fee: "nộp phí",
};

/** Uỷ quyền (GET /me/delegations): người được uỷ quyền và người đã uỷ quyền cho bạn; không hiện số định danh rõ. */
export function DelegationsSection() {
  const q = useQuery({ queryKey: ["me-delegations"], queryFn: () => unwrap(api.identity.GET("/me/delegations")) });
  return (
    <section className="cd ac-sec" aria-labelledby="ac-deleg">
      <h2 id="ac-deleg" className="cc-h3">
        Uỷ quyền
      </h2>
      <p className="cc-sub">
        Uỷ quyền thực hiện thủ tục cần văn bản uỷ quyền có công chứng hoặc chứng thực. Cán bộ chi nhánh kiểm tra văn bản trước
        khi uỷ quyền có hiệu lực trên sàn.
      </p>
      <CitizenBlock
        query={q}
        blockName="Uỷ quyền"
        forbiddenWhat="xem uỷ quyền"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{
          title: "Chưa có uỷ quyền nào",
          reason: "Bạn chưa uỷ quyền cho ai và chưa nhận uỷ quyền của ai. Cần văn bản uỷ quyền có công chứng hoặc chứng thực.",
        }}
      >
        {(d) => (
          <ul className="ac-list">
            {(d.data ?? []).map((r) => {
              const st = DELEGATION_STATUS[r.status] ?? { label: r.status, tone: "m" as const };
              return (
                <li key={r.id} className="ac-list__row">
                  <strong>
                    {r.direction === "granted" ? "Bạn uỷ quyền cho " : "Bạn được uỷ quyền bởi "}
                    {r.counterpart_name ?? "—"}
                    {r.relationship ? ` — ${r.relationship}` : ""}
                  </strong>
                  <span>
                    Được {r.scope_actions.map((a) => SCOPE_ACTION_LABEL[a] ?? a).join(", ")}
                    {r.scope_parcel_code ? ` với thửa ${r.scope_parcel_code}` : " với mọi thửa"}
                  </span>
                  <span className="cc-muted tn">
                    Hiệu lực {formatDate(r.valid_from)} – {formatDate(r.valid_to)}
                  </span>
                  <Badge tone={st.tone}>{st.label}</Badge>
                </li>
              );
            })}
          </ul>
        )}
      </CitizenBlock>
    </section>
  );
}

/** Phiên đăng nhập đang mở ở realm công dân (GET /me/sessions). IP đã che, không có token. */
function SessionsList() {
  const q = useQuery({ queryKey: ["me-sessions"], queryFn: () => unwrap(api.identity.GET("/me/sessions")) });
  return (
    <CitizenBlock
      query={q}
      blockName="Phiên đăng nhập"
      forbiddenWhat="xem phiên đăng nhập"
      isEmpty={(d) => d.data.length === 0}
      empty={{ title: "Không có phiên đăng nhập nào đang mở", reason: "Phiên đăng nhập bằng VNeID hiện ở đây khi bạn đăng nhập trên thiết bị." }}
    >
      {(d) => (
        <ul className="ac-list" aria-label="Phiên đăng nhập đang mở">
          {d.data.map((x) => (
            <li key={x.sid} className="ac-list__row">
              <strong>{x.device_label ?? "Thiết bị không xác định"}</strong>
              <span className="cc-muted tn">
                Bắt đầu {formatDateTime(x.started_at)}
                {x.last_seen_at ? ` · hoạt động gần nhất ${formatDateTime(x.last_seen_at)}` : ""}
                {x.client_ip_masked ? ` · IP ${x.client_ip_masked}` : ""}
              </span>
              {x.is_current ? <Badge tone="ok">Phiên này</Badge> : null}
            </li>
          ))}
        </ul>
      )}
    </CitizenBlock>
  );
}

export function SecuritySection() {
  const logout = useLogout();
  const [busy, setBusy] = useState(false);
  return (
    <section className="cd ac-sec" aria-labelledby="ac-sec">
      <h2 id="ac-sec" className="cc-h3">
        Bảo mật
      </h2>
      <p className="cc-sub">
        Bạn đăng nhập bằng tài khoản định danh điện tử VNeID; sàn không có mật khẩu riêng. Đổi mật khẩu hoặc khoá tài khoản
        thực hiện trên ứng dụng VNeID.
      </p>
      <h3 className="cc-h4">Phiên đăng nhập đang mở</h3>
      <SessionsList />
      <p className="cc-sub">Thấy phiên lạ: đăng xuất, rồi đổi mật khẩu hoặc khoá tài khoản trên ứng dụng VNeID.</p>
      <div className="cc-actions">
        <Button
          variant="secondary"
          icon={<LogOut size={15} aria-hidden="true" />}
          disabled={busy}
          onClick={() => {
            setBusy(true);
            void logout();
          }}
        >
          Đăng xuất
        </Button>
      </div>
    </section>
  );
}
