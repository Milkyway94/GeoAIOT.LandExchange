"use client";

import { ApiError, errorMessage } from "@/api/errors";
import { Badge, Button, DataTable, ForbiddenState, Pagination, type Column } from "@/design";
import { formatDateTime, formatInt } from "@/lib/format";
import { MockNote } from "@/components/MockNote";
import { useSyncErrorFilters, type SyncErrorFilters } from "./filters";
import { useSyncErrorGroup, useSyncErrors } from "./queries";
import { SyncErrorDetail } from "./SyncErrorDetail";
import {
  QUEUE_GROUP_CODES,
  SYNC_ERROR_ACTION_LABEL,
  SYNC_ERROR_CODES,
  SYNC_ERROR_STATUSES,
  SYNC_ERROR_STATUS_VIEW,
  SYNC_ERROR_TEXT,
  displayErrorCode,
  type IntegrationEndpoint,
  type SyncError,
  type SyncErrorCode,
  isCitizenReconcile,
} from "./syncErrors";

type NameOf = (code: string | undefined) => string;

/** Một hàng nhóm theo mã lỗi như artboard: mã, đầu nối, mô tả, số bản ghi, nút hành động riêng của mã. */
function GroupRow({ code, endpoint, nameOf, onOpen, active }: { code: SyncErrorCode; endpoint: string; nameOf: NameOf; onOpen: () => void; active: boolean }) {
  const q = useSyncErrorGroup(code, endpoint);
  const total = q.data?.total;
  const sample = q.data?.sample;
  return (
    <li className={active ? "a-i-group on" : "a-i-group"}>
      <div className="a-i-group__main">
        <p className="a-i-group__top">
          <span className="mono a-i-code">{displayErrorCode(code)}</span>
          <span className="a-sub">{sample ? nameOf(sample.endpoint_code) : code === "e_treasury_ref" ? nameOf("treasury") : nameOf("ilis")}</span>
        </p>
        <p className="a-i-group__text">{SYNC_ERROR_TEXT[code]}</p>
        <p className="a-sub">
          {q.isPending ? "Đang đếm…" : q.isError ? "Không đếm được" : <><span className="tn">{formatInt(total)}</span> bản ghi chờ xử lý</>}
        </p>
      </div>
      <Button variant="secondary" size="sm" onClick={onOpen} aria-pressed={active} disabled={!q.isPending && !q.isError && total === 0}>
        {SYNC_ERROR_ACTION_LABEL[code]}
      </Button>
    </li>
  );
}

function columns(onOpen: (id: string) => void, nameOf: NameOf): Column<SyncError>[] {
  return [
    { key: "code", header: "Mã lỗi", render: (e) => <span className="mono a-i-code">{displayErrorCode(e.error_code)}</span> },
    { key: "ep", header: "Đầu nối", render: (e) => nameOf(e.endpoint_code) },
    {
      key: "parcel",
      header: "Thửa / hồ sơ",
      render: (e) => (
        <span className="a-cell2">
          <span className="mono">{e.parcel_code ?? e.case_code ?? e.ilis_parcel_id ?? "—"}</span>
          <span className="a-cell2__sub">
            {e.admin_unit_code ?? "Chưa xác định phường, xã"}
            {isCitizenReconcile(e) ? " · Công dân yêu cầu đối chiếu" : ""}
          </span>
        </span>
      ),
    },
    { key: "n", header: "Số lần", numeric: true, render: (e) => formatInt(e.occurrence_count) },
    { key: "last", header: "Lần gần nhất", render: (e) => <span className="tn">{formatDateTime(e.last_seen_at)}</span> },
    {
      key: "st",
      header: "Trạng thái",
      render: (e) => (
        <span className="a-i-badges">
          {e.status ? <Badge tone={SYNC_ERROR_STATUS_VIEW[e.status].tone}>{SYNC_ERROR_STATUS_VIEW[e.status].label}</Badge> : "—"}
          {e.locked_parcel ? <Badge tone="e">Khoá giao dịch</Badge> : null}
        </span>
      ),
    },
    {
      key: "act",
      header: "Chi tiết",
      render: (e) =>
        e.id ? (
          <Button variant="secondary" size="sm" onClick={() => onOpen(e.id ?? "")} aria-label={`Xem chi tiết lỗi ${displayErrorCode(e.error_code)} ${e.parcel_code ?? e.case_code ?? ""}`.trim()}>
            Xem
          </Button>
        ) : (
          "—"
        ),
    },
  ];
}

function Filters({ f, update, endpoints }: { f: SyncErrorFilters; update: (p: Partial<SyncErrorFilters>) => void; endpoints: readonly IntegrationEndpoint[] }) {
  return (
    <div className="a-filters" role="group" aria-label="Lọc hàng đợi lỗi">
      <label className="sr-only" htmlFor="a-i-code">
        Mã lỗi
      </label>
      <select id="a-i-code" className="field__control field__control--dense" value={f.code} onChange={(e) => update({ code: e.target.value as SyncErrorCode | "", selected: "" })}>
        <option value="">Mã lỗi: tất cả</option>
        {SYNC_ERROR_CODES.map((c) => (
          <option key={c} value={c}>
            {displayErrorCode(c)}
          </option>
        ))}
      </select>
      <label className="sr-only" htmlFor="a-i-status">
        Trạng thái
      </label>
      <select id="a-i-status" className="field__control field__control--dense" value={f.status} onChange={(e) => update({ status: e.target.value as SyncErrorFilters["status"] })}>
        <option value="">Trạng thái: chờ xử lý</option>
        {SYNC_ERROR_STATUSES.map((s) => (
          <option key={s} value={s}>
            {SYNC_ERROR_STATUS_VIEW[s].label}
          </option>
        ))}
        <option value="all">Mọi trạng thái</option>
      </select>
      <label className="sr-only" htmlFor="a-i-ep">
        Đầu nối
      </label>
      <select id="a-i-ep" className="field__control field__control--dense" value={f.endpoint} onChange={(e) => update({ endpoint: e.target.value })}>
        <option value="">Đầu nối: tất cả</option>
        {endpoints.map((ep) =>
          ep.code ? (
            <option key={ep.code} value={ep.code}>
              {ep.name ?? ep.code}
            </option>
          ) : null,
        )}
      </select>
    </div>
  );
}

const RESTRICTED_REASON =
  "Hàng đợi lỗi đồng bộ chứa tên chủ sử dụng và dữ liệu hồ sơ địa chính, chỉ cán bộ địa chính có quyền xử lý hàng đợi trong phạm vi địa bàn được xem. Quản trị hệ thống không xem nội dung hồ sơ nghiệp vụ.";

/** Hàng đợi lỗi đồng bộ (A-11): nhóm theo mã lỗi, bảng có bộ lọc trên URL, chi tiết và quyết định xử lý. */
export function SyncErrorQueue({ endpoints, nameOf }: { endpoints: readonly IntegrationEndpoint[]; nameOf: NameOf }) {
  const { f, update } = useSyncErrorFilters();
  const list = useSyncErrors(f);
  const forbidden = list.error instanceof ApiError && list.error.kind === "forbidden";
  const pendingTotal = list.data?.meta?.total_items;
  return (
    <section className="cd a-block" aria-labelledby="hang-doi-loi" id="hang-doi">
      <div className="a-block__head">
        <h2 id="hang-doi-loi" className="sec">
          Hàng đợi lỗi đồng bộ
        </h2>
        <span className="a-block__aside">
          {pendingTotal !== undefined && !forbidden ? <Badge tone={pendingTotal > 0 ? "e" : "ok"}>{`${formatInt(pendingTotal)} bản ghi`}</Badge> : null}
          <MockNote />
        </span>
      </div>
      <p className="a-hint a-pad a-i-lead">Bản ghi không tự đồng bộ được, cần cán bộ địa chính quyết định cách xử lý. Hệ thống không tự ghi đè dữ liệu gốc.</p>
      {forbidden ? (
        <ForbiddenState what="xem hàng đợi lỗi đồng bộ" reason={RESTRICTED_REASON} />
      ) : (
        <>
          {list.isSuccess ? (
            <ul className="a-i-groups" aria-label="Nhóm lỗi theo mã">
              {QUEUE_GROUP_CODES.map((c) => (
                <GroupRow key={c} code={c} endpoint={f.endpoint} nameOf={nameOf} active={f.code === c} onOpen={() => update({ code: f.code === c ? "" : c, selected: "" })} />
              ))}
            </ul>
          ) : null}
          {f.selected ? <SyncErrorDetail id={f.selected} endpointName={nameOf} onClose={() => update({ selected: "" }, true)} /> : null}
          <Filters f={f} update={update} endpoints={endpoints} />
          {f.status && !["open", "investigating"].includes(f.status) ? (
            <p className="a-hint a-pad">Một thửa có thể có nhiều bản ghi đã đóng: lệch tái phát sau quyết định mở bản ghi mới, bản ghi cũ giữ nguyên phán quyết.</p>
          ) : null}
          <DataTable
            caption="Bản ghi lỗi đồng bộ"
            columns={columns((id) => update({ selected: id }, true), nameOf)}
            rows={list.data?.data}
            rowKey={(e) => e.id ?? `${e.error_code}-${e.first_seen_at}`}
            isLoading={list.isPending}
            error={list.isError ? errorMessage(list.error) : null}
            onRetry={() => void list.refetch()}
            totalItems={list.data?.meta?.total_items}
            unitLabel="bản ghi"
            dense
            empty={
              f.code || f.endpoint || f.status
                ? { title: "Không có bản ghi lỗi khớp bộ lọc", reason: "Thử đổi mã lỗi, trạng thái hoặc đầu nối." }
                : { title: "Hàng đợi lỗi đồng bộ đang trống", reason: "Không có bản ghi nào chờ cán bộ xử lý trong phạm vi địa bàn của bạn." }
            }
          />
          <Pagination page={f.page} totalPages={list.data?.meta?.total_pages ?? 1} onChange={(page) => update({ page }, true)} />
        </>
      )}
    </section>
  );
}
