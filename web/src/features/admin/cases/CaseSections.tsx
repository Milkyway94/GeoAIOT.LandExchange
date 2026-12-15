"use client";

import Link from "next/link";
import { Badge, EmptyState } from "@/design";
import { formatArea, formatDate, formatDateTime, formatPricePerM2, formatPriceShort, formatVnd } from "@/lib/format";
import { UnitName } from "../common/UnitName";
import { CERT_STATUS_VIEW, DOC_REVIEW_VIEW, DOC_SIGNATURE_VIEW, RESTRICTION_STATUS_VIEW, RESTRICTION_TYPE_LABEL } from "../common/labels";
import { visibleCaseDocuments } from "../common/documents";
import { Panel } from "../common/ui";
import type { OfficerCaseDetail } from "./queries";
import { actorDisplay } from "../common/actor";
import { deviationOrNull, knownReference } from "@/lib/referencePrice";
import { ESCROW_STATUS_VIEW } from "../finance/financeView";
import { actionLabel, caseCertificate, feeStatusText, feeTotals, multipleIssuedWarning } from "./caseFinance";

const pctFmt = new Intl.NumberFormat("vi-VN", { maximumFractionDigits: 1, signDisplay: "always" });

const PARTY_ROLE_LABEL: Readonly<Record<string, string>> = {
  transferor: "Bên chuyển nhượng",
  transferee: "Bên nhận chuyển nhượng",
  co_owner: "Đồng sở hữu",
  delegate: "Người được uỷ quyền",
  notary_office: "Tổ chức hành nghề công chứng",
  donor: "Bên tặng cho",
  donee: "Bên nhận tặng cho",
  mortgagor: "Bên thế chấp",
  mortgagee: "Bên nhận thế chấp",
  lessor: "Bên cho thuê",
  lessee: "Bên thuê",
  decedent: "Người để lại di sản",
  heir: "Người thừa kế",
};

const OWNER_MATCH_TEXT: Readonly<Record<string, string>> = {
  matched: "Khớp chủ sử dụng trên GCN và CSDL dân cư",
  name_mismatch: "Họ tên lệch với chủ sử dụng trên GCN — cần rà soát",
  not_owner: "Không phải chủ sử dụng trên GCN",
  pending: "Đang đối chiếu chủ sử dụng",
};

export function ParcelSection({ d, onConfirmUnit, canResolve }: { d: OfficerCaseDetail; onConfirmUnit: () => void; canResolve: boolean }) {
  const p = d.parcel_detail;
  const cert = caseCertificate(p?.certificates, d.current_certificate_id) ?? p?.certificate;
  const needsUnit = p?.address_resolution_status === "needs_manual" || p?.address_resolution_status === "unresolved";
  return (
    <Panel title="Thông tin thửa đất" id="a-cd-parcel" aside={<Link className="a-link" href="/admin/thua-dat">Mở trong Thửa đất &amp; GCN →</Link>}>
      <dl className="a-kv a-kv--grid">
        <div><dt>Mã thửa</dt><dd className="mono">{p?.parcel_code ?? d.parcel?.parcel_code ?? "—"}</dd></div>
        <div><dt>Số tờ bản đồ</dt><dd className="tn">{p?.map_sheet_no ?? "—"}</dd></div>
        <div><dt>Diện tích</dt><dd className="tn">{formatArea(p?.area_m2 ?? d.parcel?.area_m2)}</dd></div>
        <div><dt>Loại đất</dt><dd>{p?.land_type ? `${p.land_type.name ?? ""} (${p.land_type.code})` : "—"}</dd></div>
        <div className="a-kv--wide"><dt>Địa chỉ</dt><dd>{p?.address_text ?? "—"}</dd></div>
        <div><dt>Số GCN</dt><dd className="mono">{cert?.certificate_no ?? "—"}</dd></div>
        <div><dt>Ngày cấp GCN</dt><dd className="tn">{formatDate(cert?.issued_date)}</dd></div>
        <div><dt>Thời hạn sử dụng</dt><dd>{p?.term_type === "indefinite" ? "Lâu dài" : p?.term_end_date ? `Đến ${formatDate(p.term_end_date)}` : "—"}</dd></div>
        <div><dt>Trạng thái GCN</dt><dd>{cert?.status ? <Badge tone={CERT_STATUS_VIEW[cert.status].tone}>{CERT_STATUS_VIEW[cert.status].label}</Badge> : "—"}</dd></div>
      </dl>
      {multipleIssuedWarning(p?.certificates, d.state, d.current_certificate_id) ? (
        <div className="a-warn" role="alert">
          <p>
            Thửa có nhiều Giấy chứng nhận đang hiệu lực, kiểm lại giấy mới trước khi hoàn tất. Đối chiếu số phát hành, ngày cấp với kết
            quả cấp giấy trên iLIS, không chọn giấy đã có trước khi lập hồ sơ; còn lệch thì đồng bộ lại thửa ở mục Thửa đất &amp; GCN.
          </p>
        </div>
      ) : null}
      {needsUnit ? (
        <div className="a-warn" role="alert">
          <p>
            GCN ghi địa chỉ theo đơn vị hành chính trước 01/7/2025: <strong>{p?.legacy_address_text ?? p?.legacy_admin_unit?.name ?? "địa chỉ cũ"}</strong>.
            Địa chỉ cũ ứng với nhiều đơn vị hiện hành; cần cán bộ xác nhận đúng đơn vị trước khi đăng bộ (bước 7).
          </p>
          {canResolve && (p?.admin_unit_candidates ?? []).length > 0 ? (
            <button type="button" className="btn btn--secondary btn--sm" onClick={onConfirmUnit}>
              Xác nhận
            </button>
          ) : null}
        </div>
      ) : null}
    </Panel>
  );
}

export function PartiesSection({ d }: { d: OfficerCaseDetail }) {
  const parties = d.parties ?? [];
  return (
    <Panel title="Các bên tham gia" id="a-cd-parties">
      {parties.length === 0 ? (
        <EmptyState title="Chưa có bên tham gia" reason="Hồ sơ nháp chưa khai đủ các bên." />
      ) : (
        <div className="a-parties">
          {parties.map((pt) => (
            <div key={pt.id} className="a-party">
              <div className="a-party__head">
                <span className="a-party__role">{(pt.role && PARTY_ROLE_LABEL[pt.role]) ?? pt.role}</span>
                {pt.vneid_verified ? <Badge tone="ok">VNeID đã xác thực</Badge> : <Badge tone="w">Chưa xác thực VNeID</Badge>}
              </div>
              <p className="a-party__name">{pt.full_name}</p>
              <p className="a-party__meta tn">
                CCCD: {pt.national_id_masked ?? "—"} · Nơi cư trú: <UnitName unit={pt.residence_admin_unit} /> · Điện thoại: {pt.phone_masked ?? "—"}
              </p>
              {pt.owner_match_status ? (
                <p className={pt.owner_match_status === "matched" ? "a-party__check a-text-ok" : "a-party__check a-text-w"}>{OWNER_MATCH_TEXT[pt.owner_match_status]}</p>
              ) : null}
            </div>
          ))}
        </div>
      )}
    </Panel>
  );
}

export function PriceSection({ d }: { d: OfficerCaseDetail }) {
  const ref = d.parcel_detail?.reference_price;
  // G-REFPRICE: chưa có giá tham chiếu thì không hiện tỉ lệ lệch.
  // V3 G-18: bảng giá × K lấy reference_price.total_vnd của thửa, thiếu thì reference_price_vnd của hồ sơ (transaction-service
  // trả trường này nhưng OfficerCaseDetail chưa khai báo: Cần sửa hợp đồng, báo cáo T4.7).
  const refTotal = knownReference(ref?.total_vnd, (d as { reference_price_vnd?: number | null }).reference_price_vnd);
  const deviation = deviationOrNull(refTotal, d.price_deviation_pct);
  const fees = d.fees?.items ?? [];
  return (
    <Panel title="Giá, thuế và lệ phí" id="a-cd-price">
      <dl className="a-kv a-kv--grid3">
        <div><dt>Giá các bên khai báo</dt><dd className="tn a-kv__big">{formatPriceShort(d.declared_price_vnd)}</dd></div>
        <div>
          <dt>Bảng giá đất × hệ số K</dt>
          <dd className="tn a-kv__big">{refTotal === null ? "Chưa xác định" : formatPriceShort(refTotal)}</dd>
          <dd className="tn a-kv__sub">{formatPricePerM2(ref?.price_per_m2)}{ref?.k_coefficient ? ` · K = ${String(ref.k_coefficient).replace(".", ",")}` : ""}</dd>
        </div>
        <div><dt>Đối chiếu</dt><dd className="tn a-kv__big">{deviation === null ? "—" : `${pctFmt.format(deviation)}%`}</dd></div>
      </dl>
      {fees.length === 0 ? (
        <p className="a-hint a-pad">Chưa có thông báo nghĩa vụ tài chính; số tiền thuế và lệ phí do Chi cục Thuế xác định, sàn không tự tính.</p>
      ) : (
        <FeeTable d={d} />
      )}
      <EscrowLine d={d} />
    </Panel>
  );
}

function FeeTable({ d }: { d: OfficerCaseDetail }) {
  const fees = d.fees?.items ?? [];
  const noticeNo = d.fees?.tax_notice?.tax_notice_no;
  const { total, outstanding } = feeTotals(fees);
  return (
    <table className="table table--dense">
      <caption className="sr-only">Nghĩa vụ tài chính{noticeNo ? ` theo thông báo số ${noticeNo}` : ""}</caption>
      <thead><tr><th scope="col">Khoản</th><th scope="col" className="num">Số tiền (đồng)</th><th scope="col">Trạng thái</th></tr></thead>
      <tbody>
        {fees.map((f) => (
          <tr key={f.id}>
            <td>{f.name ?? "—"}{f.rate_desc && f.status !== "waived" ? ` (${f.rate_desc})` : ""}</td>
            <td className="num">{formatVnd(f.amount_vnd)}</td>
            <td>{feeStatusText(f, noticeNo)}</td>
          </tr>
        ))}
        <tr>
          <th scope="row">Tổng nghĩa vụ tài chính</th>
          <td className="num"><strong>{formatVnd(total)}</strong></td>
          <td>{outstanding > 0 ? `còn ${formatPriceShort(outstanding)}` : "Đã thu đủ"}</td>
        </tr>
      </tbody>
    </table>
  );
}

/** Dòng tiền đặt cọc (artboard: "Tiền đặt cọc chưa phát sinh (bước 5). Tài khoản escrow: •••• 4417"). */
function EscrowLine({ d }: { d: OfficerCaseDetail }) {
  const e = d.escrow;
  if (!e) {
    if (d.case_type !== "transfer") return null;
    return <p className="a-hint a-pad">Tiền đặt cọc chưa phát sinh (bước 5).</p>;
  }
  const st = e.status ? ESCROW_STATUS_VIEW[e.status] : null;
  return (
    <p className="a-hint a-pad tn">
      Tiền đặt cọc {formatVnd(e.amount_vnd)} đồng {st ? <Badge tone={st.tone}>{st.label}</Badge> : null}
      {e.released_at ? ` · giải ngân ${formatDate(e.released_at)}` : e.refunded_at ? ` · hoàn trả ${formatDate(e.refunded_at)}` : e.hold_until ? ` · giữ đến ${formatDate(e.hold_until)}` : ""} · Tài khoản tạm giữ: <span className="mono">{e.treasury_account_masked ?? "—"}</span> — Kho
      bạc Nhà nước
    </p>
  );
}

export function RestrictionsNote({ d }: { d: OfficerCaseDetail }) {
  const list = d.active_restrictions ?? [];
  return (
    <div className="a-restr-note">
      <p className="lb">Văn bản ngăn chặn / hạn chế liên quan đến thửa đất</p>
      {list.length === 0 ? (
        <p className="a-hint">Không có văn bản ngăn chặn đang hiệu lực.</p>
      ) : (
        <ul className="a-list">
          {list.map((r) => (
            <li key={r.id}>
              <span className="mono">{r.document_no}</span> · {RESTRICTION_TYPE_LABEL[r.restriction_type]} · {r.issuing_authority}{" "}
              <Badge tone={RESTRICTION_STATUS_VIEW[r.status].tone}>{RESTRICTION_STATUS_VIEW[r.status].label}</Badge>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

export function DocumentsSection({ d }: { d: OfficerCaseDetail }) {
  // Không có dòng giấy tờ nhân thân (ràng buộc 8, docs/07 A-04): lấy từ VNeID.
  const docs = visibleCaseDocuments(d.documents);
  return (
    <Panel title={`Tài liệu đính kèm (${docs.length})`} id="a-cd-docs">
      {docs.length === 0 ? (
        <EmptyState title="Chưa có giấy tờ do công dân nộp" reason="Giấy tờ nhân thân lấy từ VNeID, không do công dân tải lên; các giấy tờ khác hiển thị ở đây khi được nộp." />
      ) : (
        <table className="table table--dense">
          <caption className="sr-only">Tài liệu đính kèm</caption>
          <thead><tr><th scope="col">Tài liệu</th><th scope="col">Phiên bản</th><th scope="col">Chữ ký số</th><th scope="col">Rà soát</th><th scope="col">Tệp</th></tr></thead>
          <tbody>
            {docs.map((doc) => (
              <tr key={doc.id}>
                <td>{doc.document_type?.name ?? doc.file_name}</td>
                <td className="tn">v{doc.version_no ?? 1}</td>
                <td>{doc.signature_status ? <Badge tone={DOC_SIGNATURE_VIEW[doc.signature_status].tone}>{DOC_SIGNATURE_VIEW[doc.signature_status].label}</Badge> : "—"}</td>
                <td>{doc.review_status ? <Badge tone={DOC_REVIEW_VIEW[doc.review_status].tone}>{DOC_REVIEW_VIEW[doc.review_status].label}</Badge> : "—"}</td>
                <td>{doc.destroyed_at ? <span className="a-sub">Đã tiêu huỷ {formatDate(doc.destroyed_at)}</span> : doc.download_url ? <a className="a-link" href={doc.download_url} target="_blank" rel="noopener noreferrer">Xem</a> : "—"}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </Panel>
  );
}

export function HistorySection({ d }: { d: OfficerCaseDetail }) {
  const items = d.history ?? [];
  return (
    <Panel title="Nhật ký xử lý" id="a-cd-history">
      {items.length === 0 ? (
        <EmptyState title="Chưa có bước xử lý nào" reason="Hồ sơ nháp chưa phát sinh lịch sử." />
      ) : (
        <ol className="a-timeline">
          {items.map((h) => (
            <li key={h.id} className="a-timeline__item">
              <p className="a-timeline__head">
                <strong>{actionLabel(h.action_code) ?? (h.to_state ? "Chuyển trạng thái" : "Thao tác")}</strong>
                <span>{actorDisplay(h)}</span>
                <span className="tn a-timeline__time">{formatDateTime(h.occurred_at)}</span>
                {h.is_internal_note ? <Badge tone="m">Ghi chú nội bộ</Badge> : null}
              </p>
              {h.reason_text ? <p>{h.reason_text}</p> : null}
              {h.reject_reason ? (
                <p>
                  Lý do từ chối: {h.reject_reason.name} — căn cứ {h.reject_reason.legal_basis}
                </p>
              ) : null}
              {(h.changed_fields ?? []).map((c) => (
                <p key={c.field} className="tn">
                  Sửa {c.field}: {String(c.old_value ?? "—")} → {String(c.new_value ?? "—")}
                </p>
              ))}
            </li>
          ))}
        </ol>
      )}
    </Panel>
  );
}

export function ParcelHistory({ d }: { d: OfficerCaseDetail }) {
  const rows = (d.parcel_detail?.case_history ?? []).filter((c) => c.case_code !== d.case_code);
  return (
    <Panel title="Lịch sử thửa đất" id="a-cd-phist">
      {rows.length === 0 ? (
        <p className="a-hint a-pad">Thửa đất chưa có hồ sơ giao dịch nào khác trên sàn.</p>
      ) : (
        <ul className="a-list a-pad">
          {rows.map((c) => (
            <li key={c.case_code}>
              <span className="mono">{c.case_code}</span> · {formatPriceShort(c.declared_price_vnd)} · {formatDate(c.completed_at)}
            </li>
          ))}
        </ul>
      )}
    </Panel>
  );
}
