"use client";

import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, DataTable, EmptyState, Pagination, Tabs, type Column } from "@/design";
import { OFFICER_ROLE_LABEL, type OfficerRole } from "@/layout/routes";
import { formatDateTime, formatInt } from "@/lib/format";
import { parseRoles, parseUsers, type RoleRow, type UserRow } from "../common/untyped";
import { useCan } from "../common/useCan";
import { DisabledAction, PageBar, Panel, StatRow } from "../common/ui";

const PAGE_SIZE = 20;
type UserTab = "officers" | "citizens" | "roles";

const ACCOUNT_STATUS: Readonly<Record<string, { label: string; tone: "ok" | "e" | "w" | "m" }>> = {
  active: { label: "Hoạt động", tone: "ok" },
  locked: { label: "Đã khoá", tone: "e" },
  disabled: { label: "Ngừng sử dụng", tone: "m" },
  pending: { label: "Chờ kích hoạt", tone: "w" },
};

/** Hàng của ma trận vai trò — quyền (UserManagement.dc.html), mã quyền theo db/identity V001. */
export const MATRIX_ROWS: readonly { label: string; codes: readonly string[] }[] = [
  { label: "Xem hồ sơ giao dịch", codes: ["case.read"] },
  { label: "Duyệt / từ chối hồ sơ", codes: ["case.approve", "case.reject"] },
  { label: "Chỉnh sửa dữ liệu thửa đất", codes: ["parcel.legal.update"] },
  { label: "Xuất báo cáo thống kê", codes: ["export.small"] },
  { label: "Quản lý người dùng & phân quyền", codes: ["user.manage"] },
  { label: "Xem nhật ký kiểm toán", codes: ["audit.read"] },
];

export function matrixCell(role: RoleRow, codes: readonly string[]): "all" | "some" | "none" {
  const n = codes.filter((c) => role.permissions.includes(c)).length;
  if (n === codes.length) return "all";
  return n > 0 ? "some" : "none";
}

const SCOPE_TEXT: Readonly<Record<string, string>> = {
  city: "Toàn thành phố",
  branch: "Theo chi nhánh khu vực được giao",
  admin_unit: "Theo phường, xã được giao",
  self: "Chỉ dữ liệu của chính mình",
};

function roleName(code: string): string {
  return OFFICER_ROLE_LABEL[code as OfficerRole] ?? code;
}

const USER_COLUMNS: Column<UserRow>[] = [
  {
    key: "user",
    header: "Người dùng",
    render: (u) => (
      <span className="a-cell2">
        <span>{u.fullName}</span>
        <span className="a-cell2__sub">{u.username ?? "—"}</span>
      </span>
    ),
  },
  { key: "roles", header: "Vai trò", render: (u) => (u.roles.length ? u.roles.map(roleName).join(", ") : "—") },
  { key: "unit", header: "Đơn vị", render: (u) => u.unitName ?? "—" },
  {
    key: "status",
    header: "Trạng thái",
    render: (u) => {
      const v = u.accountStatus ? ACCOUNT_STATUS[u.accountStatus] : undefined;
      return v ? <Badge tone={v.tone}>{v.label}</Badge> : "—";
    },
  },
  { key: "last", header: "Đăng nhập cuối", render: (u) => <span className="tn">{formatDateTime(u.lastLoginAt)}</span> },
];

function UsersTable({ kind }: { kind: "officer" | "citizen" }) {
  const [page, setPage] = useState(1);
  const q = useQuery({
    queryKey: ["admin", "users", page],
    queryFn: () => unwrap(api.identity.GET("/admin/users", { params: { query: { page, page_size: PAGE_SIZE } } })),
    placeholderData: keepPreviousData,
  });
  // CẦN CHỐT: T2.9-USER-SCHEMA — GET /admin/users chưa có tham số lọc theo loại tài khoản; lọc ở đây chỉ trên trang đã tải.
  const rows = q.data ? parseUsers(q.data.data).filter((u) => u.kind === kind) : undefined;
  return (
    <>
      <DataTable
        caption={kind === "officer" ? "Cán bộ nội bộ" : "Công dân"}
        columns={USER_COLUMNS}
        rows={rows}
        rowKey={(u) => u.id}
        isLoading={q.isPending}
        error={q.isError ? errorMessage(q.error) : null}
        onRetry={() => void q.refetch()}
        unitLabel="tài khoản"
        dense
        empty={
          kind === "officer"
            ? { title: "Chưa có tài khoản cán bộ", reason: "Tài khoản cán bộ được tạo trong realm cán bộ và đồng bộ về đây." }
            : { title: "Không có tài khoản công dân trên trang này", reason: "Công dân đăng nhập bằng VNeID; sàn không tạo tài khoản mật khẩu cho công dân." }
        }
      />
      <Pagination page={page} totalPages={q.data?.meta?.total_pages ?? 1} onChange={setPage} />
    </>
  );
}

function RolesMatrix({ roles }: { roles: readonly RoleRow[] }) {
  return (
    <div className="table-wrap" tabIndex={0} role="region" aria-label="Ma trận vai trò và quyền hạn">
      <table className="table table--dense a-matrix">
        <caption className="sr-only">Ma trận vai trò và quyền hạn</caption>
        <thead>
          <tr>
            <th scope="col">Quyền hạn</th>
            {roles.map((r) => (
              <th key={r.code} scope="col">
                {r.name}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {MATRIX_ROWS.map((row) => (
            <tr key={row.label}>
              <th scope="row">{row.label}</th>
              {roles.map((r) => {
                const c = matrixCell(r, row.codes);
                return (
                  <td key={r.code}>
                    {c === "all" ? <Badge tone="ok">Có</Badge> : c === "some" ? <Badge tone="w">Một phần</Badge> : <span className="a-sub">Không</span>}
                  </td>
                );
              })}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

function RolesTab() {
  const q = useQuery({ queryKey: ["admin", "roles"], queryFn: () => unwrap(api.identity.GET("/admin/roles", { params: { query: { page_size: 50 } } })) });
  return (
    <QueryBlock
      query={q}
      blockName="Vai trò và phân quyền"
      forbiddenWhat="xem vai trò và phân quyền"
      isEmpty={(d) => parseRoles(d.data).length === 0}
      empty={{ title: "Chưa có vai trò nào", reason: "Danh mục vai trò lấy từ dịch vụ định danh." }}
    >
      {(d) => {
        const roles = parseRoles(d.data);
        return (
          <div className="a-stack a-pad">
            <p className="a-hint">Quyền theo hành động. Phạm vi dữ liệu mỗi vai trò được cấu hình riêng bên dưới.</p>
            <RolesMatrix roles={roles} />
            <h3 className="a55__title">Phạm vi dữ liệu theo đơn vị hành chính</h3>
            <p className="a-hint">Giới hạn cán bộ chỉ truy cập được thửa đất và hồ sơ thuộc địa bàn mình phụ trách. Bắt buộc với dữ liệu cá nhân.</p>
            <ul className="a-list">
              {roles.map((r) => (
                <li key={r.code} className="a-sources__row">
                  <span>
                    <span className="a-sources__name">{r.name}</span>
                    <span className="a-sources__meta">
                      {r.scopeKind ? SCOPE_TEXT[r.scopeKind] ?? r.scopeKind : "Chưa có cấu hình phạm vi"}
                      {r.canViewCaseContent === false ? " · Không xem nội dung hồ sơ nghiệp vụ" : ""}
                    </span>
                  </span>
                </li>
              ))}
            </ul>
          </div>
        );
      }}
    </QueryBlock>
  );
}

/** A-08 Người dùng và phân quyền — theo UserManagement.dc.html. */
export function UsersPage() {
  const can = useCan();
  const [tab, setTab] = useState<UserTab>("officers");
  const total = useQuery({ queryKey: ["admin", "users", "total"], queryFn: () => unwrap(api.identity.GET("/admin/users", { params: { query: { page_size: 1 } } })) });
  const noSource = "Chưa có nguồn số liệu";
  return (
    <>
      <PageBar
        actions={
          can("user.manage") ? (
            // CẦN CHỐT: T2.9-USER-SCHEMA — POST /admin/users chưa có lược đồ thân yêu cầu.
            <DisabledAction label="Thêm người dùng" variant="primary" reason="Lược đồ tạo người dùng chưa chốt trong đặc tả API." />
          ) : null
        }
      />
      <StatRow
        label="Số liệu người dùng"
        items={[
          { label: "Tổng tài khoản", value: formatInt(total.data?.meta?.total_items) },
          { label: "Cán bộ nội bộ", value: "—", note: noSource },
          { label: "Công dân đã xác thực VNeID", value: "—", note: noSource },
          { label: "Tài khoản bị khoá", value: "—", note: noSource },
        ]}
      />
      <section className="cd a-block" aria-label="Người dùng">
        <div className="a-block__head a-block__head--tabs">
          <Tabs<UserTab>
            items={[
              { key: "officers", label: "Cán bộ nội bộ" },
              { key: "citizens", label: "Công dân" },
              { key: "roles", label: "Vai trò & phân quyền" },
            ]}
            value={tab}
            onChange={setTab}
            label="Nhóm người dùng"
            idPrefix="a-users"
            variant="chip"
          />
        </div>
        <div id="a-users-panel" role="tabpanel" aria-labelledby={`a-users-tab-${tab}`}>
          {tab === "officers" ? <UsersTable kind="officer" /> : null}
          {tab === "citizens" ? <UsersTable kind="citizen" /> : null}
          {tab === "roles" ? <RolesTab /> : null}
        </div>
      </section>
      <Panel title="Chính sách bảo mật tài khoản cán bộ" id="a-u-policy" mock={false}>
        <div className="a-pad a-stack">
          <ul className="a-list">
            <li>Bắt buộc xác thực hai yếu tố cho mọi tài khoản nội bộ, nhập trên trang của hệ thống xác thực cán bộ.</li>
            <li>Ký số khi duyệt hồ sơ: chữ ký số cá nhân, không dùng mật khẩu.</li>
            <li>Xuất dữ liệu hàng loạt cần lãnh đạo phê duyệt.</li>
            <li>Chỉ cho đăng nhập từ mạng cơ quan.</li>
          </ul>
          <EmptyState title="Chưa có dữ liệu đợt rà soát quyền" reason="Đặc tả API chưa có endpoint đọc danh sách đợt rà soát quyền định kỳ." />
          {can("user.review.open") ? (
            // CẦN CHỐT: T2.9-ACCESS-REVIEW-BODY — POST /admin/access-reviews chưa có lược đồ thân yêu cầu.
            <DisabledAction label="Mở đợt rà soát" reason="Lược đồ mở đợt rà soát quyền chưa chốt trong đặc tả API." />
          ) : null}
        </div>
      </Panel>
    </>
  );
}
