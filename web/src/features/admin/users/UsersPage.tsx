"use client";

import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components as Id } from "@/api/generated/identity-service";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, DataTable, EmptyState, Pagination, Tabs, type Column } from "@/design";
import { OFFICER_ROLE_LABEL, type OfficerRole } from "@/layout/routes";
import { useOfficer } from "@/layout/useOfficer";
import { formatDate, formatDateTime, formatInt } from "@/lib/format";
import { useCan } from "../common/useCan";
import { PageBar, Panel, StatRow } from "../common/ui";
import { CloseAccessReviewDialog, MarkAccessReviewDialog } from "./AccessReviewDialogs";
import { canMarkOfficer, reviewedInReview, reviewForOfficer, type AccessReview } from "./accessReview";
import { CreateOfficerDialog, OpenAccessReviewDialog } from "./UserDialogs";
import { SignerBindingsDialog, type BindingOfficer } from "./SignerBindingsDialog";

const PAGE_SIZE = 20;
type UserTab = "officers" | "citizens" | "roles";
type Officer = Id["schemas"]["OfficerSelf"];
type RoleSummary = Id["schemas"]["RoleSummary"];
type AccountStatus = Id["schemas"]["AccountStatus"];

export const ACCOUNT_STATUS: Readonly<Record<AccountStatus, { label: string; tone: "ok" | "e" | "w" | "m" }>> = {
  active: { label: "Hoạt động", tone: "ok" },
  locked: { label: "Đã khoá", tone: "e" },
  suspended: { label: "Tạm đình chỉ", tone: "w" },
  revoked: { label: "Đã thu hồi", tone: "m" },
};
const ACCOUNT_STATUSES = Object.keys(ACCOUNT_STATUS) as AccountStatus[];

/** Hàng của ma trận vai trò — quyền (UserManagement.dc.html), mã quyền theo db/identity V001. */
export const MATRIX_ROWS: readonly { label: string; codes: readonly string[] }[] = [
  { label: "Xem hồ sơ giao dịch", codes: ["case.read"] },
  { label: "Duyệt / từ chối hồ sơ", codes: ["case.approve", "case.reject"] },
  { label: "Chỉnh sửa dữ liệu thửa đất", codes: ["parcel.legal.update"] },
  { label: "Xuất báo cáo thống kê", codes: ["export.small"] },
  { label: "Quản lý người dùng & phân quyền", codes: ["user.manage"] },
  { label: "Xem nhật ký kiểm toán", codes: ["audit.read"] },
];

export function matrixCell(role: Pick<RoleSummary, "permissions">, codes: readonly string[]): "all" | "some" | "none" {
  const n = codes.filter((c) => role.permissions.includes(c)).length;
  if (n === codes.length) return "all";
  return n > 0 ? "some" : "none";
}

function roleName(code: string): string {
  return OFFICER_ROLE_LABEL[code as OfficerRole] ?? code;
}

export interface OfficerFilters {
  q: string;
  status: AccountStatus | "";
  role: string;
  overdue: boolean;
}

/** Tham số GET /admin/users từ bộ lọc; trường trống thì không gửi. */
export function officerQuery(f: OfficerFilters, page: number) {
  return {
    page,
    page_size: PAGE_SIZE,
    ...(f.q.trim() ? { q: f.q.trim() } : {}),
    ...(f.status ? { account_status: [f.status] } : {}),
    ...(f.role ? { role_code: [f.role] } : {}),
    ...(f.overdue ? { access_review_overdue: true } : {}),
  };
}

const USER_COLUMNS: Column<Officer>[] = [
  {
    key: "user",
    header: "Người dùng",
    render: (u) => (
      <span className="a-cell2">
        <span>{u.full_name ?? "—"}</span>
        <span className="a-cell2__sub">{u.username ?? "—"}</span>
      </span>
    ),
  },
  { key: "roles", header: "Vai trò", render: (u) => ((u.roles ?? []).length ? (u.roles ?? []).map(roleName).join(", ") : "—") },
  { key: "unit", header: "Đơn vị", render: (u) => u.unit_name ?? u.registry_branch?.name ?? "—" },
  {
    key: "status",
    header: "Trạng thái",
    render: (u) => {
      const v = u.account_status ? ACCOUNT_STATUS[u.account_status] : undefined;
      return v ? <Badge tone={v.tone}>{v.label}</Badge> : "—";
    },
  },
  { key: "last", header: "Đăng nhập cuối", render: (u) => <span className="tn">{formatDateTime(u.last_login_at)}</span> },
];

const EMPTY_FILTERS: OfficerFilters = { q: "", status: "", role: "", overdue: false };

function useAccessReviews() {
  return useQuery({ queryKey: ["admin", "access-reviews"], queryFn: () => unwrap(api.identity.GET("/admin/access-reviews", { params: { query: { page_size: 5 } } })) });
}

interface MarkTarget {
  officer: { id: string; fullName: string };
  review: AccessReview;
}

/**
 * Cột "Rà soát quyền": chỉ có khi người xem có user.review.open và có đợt đang mở. Trạng thái đã/chưa rà soát
 * tính từ last_access_review_at so với ngày mở đợt (task T2.C8). Tài khoản đã rà soát trong đợt không còn nút
 * ghi nhận (artboard A-08 không có thao tác ghi nhận lại); chưa rà soát thì mở hộp thoại ghi nhận, trừ chính
 * người xem (máy chủ trả 403 PERMISSION_DENIED).
 */
function reviewColumn(reviews: readonly AccessReview[], selfId: string | undefined, onMark: (t: MarkTarget) => void): Column<Officer> {
  return {
    key: "review",
    header: "Rà soát quyền",
    render: (u) => {
      const review = reviewForOfficer(u, reviews);
      if (!review) return <span className="a-sub">Ngoài phạm vi đợt đang mở</span>;
      if (reviewedInReview(u, review)) {
        return (
          <span className="a-review-cell">
            <Badge tone="ok">Đã rà soát</Badge>
            <span className="a-sub tn">{formatDate(u.last_access_review_at)}</span>
          </span>
        );
      }
      if (!canMarkOfficer(u.id, selfId)) {
        return (
          <span className="a-review-cell">
            <Badge tone="w">Chưa rà soát</Badge>
            <span className="a-sub">Không tự rà soát tài khoản của mình</span>
          </span>
        );
      }
      return (
        <span className="a-review-cell">
          <Badge tone="w">Chưa rà soát</Badge>
          <Button variant="secondary" size="sm" onClick={() => onMark({ officer: { id: u.id ?? "", fullName: u.full_name ?? u.username ?? "" }, review })}>
            Ghi nhận rà soát
          </Button>
        </span>
      );
    },
  };
}

/** Cột chứng thư ký số (task T2.13d, docs/07 A-08): chỉ với user.manage, mở khối khai và thu hồi chứng thư. */
function bindingColumn(onOpen: (o: BindingOfficer) => void): Column<Officer> {
  return {
    key: "signer",
    header: "Chứng thư ký số",
    render: (u) =>
      u.id ? (
        <Button variant="secondary" size="sm" onClick={() => onOpen({ id: u.id ?? "", fullName: u.full_name ?? u.username ?? "" })}>
          Chứng thư
        </Button>
      ) : (
        "—"
      ),
  };
}

function OfficersTable({ roles }: { roles: readonly RoleSummary[] }) {
  const can = useCan();
  const me = useOfficer();
  const reviews = useAccessReviews();
  const [marking, setMarking] = useState<MarkTarget | null>(null);
  const [binding, setBinding] = useState<BindingOfficer | null>(null);
  const openReviews = (reviews.data?.data ?? []).filter((r) => r.status === "open");
  const columns = [
    ...USER_COLUMNS,
    ...(can("user.review.open") && openReviews.length > 0 ? [reviewColumn(openReviews, me.data?.id, setMarking)] : []),
    ...(can("user.manage") ? [bindingColumn(setBinding)] : []),
  ];
  const [page, setPage] = useState(1);
  const [f, setF] = useState<OfficerFilters>(EMPTY_FILTERS);
  const [draftQ, setDraftQ] = useState("");
  const q = useQuery({
    queryKey: ["admin", "users", f, page],
    queryFn: () => unwrap(api.identity.GET("/admin/users", { params: { query: officerQuery(f, page) } })),
    placeholderData: keepPreviousData,
  });
  const update = (p: Partial<OfficerFilters>) => {
    setPage(1);
    setF((cur) => ({ ...cur, ...p }));
  };
  const filtered = f.q !== "" || f.status !== "" || f.role !== "" || f.overdue;
  return (
    <>
      <form
        className="a-filters"
        role="search"
        onSubmit={(e: FormEvent) => {
          e.preventDefault();
          update({ q: draftQ });
        }}
      >
        <label className="sr-only" htmlFor="a-u-q">
          Tìm cán bộ
        </label>
        <input id="a-u-q" className="field__control field__control--dense a-filters__q" placeholder="Tìm theo tên, tên đăng nhập, email..." value={draftQ} onChange={(e) => setDraftQ(e.target.value)} />
        <label className="sr-only" htmlFor="a-u-status">
          Trạng thái tài khoản
        </label>
        <select id="a-u-status" className="field__control field__control--dense" value={f.status} onChange={(e) => update({ status: e.target.value as AccountStatus | "" })}>
          <option value="">Mọi trạng thái</option>
          {ACCOUNT_STATUSES.map((s) => (
            <option key={s} value={s}>
              {ACCOUNT_STATUS[s].label}
            </option>
          ))}
        </select>
        <label className="sr-only" htmlFor="a-u-role">
          Vai trò
        </label>
        <select id="a-u-role" className="field__control field__control--dense" value={f.role} onChange={(e) => update({ role: e.target.value })}>
          <option value="">Mọi vai trò</option>
          {roles.map((r) => (
            <option key={r.code} value={r.code}>
              {r.name}
            </option>
          ))}
        </select>
        <label className="a-filter-check">
          <input type="checkbox" checked={f.overdue} onChange={(e) => update({ overdue: e.target.checked })} /> Quá hạn rà soát quyền
        </label>
        <Button type="submit" variant="secondary" size="sm">
          Tìm
        </Button>
      </form>
      <DataTable
        caption="Cán bộ nội bộ"
        columns={columns}
        rows={q.data?.data}
        rowKey={(u) => u.id ?? u.username ?? ""}
        isLoading={q.isPending}
        error={q.isError ? errorMessage(q.error) : null}
        onRetry={() => void q.refetch()}
        totalItems={q.data?.meta?.total_items}
        unitLabel="tài khoản"
        dense
        empty={
          filtered
            ? {
                title: "Không có tài khoản khớp bộ lọc",
                reason: "Thử bỏ bớt điều kiện lọc.",
                action: (
                  <Button
                    variant="secondary"
                    size="sm"
                    onClick={() => {
                      setDraftQ("");
                      update(EMPTY_FILTERS);
                    }}
                  >
                    Xoá bộ lọc
                  </Button>
                ),
              }
            : { title: "Chưa có tài khoản cán bộ", reason: "Tài khoản cán bộ được tạo ở hệ thống xác thực cán bộ và đồng bộ về đây." }
        }
      />
      <Pagination page={page} totalPages={q.data?.meta?.total_pages ?? 1} onChange={setPage} />
      {marking ? <MarkAccessReviewDialog officer={marking.officer} review={marking.review} onClose={() => setMarking(null)} /> : null}
      {binding ? <SignerBindingsDialog officer={binding} selfId={me.data?.id} onClose={() => setBinding(null)} /> : null}
    </>
  );
}

function RolesMatrix({ roles }: { roles: readonly RoleSummary[] }) {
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

function RolesTab({ q }: { q: ReturnType<typeof useRoles> }) {
  return (
    <QueryBlock
      query={q}
      blockName="Vai trò và phân quyền"
      forbiddenWhat="xem vai trò và phân quyền"
      isEmpty={(d) => (d.data ?? []).length === 0}
      empty={{ title: "Chưa có vai trò nào", reason: "Danh mục vai trò lấy từ dịch vụ định danh." }}
    >
      {(d) => {
        const roles = d.data ?? [];
        return (
          <div className="a-stack a-pad">
            <p className="a-hint">Quyền theo hành động. Phạm vi dữ liệu mỗi tài khoản được gán riêng theo đơn vị hành chính.</p>
            <RolesMatrix roles={roles} />
            <h3 className="a55__title">Phạm vi dữ liệu theo đơn vị hành chính</h3>
            <p className="a-hint">Giới hạn cán bộ chỉ truy cập được thửa đất và hồ sơ thuộc địa bàn mình phụ trách. Bắt buộc với dữ liệu cá nhân.</p>
            <ul className="a-list">
              {roles.map((r) => (
                <li key={r.code} className="a-sources__row">
                  <span>
                    <span className="a-sources__name">{r.name}</span>
                    <span className="a-sources__meta tn">
                      {r.requires_data_scope ? "Bắt buộc gán phạm vi dữ liệu theo địa bàn" : "Không gán phạm vi dữ liệu theo địa bàn"}
                      {r.can_view_case_content ? "" : " · Không xem nội dung hồ sơ nghiệp vụ"}
                      {r.active_officer_count !== undefined ? ` · ${formatInt(r.active_officer_count)} tài khoản đang giữ` : ""}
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

function useRoles() {
  return useQuery({ queryKey: ["admin", "roles"], queryFn: () => unwrap(api.identity.GET("/admin/roles", { params: { query: { page_size: 50 } } })) });
}

const REVIEW_STATUS: Readonly<Record<"open" | "closed", { label: string; tone: "w" | "ok" }>> = {
  open: { label: "Đang rà soát", tone: "w" },
  closed: { label: "Đã đóng", tone: "ok" },
};

/** Dòng phụ của một đợt: tiến độ khi còn mở; người đóng và thời điểm đóng khi đã đóng. */
function reviewMeta(r: AccessReview): string {
  const progress = `Đã rà soát ${formatInt(r.reviewed_count)}/${formatInt(r.account_count)} tài khoản`;
  if (r.status === "closed") {
    const by = r.closed_by?.full_name ? ` bởi ${r.closed_by.full_name}` : "";
    return `${progress} · đóng ${formatDate(r.closed_at)}${by}`;
  }
  return `${progress} · hạn ${formatDate(r.due_date)}`;
}

function AccessReviews() {
  const can = useCan();
  const q = useAccessReviews();
  const [closing, setClosing] = useState<AccessReview | null>(null);
  return (
    <>
    {closing ? <CloseAccessReviewDialog review={closing} onClose={() => setClosing(null)} /> : null}
    <QueryBlock
      query={q}
      blockName="Đợt rà soát quyền"
      forbiddenWhat="xem đợt rà soát quyền"
      isEmpty={(d) => d.data.length === 0}
      empty={{ title: "Chưa mở đợt rà soát quyền nào", reason: "Rà soát quyền định kỳ xác nhận mỗi tài khoản còn cần vai trò và phạm vi đang giữ." }}
    >
      {(d) => (
        <ul className="a-list">
          {d.data.map((r) => (
            <li key={r.id} className="a-sources__row">
              <span>
                <span className="a-sources__name">
                  {r.scope_kind === "city" ? "Toàn thành phố" : (r.registry_branch?.name ?? "Chi nhánh")} · mở {formatDate(r.opened_at)}
                </span>
                <span className="a-sources__meta tn">{reviewMeta(r)}</span>
              </span>
              <span className="a-review-actions">
                <Badge tone={REVIEW_STATUS[r.status].tone}>{REVIEW_STATUS[r.status].label}</Badge>
                {r.status === "open" && can("user.review.open") ? (
                  <Button variant="secondary" size="sm" onClick={() => setClosing(r)}>
                    Đóng đợt
                  </Button>
                ) : null}
              </span>
            </li>
          ))}
        </ul>
      )}
    </QueryBlock>
    </>
  );
}

/** A-08 Người dùng và phân quyền — theo UserManagement.dc.html. */
export function UsersPage() {
  const can = useCan();
  const [tab, setTab] = useState<UserTab>("officers");
  const [creating, setCreating] = useState(false);
  const [reviewing, setReviewing] = useState(false);
  const roles = useRoles();
  const total = useQuery({ queryKey: ["admin", "users", "total"], queryFn: () => unwrap(api.identity.GET("/admin/users", { params: { query: { page_size: 1 } } })) });
  const meta = total.data?.meta;
  const roleList = roles.data?.data ?? [];
  return (
    <>
      <PageBar
        actions={
          can("user.manage") ? (
            <Button size="sm" disabled={!roles.isSuccess} onClick={() => setCreating(true)}>
              Thêm người dùng
            </Button>
          ) : null
        }
      />
      <StatRow
        label="Số liệu người dùng"
        items={[
          { label: "Cán bộ nội bộ", value: formatInt(meta?.total_items) },
          // CẦN CHỐT: CC-183 — thẻ công dân hiển thị gì; không có API đếm công dân cho cổng quản trị, giữ dấu gạch.
          { label: "Công dân đã xác thực VNeID", value: "—", note: "Chưa chốt nguồn số liệu" },
          { label: "Tài khoản bị khoá", value: formatInt(meta ? (meta.status_counts.locked ?? 0) : undefined), tone: (meta?.status_counts.locked ?? 0) > 0 ? "w" : undefined },
          {
            label: "Quá hạn rà soát quyền",
            value: formatInt(meta?.access_review_overdue_count),
            tone: (meta?.access_review_overdue_count ?? 0) > 0 ? "e" : undefined,
          },
        ]}
      />
      <section className="cd a-block" aria-label="Người dùng">
        <div className="a-block__head a-block__head--tabs">
          <Tabs<UserTab>
            items={[
              { key: "officers", label: "Cán bộ nội bộ", count: meta?.total_items },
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
          {tab === "officers" ? <OfficersTable roles={roleList} /> : null}
          {tab === "citizens" ? (
            // CẦN CHỐT: CC-183 — không có mã quyền xem danh sách tài khoản công dân (docs/07 A-08, ràng buộc 9); không có endpoint.
            <EmptyState
              title="Chưa có danh sách công dân"
              reason="Công dân đăng nhập bằng VNeID, sàn không tạo tài khoản mật khẩu cho công dân. Cổng quản trị không xem danh sách tài khoản công dân."
            />
          ) : null}
          {tab === "roles" ? <RolesTab q={roles} /> : null}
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
          <h3 className="a55__title">Đợt rà soát quyền định kỳ</h3>
          <AccessReviews />
          {can("user.review.open") ? (
            <div>
              <Button variant="secondary" size="sm" onClick={() => setReviewing(true)}>
                Mở đợt rà soát
              </Button>
            </div>
          ) : null}
        </div>
      </Panel>
      {creating ? <CreateOfficerDialog roles={roleList} onClose={() => setCreating(false)} /> : null}
      {reviewing ? <OpenAccessReviewDialog onClose={() => setReviewing(false)} /> : null}
    </>
  );
}
