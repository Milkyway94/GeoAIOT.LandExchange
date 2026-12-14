"use client";

import { useMutation, useQuery } from "@tanstack/react-query";
import { ArrowRight, Check, CircleAlert, Info, RefreshCw, X } from "lucide-react";
import Link from "next/link";
import { useState } from "react";
import { api } from "@/api/client";
import { errorMessage, unwrap } from "@/api/errors";
import type { components } from "@/api/generated/land-parcel-service";
import { MockNote } from "@/components/MockNote";
import { Badge, Button, ButtonLink } from "@/design";
import { formatArea, formatDate, formatDateTime, formatInt, formatPercent, formatPricePerM2, formatPriceShort, unitName } from "@/lib/format";
import { CitizenBlock } from "../shared/CitizenBlock";
import { ilisSyncNotice, parcelChecks, submitGate, tradeStatusView } from "./parcelView";

type MyParcel = components["schemas"]["MyParcel"];

function CheckList({ p }: { p: MyParcel }) {
  return (
    <ul className="pc-checks">
      {parcelChecks(p).map((l) => (
        <li key={l.text} className={l.ok === true ? "pc-check" : l.ok === "warn" ? "pc-check pc-check--warn" : "pc-check pc-check--err"}>
          <span aria-hidden="true">{l.ok === true ? <Check size={14} /> : l.ok === "warn" ? <CircleAlert size={14} /> : <X size={14} />}</span>
          <span>
            {l.ok === true ? l.text : <strong>{l.text}</strong>}
            {l.detail ? <span className="cc-muted"> — {l.detail}</span> : null}
          </span>
        </li>
      ))}
    </ul>
  );
}

function ParcelCard({ p }: { p: MyParcel }) {
  const view = tradeStatusView(p.trade_status);
  const gate = submitGate(p);
  const ref = p.reference_price;
  const term = p.term_type === "indefinite" ? "Lâu dài" : p.term_end_date ? `Đến ${formatDate(p.term_end_date)}` : "—";
  return (
    <article className={`cd pc-card${view.accent ? ` pc-card--${view.accent}` : ""}`} aria-labelledby={`pc-${p.parcel_code}`}>
      <div className="pc-card__main">
        <div className="pc-card__head">
          <h2 id={`pc-${p.parcel_code}`} className="mono pc-code">
            {p.parcel_code}
          </h2>
          <Badge tone={view.tone}>{view.label}</Badge>
        </div>
        <p className="pc-addr">{p.address_text ?? unitName(p.admin_unit)}</p>
        <dl className="pc-facts">
          <div>
            <dt className="lb">Diện tích</dt>
            <dd className="vl tn">{formatArea(p.area_m2)}</dd>
          </div>
          <div>
            <dt className="lb">Loại đất</dt>
            <dd className="vl">{p.land_type?.name ?? p.land_type?.code ?? "—"}</dd>
          </div>
          <div>
            <dt className="lb">Số GCN</dt>
            <dd className="vl mono">{p.certificate?.certificate_no ?? "—"}</dd>
          </div>
          <div>
            <dt className="lb">Thời hạn</dt>
            <dd className="vl">{term}</dd>
          </div>
        </dl>
        {p.open_case ? (
          <p className="pc-case">
            Hồ sơ <span className="mono">{p.open_case.case_code}</span> đang xử lý
            {p.open_case.citizen_action_required ? <strong className="pc-case__act"> · bạn cần thao tác</strong> : null}
            <Link href={`/ho-so/${encodeURIComponent(p.open_case.case_code ?? "")}`} className="cc-link">
              Mở hồ sơ <ArrowRight size={13} aria-hidden="true" />
            </Link>
          </p>
        ) : (
          <CheckList p={p} />
        )}
      </div>
      <div className="pc-card__side">
        <div className="pc-price">
          <span className="lb">Giá tham chiếu nhà nước</span>
          <span className="pc-price__v tn">{ref?.total_vnd ? formatPriceShort(ref.total_vnd) : "Chưa xác định"}</span>
          {ref?.price_per_m2 ? (
            <span className="pc-price__sub tn">
              {formatPricePerM2(ref.price_per_m2)} × hệ số K {ref.k_coefficient ?? "—"}
            </span>
          ) : null}
        </div>
        {gate.allowed ? (
          <ButtonLink href={`/ho-so/chon-hinh-thuc?thua=${encodeURIComponent(p.parcel_code)}`} icon={<ArrowRight size={15} aria-hidden="true" />}>
            Nộp hồ sơ giao dịch
          </ButtonLink>
        ) : (
          <>
            <Button disabled aria-describedby={`pc-gate-${p.parcel_code}`}>
              Nộp hồ sơ giao dịch
            </Button>
            <span id={`pc-gate-${p.parcel_code}`} className="pc-gate">
              {gate.reason}
            </span>
          </>
        )}
        {p.restrictions?.some((r) => r.restriction_type === "mortgage") ? (
          <ButtonLink href="/huong-dan" variant="secondary">
            Hướng dẫn giải chấp
          </ButtonLink>
        ) : null}
        {p.planning_status ? (
          <ButtonLink href="/ban-do" variant="secondary">
            Xem bản đồ quy hoạch
          </ButtonLink>
        ) : null}
      </div>
    </article>
  );
}

export interface ReconcileDraft {
  certificateNo: string;
  mapSheetNo: string;
  parcelNo: string;
  note: string;
}

const EMPTY_RECONCILE: ReconcileDraft = { certificateNo: "", mapSheetNo: "", parcelNo: "", note: "" };

/** Thân POST /me/parcels/reconcile-request: chỉ gửi trường công dân đã nhập; số GCN bắt buộc. */
export function buildReconcileBody(d: ReconcileDraft): { certificate_no: string; map_sheet_no?: string; parcel_no?: string; note?: string } {
  return {
    certificate_no: d.certificateNo.trim(),
    ...(d.mapSheetNo.trim() ? { map_sheet_no: d.mapSheetNo.trim() } : {}),
    ...(d.parcelNo.trim() ? { parcel_no: d.parcelNo.trim() } : {}),
    ...(d.note.trim() ? { note: d.note.trim() } : {}),
  };
}

function MissingParcel() {
  const coverage = useQuery({ queryKey: ["coverage"], queryFn: () => unwrap(api.reporting.GET("/digitization-coverage")) });
  const [open, setOpen] = useState(false);
  const [draft, setDraft] = useState<ReconcileDraft>(EMPTY_RECONCILE);
  const [touched, setTouched] = useState(false);
  const [key] = useState(() => crypto.randomUUID());
  const reconcile = useMutation({
    mutationFn: () =>
      unwrap(api.landParcel.POST("/me/parcels/reconcile-request", { params: { header: { "Idempotency-Key": key } }, body: buildReconcileBody(draft) })),
  });
  const invalid = draft.certificateNo.trim() === "";
  const rate = coverage.data?.data?.totals?.digitized_rate_pct;
  return (
    <section className="cd pc-missing" aria-labelledby="pc-missing">
      <span className="pc-missing__icon" aria-hidden="true">
        <Info size={18} />
      </span>
      <div>
        <h2 id="pc-missing" className="cc-h3">
          Không thấy thửa đất của bạn ở đây?
        </h2>
        <p className="cc-sub">
          Danh sách chỉ hiện những thửa đã được số hoá và gắn với số định danh của bạn trong hệ thống đăng ký đất đai của
          thành phố.{" "}
          {rate !== null && rate !== undefined
            ? `Toàn thành phố đã số hoá ${formatPercent(rate)} số thửa`
            : "Tỷ lệ thửa đất đã số hoá chưa được công bố"}
          , nên thửa của bạn có thể chưa có trong hệ thống, hoặc Giấy chứng nhận cũ ghi địa chỉ theo đơn vị hành chính
          trước sắp xếp nên chưa khớp. Sàn không tự sửa dữ liệu đăng ký đất đai; bạn gửi yêu cầu đối chiếu để chi nhánh
          Văn phòng Đăng ký đất đai kiểm tra.
        </p>
        {reconcile.isSuccess ? (
          <p className="cc-sub" role="status">
            Đã gửi yêu cầu đối chiếu. Chi nhánh Văn phòng Đăng ký đất đai sẽ kiểm tra và thông báo kết quả cho bạn.
          </p>
        ) : open ? (
          <form
            className="pc-reconcile"
            onSubmit={(e) => {
              e.preventDefault();
              setTouched(true);
              if (!invalid) reconcile.mutate();
            }}
          >
            <div className="field">
              <label className="field__label" htmlFor="pc-rc-cert">
                Số phát hành hoặc số vào sổ của Giấy chứng nhận <span className="field__req">(bắt buộc)</span>
              </label>
              <input
                id="pc-rc-cert"
                className="field__control"
                value={draft.certificateNo}
                aria-invalid={touched && invalid}
                aria-describedby={touched && invalid ? "pc-rc-err" : undefined}
                onChange={(e) => setDraft({ ...draft, certificateNo: e.target.value })}
              />
              {touched && invalid ? (
                <span id="pc-rc-err" className="field__error">
                  Nhập số Giấy chứng nhận ghi trên giấy.
                </span>
              ) : null}
            </div>
            <div className="pc-reconcile__row">
              <div className="field">
                <label className="field__label" htmlFor="pc-rc-sheet">
                  Số tờ bản đồ
                </label>
                <input id="pc-rc-sheet" className="field__control" value={draft.mapSheetNo} onChange={(e) => setDraft({ ...draft, mapSheetNo: e.target.value })} />
              </div>
              <div className="field">
                <label className="field__label" htmlFor="pc-rc-parcel">
                  Số thửa
                </label>
                <input id="pc-rc-parcel" className="field__control" value={draft.parcelNo} onChange={(e) => setDraft({ ...draft, parcelNo: e.target.value })} />
              </div>
            </div>
            <div className="field">
              <label className="field__label" htmlFor="pc-rc-note">
                Địa chỉ ghi trên giấy và ghi chú thêm
              </label>
              <textarea id="pc-rc-note" className="field__control" rows={2} value={draft.note} onChange={(e) => setDraft({ ...draft, note: e.target.value })} />
            </div>
            <div className="cc-actions">
              <Button type="submit" size="sm" disabled={reconcile.isPending}>
                {reconcile.isPending ? "Đang gửi…" : "Gửi yêu cầu đối chiếu"}
              </Button>
              <Button type="button" variant="secondary" size="sm" onClick={() => setOpen(false)} disabled={reconcile.isPending}>
                Huỷ
              </Button>
            </div>
          </form>
        ) : (
          <div className="cc-actions">
            <Button variant="secondary" size="sm" onClick={() => setOpen(true)}>
              Gửi yêu cầu đối chiếu GCN
            </Button>
          </div>
        )}
        {reconcile.isError ? (
          <p className="field__error" role="alert">
            {errorMessage(reconcile.error)}
          </p>
        ) : null}
      </div>
    </section>
  );
}

/** C-08 — Thửa đất của tôi (MyParcels.dc.html). Dữ liệu từ VNPT iLIS, chỉ đọc. */
export function MyParcelsPage() {
  const q = useQuery({
    queryKey: ["me-parcels"],
    queryFn: () => unwrap(api.landParcel.GET("/me/parcels", { params: { query: { page: 1, page_size: 50 } } })),
  });
  const meta = q.data?.meta;
  const s = meta?.summary;
  const sync = ilisSyncNotice(meta);
  return (
    <div className="p-narrow pc-page">
      <header className="p-head p-head--row">
        <div>
          <h1 className="c-page-title">Thửa đất của tôi</h1>
          <p className="p-lead">
            Danh sách thửa đất bạn đang đứng tên trên Giấy chứng nhận, lấy trực tiếp từ hệ thống đăng ký đất đai của thành phố.
          </p>
          {sync?.kind === "stale" ? (
            <p className="cc-note cc-note--warn" role="status">
              Chưa đọc được hệ thống đăng ký đất đai lúc này; danh sách lấy từ bản sao của sàn
              {sync.syncedAt ? `, cập nhật lần cuối ${formatDateTime(sync.syncedAt)}` : ""} và có thể chưa mới nhất.
            </p>
          ) : null}
          {sync?.kind === "synced" ? (
            <p className="pc-sync">
              <Check size={13} aria-hidden="true" /> Đồng bộ lúc <span className="tn">{formatDateTime(sync.syncedAt)}</span> · Dữ
              liệu do Văn phòng Đăng ký đất đai thành phố quản lý <MockNote />
            </p>
          ) : null}
        </div>
        <Button variant="secondary" icon={<RefreshCw size={15} aria-hidden="true" />} onClick={() => void q.refetch()} disabled={q.isFetching}>
          {q.isFetching ? "Đang cập nhật…" : "Cập nhật từ hệ thống"}
        </Button>
      </header>
      <CitizenBlock
        query={q}
        blockName="Thửa đất của tôi"
        forbiddenWhat="xem thửa đất"
        isEmpty={(d) => (d.data ?? []).length === 0}
        empty={{
          title: "Chưa có thửa đất nào đứng tên bạn",
          reason:
            "Dữ liệu lấy từ hệ thống đăng ký đất đai của thành phố. Nếu bạn có Giấy chứng nhận mà không thấy ở đây, liên hệ chi nhánh Văn phòng Đăng ký đất đai nơi có đất hoặc gửi yêu cầu đối chiếu bên dưới.",
        }}
      >
        {(d) => (
          <>
            <div className="pc-stats" aria-label="Tổng hợp thửa đất">
              <div className="cd pc-stat">
                <span className="lb">Tổng số thửa</span>
                <span className="pc-stat__n tn">{formatInt(meta?.total_items ?? d.data?.length ?? 0)}</span>
              </div>
              <div className="cd pc-stat">
                <span className="lb">Có thể giao dịch ngay</span>
                <span className="pc-stat__n pc-stat__n--ok tn">{formatInt(s?.tradable ?? 0)}</span>
              </div>
              <div className="cd pc-stat">
                <span className="lb">Đang bị hạn chế</span>
                <span className="pc-stat__n pc-stat__n--warn tn">{formatInt((s?.restricted ?? 0) + (s?.locked ?? 0))}</span>
              </div>
              <div className="cd pc-stat">
                <span className="lb">Đang có hồ sơ xử lý</span>
                <span className="pc-stat__n pc-stat__n--info tn">{formatInt(s?.in_case ?? 0)}</span>
              </div>
            </div>
            <div className="pc-list">
              {(d.data ?? []).map((p) => (
                <ParcelCard key={p.id} p={p} />
              ))}
            </div>
          </>
        )}
      </CitizenBlock>
      <MissingParcel />
    </div>
  );
}
