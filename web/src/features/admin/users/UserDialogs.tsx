"use client";

// Hộp thoại của A-08: thêm tài khoản cán bộ (POST /admin/users) và mở đợt rà soát quyền (POST /admin/access-reviews).
// Công dân không có tài khoản mật khẩu ở sàn: chỉ tạo được tài khoản cán bộ (CLAUDE.md ràng buộc 4).
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components as Id } from "@/api/generated/identity-service";
import { Button } from "@/design";
import { useAdminUnits } from "@/features/public/catalog/catalogs";
import { formatDate } from "@/lib/format";
import { newIdempotencyKey } from "../common/decisions";
import { Dialog } from "../common/ui";

type ScopeKind = "city" | "branch" | "admin_unit";
type CreateResult = Id["schemas"]["OfficerAccountCreateResult"];

export interface OfficerDraft {
  username: string;
  fullName: string;
  email: string;
  unitName: string;
  role: string;
  scopeKind: ScopeKind;
  branchId: string;
  adminUnitCode: string;
  reason: string;
}

export const EMPTY_OFFICER_DRAFT: OfficerDraft = {
  username: "",
  fullName: "",
  email: "",
  unitName: "",
  role: "",
  scopeKind: "branch",
  branchId: "",
  adminUnitCode: "",
  reason: "",
};

const EMAIL = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

/** Lỗi theo trường bắt buộc của OfficerAccountCreate; phạm vi dữ liệu phải đủ khoá theo scope_kind. */
export function officerDraftErrors(d: OfficerDraft): string[] {
  const errs: string[] = [];
  if (!d.username.trim()) errs.push("Nhập tên đăng nhập.");
  if (!d.fullName.trim()) errs.push("Nhập họ và tên.");
  if (!EMAIL.test(d.email.trim())) errs.push("Nhập thư điện tử hợp lệ.");
  if (!d.unitName.trim()) errs.push("Nhập đơn vị công tác.");
  if (!d.role) errs.push("Chọn vai trò.");
  if (d.scopeKind === "branch" && !d.branchId) errs.push("Chọn chi nhánh cho phạm vi dữ liệu.");
  if (d.scopeKind === "admin_unit" && !d.adminUnitCode) errs.push("Chọn phường, xã cho phạm vi dữ liệu.");
  if (!d.reason.trim()) errs.push("Nêu căn cứ tạo tài khoản.");
  return errs;
}

export function buildOfficerCreate(d: OfficerDraft): Id["schemas"]["OfficerAccountCreate"] {
  const scope =
    d.scopeKind === "branch"
      ? { scope_kind: "branch" as const, registry_branch_id: d.branchId }
      : d.scopeKind === "admin_unit"
        ? { scope_kind: "admin_unit" as const, admin_unit_code: d.adminUnitCode }
        : { scope_kind: "city" as const };
  return {
    username: d.username.trim(),
    full_name: d.fullName.trim(),
    email: d.email.trim(),
    unit_name: d.unitName.trim(),
    roles: [d.role],
    // allow_personal_data theo giá trị mặc định của OfficerDataScopeInput (true).
    data_scopes: [{ ...scope, allow_personal_data: true }],
    reason: d.reason.trim(),
    ...(d.scopeKind === "branch" ? { registry_branch_id: d.branchId } : {}),
  };
}

function useBranches() {
  return useQuery({ queryKey: ["admin", "registry-branches"], queryFn: () => unwrap(api.identity.GET("/admin/registry-branches")) });
}

function Errors({ list }: { list: readonly string[] }) {
  if (list.length === 0) return null;
  return (
    <ul className="field__error a-modal__error" role="alert">
      {list.map((e) => (
        <li key={e}>{e}</li>
      ))}
    </ul>
  );
}

function CreatedNote({ res }: { res: CreateResult }) {
  return (
    <div className="a-stack">
      <p>
        Đã tạo tài khoản <strong>{res.username}</strong> ({res.full_name}). Cán bộ phải đổi mật khẩu và đăng ký xác thực hai yếu tố ở lần đăng nhập
        đầu.
      </p>
      {res.one_time_password ? (
        <>
          <p className="lb">Mật khẩu tạm — chỉ hiện một lần, không lưu ở đâu khác</p>
          <p className="a-secret">{res.one_time_password}</p>
          {res.one_time_password_expires_at ? <p className="a-hint tn">Hết hạn lúc {formatDate(res.one_time_password_expires_at)}.</p> : null}
        </>
      ) : (
        <p className="a-hint">Yêu cầu này đã được xử lý trước đó; mật khẩu tạm không được gửi lại. Dùng chức năng đặt lại mật khẩu nếu cần.</p>
      )}
    </div>
  );
}

/** Thêm tài khoản cán bộ: Idempotency-Key cố định cho một lần mở hộp thoại để bấm hai lần không tạo hai tài khoản. */
export function CreateOfficerDialog({ roles, onClose }: { roles: readonly { code: string; name: string }[]; onClose: () => void }) {
  const [d, setD] = useState<OfficerDraft>(EMPTY_OFFICER_DRAFT);
  const [errs, setErrs] = useState<string[]>([]);
  const [key] = useState(newIdempotencyKey);
  const qc = useQueryClient();
  const branches = useBranches();
  const units = useAdminUnits();
  const set = (p: Partial<OfficerDraft>) => setD((cur) => ({ ...cur, ...p }));
  const m = useMutation({
    mutationFn: () => unwrap(api.identity.POST("/admin/users", { params: { header: { "Idempotency-Key": key } }, body: buildOfficerCreate(d) })),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ["admin", "users"] }),
    onError: (e: unknown) => setErrs([errorMessage(e)]),
  });
  const created = m.data?.data;
  return (
    <Dialog
      title="Thêm tài khoản cán bộ"
      onClose={onClose}
      busy={m.isPending}
      footer={
        created ? (
          <Button size="sm" onClick={onClose}>
            Đóng
          </Button>
        ) : (
          <>
            <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
              Huỷ
            </Button>
            <Button
              size="sm"
              disabled={m.isPending}
              onClick={() => {
                const v = officerDraftErrors(d);
                setErrs(v);
                if (v.length === 0) m.mutate();
              }}
            >
              {m.isPending ? "Đang tạo…" : "Tạo tài khoản"}
            </Button>
          </>
        )
      }
    >
      {created ? (
        <CreatedNote res={created} />
      ) : (
        <>
          <p className="a-modal__lead">Tài khoản tạo ở hệ thống xác thực cán bộ. Công dân đăng nhập bằng VNeID nên không tạo ở đây.</p>
          <div className="a-form-grid">
            <div className="field">
              <label className="field__label" htmlFor="u-username">
                Tên đăng nhập <span className="field__req">(bắt buộc)</span>
              </label>
              <input id="u-username" className="field__control" autoComplete="off" value={d.username} onChange={(e) => set({ username: e.target.value })} />
            </div>
            <div className="field">
              <label className="field__label" htmlFor="u-name">
                Họ và tên <span className="field__req">(bắt buộc)</span>
              </label>
              <input id="u-name" className="field__control" value={d.fullName} onChange={(e) => set({ fullName: e.target.value })} />
            </div>
            <div className="field">
              <label className="field__label" htmlFor="u-email">
                Thư điện tử công vụ <span className="field__req">(bắt buộc)</span>
              </label>
              <input id="u-email" type="email" className="field__control" value={d.email} onChange={(e) => set({ email: e.target.value })} />
            </div>
            <div className="field">
              <label className="field__label" htmlFor="u-unit">
                Đơn vị công tác <span className="field__req">(bắt buộc)</span>
              </label>
              <input id="u-unit" className="field__control" value={d.unitName} onChange={(e) => set({ unitName: e.target.value })} />
            </div>
            <div className="field">
              <label className="field__label" htmlFor="u-role">
                Vai trò <span className="field__req">(bắt buộc)</span>
              </label>
              <select id="u-role" className="field__control" value={d.role} onChange={(e) => set({ role: e.target.value })}>
                <option value="">Chọn vai trò</option>
                {roles.map((r) => (
                  <option key={r.code} value={r.code}>
                    {r.name}
                  </option>
                ))}
              </select>
            </div>
            <div className="field">
              <label className="field__label" htmlFor="u-scope">
                Phạm vi dữ liệu <span className="field__req">(bắt buộc)</span>
              </label>
              <select id="u-scope" className="field__control" value={d.scopeKind} onChange={(e) => set({ scopeKind: e.target.value as ScopeKind })}>
                <option value="branch">Theo chi nhánh khu vực</option>
                <option value="admin_unit">Theo phường, xã</option>
                <option value="city">Toàn thành phố</option>
              </select>
            </div>
            {d.scopeKind === "branch" ? (
              <div className="field field--wide">
                <label className="field__label" htmlFor="u-branch">
                  Chi nhánh <span className="field__req">(bắt buộc)</span>
                </label>
                <select id="u-branch" className="field__control" value={d.branchId} onChange={(e) => set({ branchId: e.target.value })} disabled={!branches.isSuccess}>
                  <option value="">{branches.isError ? "Chưa tải được danh sách chi nhánh" : "Chọn chi nhánh"}</option>
                  {(branches.data?.data ?? [])
                    .filter((b) => b.is_active)
                    .map((b) => (
                      <option key={b.id} value={b.id}>
                        {b.name}
                      </option>
                    ))}
                </select>
              </div>
            ) : null}
            {d.scopeKind === "admin_unit" ? (
              <div className="field field--wide">
                <label className="field__label" htmlFor="u-adminunit">
                  Phường, xã <span className="field__req">(bắt buộc)</span>
                </label>
                <select id="u-adminunit" className="field__control" value={d.adminUnitCode} onChange={(e) => set({ adminUnitCode: e.target.value })} disabled={!units.isSuccess}>
                  <option value="">{units.isError ? "Chưa tải được danh mục phường, xã" : "Chọn phường, xã"}</option>
                  {(units.data?.data ?? []).map((u) => (
                    <option key={u.code} value={u.code}>
                      {u.name ?? u.code}
                    </option>
                  ))}
                </select>
              </div>
            ) : null}
            <div className="field field--wide">
              <label className="field__label" htmlFor="u-reason">
                Căn cứ tạo tài khoản <span className="field__req">(bắt buộc)</span>
              </label>
              <textarea id="u-reason" className="field__control a-textarea" rows={2} value={d.reason} onChange={(e) => set({ reason: e.target.value })} />
            </div>
          </div>
        </>
      )}
      <Errors list={errs} />
    </Dialog>
  );
}

/** Mở đợt rà soát quyền định kỳ (AC-034): toàn thành phố hoặc một chi nhánh, có hạn hoàn thành. */
export function OpenAccessReviewDialog({ onClose }: { onClose: () => void }) {
  const [scope, setScope] = useState<"city" | "branch">("city");
  const [branchId, setBranchId] = useState("");
  const [due, setDue] = useState("");
  const [note, setNote] = useState("");
  const [errs, setErrs] = useState<string[]>([]);
  const qc = useQueryClient();
  const branches = useBranches();
  const m = useMutation({
    mutationFn: () =>
      unwrap(
        api.identity.POST("/admin/access-reviews", {
          body: { scope_kind: scope, due_date: due, ...(scope === "branch" ? { registry_branch_id: branchId } : {}), ...(note.trim() ? { note: note.trim() } : {}) },
        }),
      ),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: ["admin", "access-reviews"] });
      onClose();
    },
    onError: (e: unknown) => setErrs([errorMessage(e)]),
  });
  function submit(): void {
    const v: string[] = [];
    if (scope === "branch" && !branchId) v.push("Chọn chi nhánh cần rà soát.");
    if (!/^\d{4}-\d{2}-\d{2}$/.test(due)) v.push("Chọn hạn hoàn thành đợt rà soát.");
    setErrs(v);
    if (v.length === 0) m.mutate();
  }
  return (
    <Dialog
      title="Mở đợt rà soát quyền"
      onClose={onClose}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" size="sm" onClick={onClose} disabled={m.isPending}>
            Huỷ
          </Button>
          <Button size="sm" disabled={m.isPending} onClick={submit}>
            {m.isPending ? "Đang mở…" : "Mở đợt rà soát"}
          </Button>
        </>
      }
    >
      <div className="field">
        <label className="field__label" htmlFor="ar-scope">
          Phạm vi rà soát
        </label>
        <select id="ar-scope" className="field__control" value={scope} onChange={(e) => setScope(e.target.value as "city" | "branch")}>
          <option value="city">Toàn thành phố</option>
          <option value="branch">Một chi nhánh khu vực</option>
        </select>
      </div>
      {scope === "branch" ? (
        <div className="field">
          <label className="field__label" htmlFor="ar-branch">
            Chi nhánh <span className="field__req">(bắt buộc)</span>
          </label>
          <select id="ar-branch" className="field__control" value={branchId} onChange={(e) => setBranchId(e.target.value)} disabled={!branches.isSuccess}>
            <option value="">{branches.isError ? "Chưa tải được danh sách chi nhánh" : "Chọn chi nhánh"}</option>
            {(branches.data?.data ?? []).map((b) => (
              <option key={b.id} value={b.id}>
                {b.name}
              </option>
            ))}
          </select>
        </div>
      ) : null}
      <div className="field">
        <label className="field__label" htmlFor="ar-due">
          Hạn hoàn thành <span className="field__req">(bắt buộc)</span>
        </label>
        <input id="ar-due" type="date" className="field__control" value={due} onChange={(e) => setDue(e.target.value)} />
      </div>
      <div className="field">
        <label className="field__label" htmlFor="ar-note">
          Ghi chú
        </label>
        <textarea id="ar-note" className="field__control a-textarea" rows={2} value={note} onChange={(e) => setNote(e.target.value)} />
      </div>
      <Errors list={errs} />
    </Dialog>
  );
}
