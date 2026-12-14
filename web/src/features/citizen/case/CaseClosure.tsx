import { ButtonLink } from "@/design";
import { formatDateTime } from "@/lib/format";
import { COMPLAINT_WINDOW_DAYS, type ClosureView } from "./caseDetailView";

/**
 * Khối hồ sơ đã dừng hoặc đóng. Từ chối (rejected) và trả lại (returned) là hai nghĩa vụ khác nhau:
 * từ chối có lý do mẫu, căn cứ pháp lý và quyền khiếu nại 30 ngày; trả lại là quá hạn bổ sung, nộp hồ sơ mới.
 */
export function CaseClosure({ view }: { view: ClosureView }) {
  if (view.kind === "rejected") {
    return (
      <section className="cd cc-alert cc-alert--err" aria-labelledby="cc-closure-title" data-closure="rejected">
        <h2 id="cc-closure-title" className="cc-alert__title">
          Hồ sơ bị từ chối
        </h2>
        <dl className="cc-kv">
          <div>
            <dt>Lý do từ chối</dt>
            <dd>{view.reasonName ?? "Chưa nhận được lý do từ cơ quan xử lý. Liên hệ cơ quan để nhận văn bản từ chối."}</dd>
          </div>
          <div>
            <dt>Căn cứ pháp lý</dt>
            <dd>{view.legalBasis ?? "—"}</dd>
          </div>
          <div>
            <dt>Thời điểm quyết định</dt>
            <dd className="tn">{formatDateTime(view.decidedAt)}</dd>
          </div>
          {view.appealDeadlineAt ? (
            <div>
              <dt>Hạn khiếu nại</dt>
              <dd className="tn">{formatDateTime(view.appealDeadlineAt)}</dd>
            </div>
          ) : null}
        </dl>
        <p className="cc-alert__text">
          Bạn có quyền khiếu nại quyết định từ chối trong <strong>{COMPLAINT_WINDOW_DAYS} ngày</strong> kể từ ngày nhận
          văn bản từ chối. Sàn không phán quyết khiếu nại; cơ quan có thẩm quyền giải quyết theo quy định.
        </p>
        <div className="cc-actions">
          <ButtonLink href="/phan-anh" size="sm">
            Gửi khiếu nại
          </ButtonLink>
        </div>
      </section>
    );
  }
  if (view.kind === "returned") {
    return (
      <section className="cd cc-alert cc-alert--warn" aria-labelledby="cc-closure-title" data-closure="returned">
        <h2 id="cc-closure-title" className="cc-alert__title">
          Hồ sơ bị trả lại vì quá hạn bổ sung
        </h2>
        <p className="cc-alert__text">
          {view.note ?? "Hồ sơ không được bổ sung trong thời hạn quy định."} Hồ sơ này không bị từ chối về nội dung,
          nhưng không xử lý tiếp được. Để tiếp tục giao dịch, bạn <strong>nộp một hồ sơ mới</strong> kèm đủ giấy tờ.
        </p>
        <p className="cc-alert__meta tn">Thời điểm trả lại: {formatDateTime(view.decidedAt)}</p>
        <div className="cc-actions">
          <ButtonLink href="/ho-so/chon-hinh-thuc" size="sm">
            Nộp hồ sơ mới
          </ButtonLink>
        </div>
      </section>
    );
  }
  if (view.kind === "suspended") {
    return (
      <section className="cd cc-alert cc-alert--warn" aria-labelledby="cc-closure-title">
        <h2 id="cc-closure-title" className="cc-alert__title">
          Hồ sơ đang tạm dừng
        </h2>
        <p className="cc-alert__text">
          {view.note ?? "Hồ sơ tạm dừng do tranh chấp, văn bản ngăn chặn hoặc dữ liệu thửa đất đang được đối chiếu."} Tiền
          đặt cọc (nếu có) giữ nguyên tại Kho bạc Nhà nước cho đến khi có kết quả.
        </p>
      </section>
    );
  }
  return (
    <section className="cd cc-alert" aria-labelledby="cc-closure-title">
      <h2 id="cc-closure-title" className="cc-alert__title">
        Bạn đã rút hồ sơ này
      </h2>
      <p className="cc-alert__meta tn">Thời điểm rút: {formatDateTime(view.decidedAt)}</p>
    </section>
  );
}
