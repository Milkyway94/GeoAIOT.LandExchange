"use client";

import { CircleAlert, CircleCheck, Smartphone } from "lucide-react";
import { useEffect, useState, type ReactNode } from "react";
import { errorMessage } from "@/api/errors";
import { formatCountdown, isSigningError, secondsLeft, signingFailureText, type SigningAudience } from "./remoteSigning";
import type { SigningState } from "./useRemoteSigning";
import "./signing.css";

/** Đếm ngược theo expires_at, cập nhật mỗi giây khi còn chờ. */
function useSecondsLeft(expiresAt: string | undefined, active: boolean): number | null {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    if (!active) return undefined;
    setNow(Date.now());
    const t = setInterval(() => setNow(Date.now()), 1000);
    return () => clearInterval(t);
  }, [active, expiresAt]);
  return expiresAt ? secondsLeft(expiresAt, now) : null;
}

interface SigningPanelProps {
  state: SigningState;
  audience: SigningAudience;
  /** Đã có chữ ký, thao tác nghiệp vụ đang gửi. */
  sending?: boolean;
  /** Hướng dẫn thêm khi chưa có chứng thư (ví dụ nộp tại quầy ở cổng công dân). */
  notRegisteredHint?: ReactNode;
}

/**
 * Bước ký số của UI-11 (docs/07 mục 7, QT-SR9): chờ xác nhận trên ứng dụng ký số kèm thời gian còn lại, đã ký,
 * hoặc lỗi ký. Không hiển thị mã băm, số định danh hay mã chữ ký.
 */
export function SigningPanel({ state, audience, sending, notRegisteredHint }: SigningPanelProps) {
  const pending = state.phase === "pending" || state.phase === "creating";
  const left = useSecondsLeft(state.request?.expires_at, state.phase === "pending");
  if (state.phase === "idle") return null;

  if (pending) {
    return (
      <div className="sg sg--wait" role="status" aria-live="polite">
        <Smartphone size={18} aria-hidden="true" className="sg__icon" />
        <div className="sg__body">
          <p className="sg__title">{state.phase === "creating" ? "Đang gửi yêu cầu ký tới nhà cung cấp dịch vụ ký số…" : "Đang chờ xác nhận trên ứng dụng ký số"}</p>
          {state.phase === "pending" ? (
            <>
              <p className="sg__text">
                Mở ứng dụng ký số trên điện thoại và xác nhận yêu cầu
                {state.request?.display_text ? (
                  <>
                    {" "}
                    “<span className="sg__what">{state.request.display_text}</span>”
                  </>
                ) : null}
                .
              </p>
              {left !== null ? (
                <p className="sg__timer">
                  Thời gian còn lại <span className="tn sg__count">{formatCountdown(left)}</span>
                </p>
              ) : null}
            </>
          ) : null}
        </div>
      </div>
    );
  }

  if (state.phase === "signed") {
    return (
      <div className="sg sg--ok" role="status" aria-live="polite">
        <CircleCheck size={18} aria-hidden="true" className="sg__icon" />
        <div className="sg__body">
          <p className="sg__title">Đã ký trên ứng dụng ký số</p>
          <p className="sg__text">{sending ? "Đang gửi kèm chữ ký số, hệ thống kiểm chữ ký trước khi ghi…" : "Chữ ký số đã được nhà cung cấp xác nhận."}</p>
        </div>
      </div>
    );
  }

  const err = state.error;
  const kind = isSigningError(err) ? err.kind : null;
  const text = kind ? signingFailureText(kind, audience) : errorMessage(err);
  return (
    <div className="sg sg--err" role="alert">
      <CircleAlert size={18} aria-hidden="true" className="sg__icon" />
      <div className="sg__body">
        <p className="sg__title">{kind === "not_registered" ? "Chưa có chứng thư số để ký" : "Chưa ký được"}</p>
        <p className="sg__text">{text}</p>
        {kind === "not_registered" && notRegisteredHint ? <div className="sg__text">{notRegisteredHint}</div> : null}
        <p className="sg__keep">Dữ liệu đã nhập được giữ nguyên.</p>
      </div>
    </div>
  );
}
