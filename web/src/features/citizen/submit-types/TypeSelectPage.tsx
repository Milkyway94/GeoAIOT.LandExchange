"use client";

import { Phone } from "lucide-react";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { ApiError } from "@/api/errors";
import type { components } from "@/api/generated/land-parcel-service";
import type { components as TxComponents } from "@/api/generated/transaction-service";
import { MockNote } from "@/components/MockNote";
import { Badge, ButtonLink, SelectField } from "@/design";
import { formatArea, formatDate } from "@/lib/format";
import { tradeStatusView } from "../parcels/parcelView";
import { CitizenBlock } from "../shared/CitizenBlock";
import { CompatibilityMatrix } from "./CompatibilityMatrix";
import { useAllowedCaseTypes, useMyCases, useMyParcels, useProcedure } from "./queries";
import { otherParcelNote } from "./otherParcels";
import { CASE_TYPE_LABEL } from "@/features/cases/caseListView";
import { TypeCard, type AllowedState } from "./TypeCard";
import { TYPE_ORDER, slaText } from "./typeView";
import "./submit-types.css";

type MyParcel = components["schemas"]["MyParcel"];

function parcelLine(p: MyParcel): string {
  const term = p.term_type === "fixed_term" && p.term_end_date ? `thời hạn đến ${formatDate(p.term_end_date)}` : "thời hạn lâu dài";
  const cert = p.certificate?.certificate_no ? `GCN ${p.certificate.certificate_no}` : null;
  return [p.address_text, formatArea(p.area_m2), p.land_type?.name, cert, term].filter(Boolean).join(" · ");
}

function SideTimes() {
  const q = useProcedure("transfer");
  return (
    <CitizenBlock query={q} blockName="Thời hạn từng bước" forbiddenWhat="xem thời hạn">
      {(d) => (
        <dl className="sb-fees">
          {d.steps
            .filter((s) => s.applies && s.sla_working_days !== null && s.sla_working_days !== undefined)
            .map((s) => (
              <div key={s.step_no}>
                <dt>{s.step_label}</dt>
                <dd className="tn">{slaText(s.sla_working_days ?? null)}</dd>
              </div>
            ))}
        </dl>
      )}
    </CitizenBlock>
  );
}

type CaseSummary = TxComponents["schemas"]["CitizenCaseSummary"];

/** Dòng mô tả dưới một thửa khác: mã hồ sơ đang mở (không UUID) hoặc lý do trạng thái đã bỏ định danh nội bộ. */
function OtherNote({ parcel, cases }: { parcel: MyParcel; cases: readonly CaseSummary[] }) {
  const note = otherParcelNote(parcel, cases);
  if (note.openCase) {
    const { caseCode, caseType, stepLabel } = note.openCase;
    return (
      <span className="cc-sub">
        Hồ sơ {caseType ? `${CASE_TYPE_LABEL[caseType].toLowerCase()} ` : ""}
        <span className="mono">{caseCode}</span> {stepLabel ? `ở bước ${stepLabel.toLowerCase()}` : "đang xử lý"}.
      </span>
    );
  }
  return note.reason ? <span className="cc-sub">{note.reason}</span> : null;
}

function Side({ parcels, selected }: { parcels: readonly MyParcel[]; selected: string | null }) {
  const others = parcels.filter((p) => p.parcel_code !== selected);
  const myCases = useMyCases();
  const cases = myCases.data?.data ?? [];
  return (
    <aside className="p-side sb-side">
      <section className="cd sb-side__box" aria-labelledby="st-no-docs">
        <h2 id="st-no-docs" className="cc-h4">
          Giấy tờ bạn không phải nộp
        </h2>
        <ul className="st-plain">
          <li>Thẻ Căn cước, hộ chiếu và ảnh giấy tờ nhân thân — hệ thống lấy kết quả xác thực từ VNeID mức 2.</li>
          <li>Thông tin thửa đất, số Giấy chứng nhận, diện tích, loại đất — lấy từ hồ sơ địa chính do VNPT iLIS quản lý.</li>
          <li>Thông tin quy hoạch, ngăn chặn, kê biên liên quan tới thửa đất.</li>
        </ul>
        <p className="cc-sub">
          Chỉ những giấy tờ chưa có trong cơ sở dữ liệu của cơ quan nhà nước mới phải nộp: hợp đồng, di chúc, văn bản uỷ quyền,
          giấy chứng tử.
        </p>
      </section>
      <section className="cd sb-side__box" aria-labelledby="st-times">
        <h2 id="st-times" className="cc-h4">
          Thời hạn từng bước
        </h2>
        <p className="cc-sub">Mức thời hạn hệ thống đang áp dụng, tính theo ngày làm việc.</p>
        <SideTimes />
        <p className="cc-sub">
          Thời hạn toàn trình của từng hình thức chờ Sở Nông nghiệp và Môi trường ban hành quy trình nội bộ, nên sàn chỉ hiển thị
          thời hạn từng bước.
        </p>
      </section>
      {others.length > 0 ? (
        <section className="cd sb-side__box" aria-labelledby="st-others">
          <h2 id="st-others" className="cc-h4">
            Thửa đất khác của bạn
          </h2>
          <ul className="st-others">
            {others.map((p) => {
              const v = tradeStatusView(p.trade_status);
              return (
                <li key={p.id}>
                  <span className="st-others__head">
                    <span className="mono">{p.parcel_code}</span> <Badge tone={v.tone}>{v.label}</Badge>
                  </span>
                  <OtherNote parcel={p} cases={cases} />
                </li>
              );
            })}
          </ul>
        </section>
      ) : null}
      <section className="cd sb-side__box" aria-labelledby="st-help">
        <h2 id="st-help" className="cc-h4">
          Cần giúp đỡ?
        </h2>
        <p className="cc-sub">
          Bạn có thể đến Trung tâm Phục vụ hành chính công phường, xã nơi có đất để cán bộ hỗ trợ khai hồ sơ trực tiếp. Xem{" "}
          <Link href="/huong-dan" className="cc-link">
            hướng dẫn thủ tục
          </Link>
          .
        </p>
        <p className="cc-sub">
          <Phone size={13} aria-hidden="true" /> Số điện thoại hỗ trợ đang chờ công bố.
        </p>
      </section>
    </aside>
  );
}

function Cards({ parcelCode }: { parcelCode: string }) {
  const allowed = useAllowedCaseTypes(parcelCode);
  const state: AllowedState = allowed.isPending
    ? "loading"
    : allowed.error instanceof ApiError && allowed.error.kind === "forbidden"
      ? "forbidden"
      : allowed.isError
        ? "error"
        : "ready";
  const rows = allowed.data?.data?.allowed ?? [];
  return (
    <div className="st-cards">
      {TYPE_ORDER.map((t) => (
        <TypeCard key={t} caseType={t} parcelCode={parcelCode} row={rows.find((r) => r.case_type === t)} allowedState={state} />
      ))}
    </div>
  );
}

/** C-17 — Chọn hình thức giao dịch (TransactionTypeSelect.dc.html). Màn này không tạo hồ sơ. */
export function TypeSelectPage() {
  const params = useSearchParams();
  const router = useRouter();
  const pathname = usePathname();
  const parcels = useMyParcels();
  const list = parcels.data?.data ?? [];
  const wanted = params.get("thua");
  const selected = list.find((p) => p.parcel_code === wanted) ?? list[0] ?? null;
  return (
    <div className="p-wide st-page">
      <nav className="crumbs" aria-label="Đường dẫn">
        <Link href="/ho-so">Hồ sơ của tôi</Link> / <span aria-current="page">Chọn hình thức giao dịch</span>
      </nav>
      <header className="p-head">
        <h1 className="c-page-title">Chọn hình thức giao dịch</h1>
        <p className="p-lead">
          Giai đoạn 1 của sàn nhận cả năm hình thức giao dịch quyền sử dụng đất. Mỗi hình thức có số bước, giấy tờ và cơ quan giải
          quyết khác nhau. Chọn đúng hình thức trước khi khai hồ sơ để không phải khai lại.
        </p>
      </header>
      <div className="p-grid">
        <div className="p-col">
          <section className="cd st-parcel" aria-labelledby="st-parcel-h">
            <h2 id="st-parcel-h" className="cc-h3">
              Thửa đất bạn chọn để giao dịch
            </h2>
            <CitizenBlock
              query={parcels}
              blockName="Thửa đất của tôi"
              forbiddenWhat="xem thửa đất"
              isEmpty={(d) => (d.data ?? []).length === 0}
              empty={{
                title: "Chưa có thửa đất nào đứng tên bạn",
                reason:
                  "Dữ liệu thửa đất lấy từ hệ thống đăng ký đất đai của thành phố. Xem mục Thửa đất của tôi để biết lý do và gửi yêu cầu đối chiếu.",
                action: (
                  <ButtonLink href="/thua-dat-cua-toi" size="sm">
                    Mở Thửa đất của tôi
                  </ButtonLink>
                ),
              }}
            >
              {() =>
                selected ? (
                  <div className="st-parcel__body">
                    <div className="st-parcel__head">
                      <span className="mono st-parcel__code">{selected.parcel_code}</span>
                      <Badge tone={tradeStatusView(selected.trade_status).tone}>{tradeStatusView(selected.trade_status).label}</Badge>
                      <MockNote />
                    </div>
                    <p className="cc-sub">{parcelLine(selected)}</p>
                    <SelectField
                      id="st-parcel-select"
                      label="Đổi thửa đất"
                      value={selected.parcel_code}
                      onChange={(e) => router.replace(`${pathname}?thua=${encodeURIComponent(e.target.value)}`)}
                      options={list.map((p) => ({
                        value: p.parcel_code,
                        label: `${p.parcel_code} — ${p.admin_unit?.name ?? ""} (${tradeStatusView(p.trade_status).label.toLowerCase()})`,
                      }))}
                    />
                  </div>
                ) : null
              }
            </CitizenBlock>
          </section>
          {selected ? <Cards key={selected.parcel_code} parcelCode={selected.parcel_code} /> : null}
          {list.length > 0 ? (
            <section className="cd st-sec" aria-labelledby="st-matrix-h">
              <h2 id="st-matrix-h" className="cc-h3">
                Ma trận tương thích giữa các hình thức trên cùng một thửa đất
              </h2>
              <p className="cc-sub">Một thửa đất được có nhiều hồ sơ mở cùng lúc, nhưng chỉ với những cặp hình thức tương thích.</p>
              <CompatibilityMatrix />
            </section>
          ) : null}
        </div>
        <Side parcels={list} selected={selected?.parcel_code ?? null} />
      </div>
    </div>
  );
}
