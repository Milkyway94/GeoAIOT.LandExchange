"use client";

import { useCallback, useEffect, useRef, useState } from "react";
import { runRemoteSigning, SigningError, type Signature, type SigningRequest, type SigningRequestInput, type SigningTransport } from "./remoteSigning";

export type SigningPhase = "idle" | "creating" | "pending" | "signed" | "failed";

export interface SigningState {
  phase: SigningPhase;
  request: SigningRequest | null;
  error: unknown;
}

const IDLE: SigningState = { phase: "idle", request: null, error: null };

export interface RemoteSigning {
  state: SigningState;
  /** Tạo yêu cầu ký mới và chờ tới khi có chữ ký; lỗi ném ra để thao tác gọi không được gửi. */
  sign: (input: SigningRequestInput) => Promise<Signature>;
  /** Dừng chờ xác nhận (không huỷ yêu cầu ở máy chủ; yêu cầu tự hết hạn). */
  cancel: () => void;
  reset: () => void;
}

/** Trạng thái bước ký của UI-11 và bước 5 cổng công dân. Rời màn thì dừng thăm dò. */
export function useRemoteSigning(transport: SigningTransport): RemoteSigning {
  const [state, setState] = useState<SigningState>(IDLE);
  const ctrl = useRef<AbortController | null>(null);

  useEffect(() => () => ctrl.current?.abort(), []);

  const sign = useCallback(
    async (input: SigningRequestInput) => {
      ctrl.current?.abort();
      const c = new AbortController();
      ctrl.current = c;
      setState({ phase: "creating", request: null, error: null });
      try {
        const signature = await runRemoteSigning(transport, input, {
          signal: c.signal,
          onUpdate: (r) => {
            if (!c.signal.aborted) setState({ phase: r.status === "pending" ? "pending" : "creating", request: r, error: null });
          },
        });
        setState((s) => ({ phase: "signed", request: s.request, error: null }));
        return signature;
      } catch (e) {
        const req = e instanceof SigningError ? e.request : undefined;
        setState((s) => ({ phase: "failed", request: req ?? s.request, error: e }));
        throw e;
      }
    },
    [transport],
  );

  const cancel = useCallback(() => ctrl.current?.abort(), []);
  const reset = useCallback(() => {
    ctrl.current?.abort();
    setState(IDLE);
  }, []);

  return { state, sign, cancel, reset };
}
