"use client";

import { useQuery } from "@tanstack/react-query";
import { CircleAlert, CircleCheck, Clock, Search, ShieldAlert } from "lucide-react";
import Link from "next/link";
import { usePathname, useRouter, useSearchParams } from "next/navigation";
import { type FormEvent, useState } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { MockNote } from "@/components/MockNote";
import { Button, ErrorState, LoadingState } from "@/design";
import { formatDateTime } from "@/lib/format";
import { EVENT_CATEGORY_LABEL, isCodeFormat, maskCode, normalizeCode, verifyOutcome } from "./verifyView";

const RESULT_HEAD = {
  verified: { icon: CircleCheck, title: "Mã xác minh hợp lệ", cls: "vc-result--ok" },
  mismatch: { icon: ShieldAlert, title: "Phát hiện sai lệch dữ liệu", cls: "vc-result--err" },
  pending: { icon: Clock, title: "Mã hợp lệ, đang chờ ghi mốc", cls: "vc-result--warn" },
} as const;

function Result({ code }: { code: string }) {
  const q = useQuery({
    queryKey: ["verification-code", code],
    queryFn: () =>
      unwrap(api.blockchain.GET("/verification-codes/{verification_code}", { params: { path: { verification_code: code } } })),
  });
  if (q.isPending) return <LoadingState label="Đang tra cứu mã xác minh" />;
  if (q.isError) {
    return (
      <ErrorState
        blockName="Tra cứu mã xác minh"
        message="Chưa tra cứu được lúc này. Kết quả này không có nghĩa là mã sai; hãy thử lại sau ít phút."
        onRetry={() => void q.refetch()}
      />
    );
  }
  const r = q.data.data;
  const outcome = verifyOutcome(r);
  if (outcome === "not_found") {
    return (
      <section className="cd vc-result vc-result--muted" aria-live="polite" aria-labelledby="vc-res">
        <h2 id="vc-res" className="vc-result__title">
          <CircleAlert size={18} aria-hidden="true" /> Không tìm thấy mã <span className="mono">{maskCode(code)}</span>
        </h2>
        <p className="cc-sub">Có thể do một trong các nguyên nhân sau:</p>
        <ul className="vc-causes">
          <li>Mã nhập chưa đúng — kiểm tra lại từng ký tự, phân biệt chữ hoa và chữ thường.</li>
          <li>Mốc mới được tạo và chưa sẵn sàng để tra cứu — thử lại sau.</li>
          <li>Mã không thuộc loại được phép tra cứu công khai.</li>
        </ul>
      </section>
    );
  }
  const head = RESULT_HEAD[outcome];
  const Icon = head.icon;
  return (
    <section className={`cd vc-result ${head.cls}`} aria-live="polite" aria-labelledby="vc-res" data-outcome={outcome}>
      <h2 id="vc-res" className="vc-result__title">
        <Icon size={18} aria-hidden="true" /> {head.title} <MockNote />
      </h2>
      {outcome === "mismatch" ? (
        <p className="vc-result__msg">
          Dữ liệu hiện tại không khớp với mốc đã ghi. Không dựa vào bản giấy tờ bạn đang cầm để giao dịch; liên hệ chi nhánh
          Văn phòng Đăng ký đất đai để được kiểm tra.
        </p>
      ) : null}
      {outcome === "pending" ? (
        <p className="vc-result__msg">Bản ghi đã có nhưng chưa ghi mốc xong. Thử tra cứu lại sau.</p>
      ) : null}
      <dl className="vc-fields">
        <div>
          <dt className="lb">Kết quả</dt>
          <dd className="vl">{r.is_valid ? "Mã có tồn tại" : "Không tìm thấy"}</dd>
        </div>
        <div>
          <dt className="lb">Thời điểm ghi mốc</dt>
          <dd className="vl tn">{r.anchored_at ? formatDateTime(r.anchored_at) : "Chưa ghi mốc"}</dd>
        </div>
        <div>
          <dt className="lb">Loại sự kiện</dt>
          <dd className="vl">{r.event_category ? EVENT_CATEGORY_LABEL[r.event_category] : "—"}</dd>
        </div>
        <div>
          <dt className="lb">Trạng thái toàn vẹn</dt>
          <dd className="vl">
            {r.integrity_status === "confirmed" ? "Khớp" : r.integrity_status === "failed" ? "Sai lệch" : "Đang chờ ghi mốc"}
          </dd>
        </div>
      </dl>
      {outcome === "verified" ? (
        <p className="vc-note">
          Kết quả chỉ cho biết bản ghi gắn với mã này chưa bị thay đổi kể từ lúc ghi mốc. Nó không chứng minh giao dịch đã
          hoàn tất hay hợp đồng có hiệu lực; muốn biết tình trạng pháp lý của thửa đất, liên hệ chi nhánh Văn phòng Đăng ký
          đất đai.
        </p>
      ) : null}
    </section>
  );
}

/** C-21 — Tra cứu mã xác minh (VerifyCode.dc.html). Công khai, không đăng nhập; chỉ hiển thị bốn trường của hợp đồng. */
export function VerifyCodePage() {
  const router = useRouter();
  const pathname = usePathname();
  const params = useSearchParams();
  const current = params.get("ma") ?? "";
  const [value, setValue] = useState(current);
  const [error, setError] = useState<string | null>(null);

  function onSubmit(e: FormEvent) {
    e.preventDefault();
    const code = normalizeCode(value);
    if (code === "") {
      setError("Nhập mã xác minh in trên giấy tờ hoặc nhận trong thông báo.");
      return;
    }
    if (!isCodeFormat(code)) {
      setError("Mã xác minh gồm 22 đến 64 ký tự chữ, số, dấu gạch nối hoặc gạch dưới. Kiểm tra lại mã đã nhập.");
      return;
    }
    setError(null);
    router.replace(`${pathname}?ma=${encodeURIComponent(code)}`);
  }

  const active = current !== "" && isCodeFormat(current) ? current : null;
  return (
    <div className="p-narrow vc-page">
      <header className="p-head">
        <h1 className="c-page-title">Tra cứu mã xác minh</h1>
        <p className="p-lead">
          Nhập mã xác minh in trên văn bản do Sàn phát hành để kiểm tra bản ghi đó có được ghi mốc và còn nguyên vẹn hay
          không. Không cần đăng nhập. Các lô ghi mốc công khai xem tại{" "}
          <Link href="/so-cai" className="cc-link">
            Sổ cái minh bạch →
          </Link>
        </p>
      </header>
      <form className="cd vc-form" onSubmit={onSubmit} noValidate role="search" aria-label="Tra cứu mã xác minh">
        <div className="field">
          <label className="field__label" htmlFor="vc-code">
            Mã xác minh
          </label>
          <div className="vc-form__row">
            <input
              id="vc-code"
              className="field__control mono"
              value={value}
              onChange={(e) => setValue(e.target.value)}
              autoComplete="off"
              spellCheck={false}
              aria-invalid={error ? true : undefined}
              aria-describedby={error ? "vc-code-error vc-code-hint" : "vc-code-hint"}
            />
            <Button type="submit" icon={<Search size={15} aria-hidden="true" />}>
              Tra cứu
            </Button>
          </div>
          <span id="vc-code-hint" className="field__hint">
            Mã gồm 22 đến 64 ký tự, phân biệt chữ hoa và chữ thường.
          </span>
          {error ? (
            <span id="vc-code-error" className="field__error" role="alert">
              {error}
            </span>
          ) : null}
        </div>
      </form>
      {active ? (
        <Result code={active} />
      ) : (
        <section className="cd vc-guide" aria-labelledby="vc-guide">
          <h2 id="vc-guide" className="cc-h3">
            Kết quả tra cứu cho biết gì
          </h2>
          <ul className="vc-causes">
            <li>Mã có tồn tại hay không.</li>
            <li>Thời điểm bản ghi được ghi mốc.</li>
            <li>Loại sự kiện ở mức danh mục (ví dụ: quyết định xử lý hồ sơ).</li>
            <li>Bản ghi còn nguyên vẹn hay đã có sai lệch.</li>
          </ul>
          <p className="cc-sub">
            Để bảo vệ thông tin cá nhân, kết quả không hiển thị mã hồ sơ, tên các bên, giá giao dịch hay nội dung quyết định.
          </p>
        </section>
      )}
    </div>
  );
}
