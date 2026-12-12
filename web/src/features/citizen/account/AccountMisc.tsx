"use client";

import { useQuery } from "@tanstack/react-query";
import { LogOut } from "lucide-react";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { Badge, Button, listingStatusView } from "@/design";
import { formatArea, formatPriceShort, unitName } from "@/lib/format";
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

function text(v: unknown): string {
  return typeof v === "string" && v !== "" ? v : "—";
}

/** Uỷ quyền. GET /me/delegations trả đối tượng chưa có lược đồ: chỉ đọc các trường dạng chuỗi nếu có. */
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
            {(d.data ?? []).map((raw, i) => {
              const r = raw as Record<string, unknown>;
              return (
                <li key={text(r.id) + i} className="ac-list__row">
                  <strong>{text(r.counterpart_name)}</strong>
                  <span>{text(r.scope_text)}</span>
                  <span className="cc-muted">Hiệu lực đến {text(r.valid_to)}</span>
                  {r.status === "active" ? <Badge tone="ok">Đang hiệu lực</Badge> : <Badge tone="m">{text(r.status)}</Badge>}
                </li>
              );
            })}
          </ul>
        )}
      </CitizenBlock>
    </section>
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
      <p className="cc-sub">Danh sách các phiên đăng nhập đang mở sẽ hiển thị ở đây khi hệ thống cung cấp.</p>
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
