"use client";

import { keepPreviousData, useQuery } from "@tanstack/react-query";
import { Check, Copy, ExternalLink, RefreshCw, Search, X } from "lucide-react";
import { useEffect, useRef, useState, type FormEvent } from "react";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import type { components } from "@/api/generated/blockchain-service";
import { MockNote } from "@/components/MockNote";
import { QueryBlock } from "@/components/QueryBlock";
import { Badge, Button, Pagination } from "@/design";
import { formatDateTime, formatInt } from "@/lib/format";
import { getRuntimeConfig } from "@/lib/runtimeConfig";
import { explorerHomeUrl, explorerTxUrl, parseLedgerQuery, shortHash, type LedgerQuery } from "./ledgerView";
import "./ledger.css";

type PublicLedgerAnchor = components["schemas"]["PublicLedgerAnchor"];

const PAGE_SIZE = 20;
const SUMMARY_STALE_MS = 60_000;
const QUERY_ERROR = 'Nhập số khối là số nguyên không âm hoặc mã giao dịch gồm "0x" và 64 chữ số hex.';

function fetchAnchors(applied: LedgerQuery | null, page: number) {
  return unwrap(
    api.blockchain.GET("/ledger/anchors", {
      params: {
        query: {
          page,
          page_size: PAGE_SIZE,
          ...(applied?.blockNumber !== undefined ? { block_number: applied.blockNumber } : {}),
          ...(applied?.txHash ? { tx_hash: applied.txHash } : {}),
        },
      },
    }),
  );
}

interface CopyButtonProps {
  value: string;
  label: string;
}

/** Chọn văn bản hiển thị cạnh nút để người dùng tự sao chép khi clipboard bị chặn. */
function selectVisibleText(host: HTMLElement, fallbackValue: string): HTMLTextAreaElement | null {
  const textEl = host.parentElement?.querySelector<HTMLElement>(".mono");
  // Chỉ chọn văn bản hiển thị khi nó đúng là toàn bộ giá trị; bảng đang hiện bản rút gọn nên không dùng.
  if (textEl && textEl.textContent?.trim() === fallbackValue.trim()) {
    const range = document.createRange();
    range.selectNodeContents(textEl);
    const selection = window.getSelection();
    selection?.removeAllRanges();
    selection?.addRange(range);
    return null;
  }
  const area = document.createElement("textarea");
  area.value = fallbackValue;
  area.setAttribute("readonly", "");
  area.className = "sr-only";
  document.body.appendChild(area);
  area.select();
  return area;
}

/** Nút sao chép mã: clipboard API, lỗi hoặc bị chặn thì chọn văn bản để người dùng tự sao chép. */
function CopyButton({ value, label }: CopyButtonProps) {
  const [copied, setCopied] = useState(false);

  useEffect(() => {
    if (!copied) return;
    const id = window.setTimeout(() => setCopied(false), 1500);
    return () => window.clearTimeout(id);
  }, [copied]);

  async function handleCopy(host: HTMLElement): Promise<void> {
    try {
      if (navigator.clipboard?.writeText) {
        await navigator.clipboard.writeText(value);
        setCopied(true);
        return;
      }
    } catch {
      // Trình duyệt chặn clipboard: chuyển sang chọn văn bản.
    }
    const area = selectVisibleText(host, value);
    try {
      if (document.execCommand?.("copy")) setCopied(true);
    } catch {
      // Không sao chép tự động được; văn bản đang được bôi đen để người dùng tự sao chép.
    } finally {
      area?.remove();
    }
  }

  return (
    <button
      type="button"
      className="lg-copy"
      onClick={(e) => {
        e.stopPropagation();
        void handleCopy(e.currentTarget);
      }}
      aria-label={`Sao chép ${label}`}
      title={copied ? "Đã sao chép" : `Sao chép ${label}`}
    >
      {copied ? <Check size={14} aria-hidden="true" /> : <Copy size={14} aria-hidden="true" />}
      <span className="sr-only" aria-live="polite">
        {copied ? "Đã sao chép" : ""}
      </span>
    </button>
  );
}

interface DetailDrawerProps {
  anchor: PublicLedgerAnchor;
  explorerBase: string;
  onClose: () => void;
}

/** Chi tiết một lô: đúng bộ bảy trường công khai, giờ Việt Nam, liên kết Blockscout và nút sao chép. */
function DetailDrawer({ anchor, explorerBase, onClose }: DetailDrawerProps) {
  const drawerRef = useRef<HTMLElement>(null);

  useEffect(() => {
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    drawerRef.current?.focus();
    return () => {
      if (previous?.isConnected) previous.focus();
    };
  }, [anchor]);

  useEffect(() => {
    function onKey(e: KeyboardEvent): void {
      if (e.key === "Escape") {
        onClose();
        return;
      }
      if (e.key !== "Tab" || !drawerRef.current) return;
      const focusable = Array.from(
        drawerRef.current.querySelectorAll<HTMLElement>(
          'a[href], button:not([disabled]), input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])',
        ),
      );
      const first = focusable[0];
      const last = focusable[focusable.length - 1];
      if (!first || !last) return;
      if (e.shiftKey && (document.activeElement === first || document.activeElement === drawerRef.current)) {
        e.preventDefault();
        last.focus();
      } else if (!e.shiftKey && document.activeElement === last) {
        e.preventDefault();
        first.focus();
      }
    }
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [onClose]);

  const txUrl = explorerTxUrl(explorerBase, anchor.tx_hash);
  return (
    <div className="lg-backdrop" role="presentation" onClick={onClose}>
      <aside
        ref={drawerRef}
        tabIndex={-1}
        className="lg-drawer"
        role="dialog"
        aria-modal="true"
        aria-labelledby="lg-detail-title"
        onClick={(e) => e.stopPropagation()}
      >
        <header className="lg-drawer__head">
          <div>
            <p className="lg-eyebrow">Lô đã ghi mốc</p>
            <h2 id="lg-detail-title" className="lg-drawer__title">
              Chi tiết lô khối {formatInt(anchor.block_number)}
            </h2>
          </div>
          <button type="button" className="lg-drawer__close" onClick={onClose} aria-label="Đóng chi tiết">
            <X size={18} aria-hidden="true" />
          </button>
        </header>

        <div className="lg-detail__chips">
          <Badge tone="ok">Đã xác nhận</Badge>
          <Badge tone="i">Mạng Besu</Badge>
        </div>

        <dl className="lg-detail">
          <div className="lg-detail__row lg-detail__row--wide">
            <dt className="lb">Mã giao dịch</dt>
            <dd className="vl lg-detail__hash">
              <span className="mono">{anchor.tx_hash}</span>
              <CopyButton value={anchor.tx_hash} label="mã giao dịch" />
            </dd>
          </div>
          <div className="lg-detail__row">
            <dt className="lb">Số khối</dt>
            <dd className="vl tn">#{formatInt(anchor.block_number)}</dd>
          </div>
          <div className="lg-detail__row">
            <dt className="lb">Số bản ghi</dt>
            <dd className="vl tn">{formatInt(anchor.event_count)}</dd>
          </div>
          <div className="lg-detail__row lg-detail__row--wide">
            <dt className="lb">Gốc Merkle</dt>
            <dd className="vl lg-detail__hash">
              <span className="mono">{anchor.merkle_root}</span>
              <CopyButton value={anchor.merkle_root} label="gốc Merkle" />
            </dd>
          </div>
          <div className="lg-detail__row">
            <dt className="lb">Chain ID</dt>
            <dd className="vl mono">{anchor.chain_id}</dd>
          </div>
          <div className="lg-detail__row">
            <dt className="lb">Thời điểm xác nhận</dt>
            <dd className="vl tn">
              <time dateTime={anchor.confirmed_at}>{formatDateTime(anchor.confirmed_at)}</time>
            </dd>
          </div>
          <div className="lg-detail__row">
            <dt className="lb">Mạng</dt>
            <dd className="vl mono">{anchor.network}</dd>
          </div>
        </dl>

        <p className="lg-detail__note">
          Bằng chứng kỹ thuật của lô đã xác nhận trên mạng Besu thử nghiệm; không phải giá trị pháp lý của giao dịch và
          không chứa nội dung hồ sơ hay thông tin cá nhân.
        </p>

        {txUrl ? (
          <div className="lg-detail__actions">
            <a className="btn btn--secondary" href={txUrl} target="_blank" rel="noopener noreferrer">
              Mở trên Blockscout
              <ExternalLink size={15} aria-hidden="true" />
            </a>
          </div>
        ) : null}
      </aside>
    </div>
  );
}

/** C-23 Sổ cái minh bạch (`/so-cai`): công khai, chỉ đọc lô Besu đã xác nhận theo bộ trường đã lọc. */
export function PublicLedgerPage() {
  const explorerBase = getRuntimeConfig().explorerBaseUrl;
  const explorerHome = explorerHomeUrl(explorerBase);
  const [draft, setDraft] = useState("");
  const [applied, setApplied] = useState<LedgerQuery | null>(null);
  const [queryError, setQueryError] = useState<string | null>(null);
  const [page, setPage] = useState(1);
  const [selected, setSelected] = useState<PublicLedgerAnchor | null>(null);

  const query = useQuery({
    queryKey: ["public-ledger", applied, page],
    queryFn: () => fetchAnchors(applied, page),
    placeholderData: keepPreviousData,
  });
  // Tóm tắt luôn là toàn sổ cái (không lọc, trang 1): ban đầu dùng chung cache với danh sách trang 1
  // nên không thêm yêu cầu; khi đang lọc hoặc ở trang sau thì đọc cache toàn sổ cái, tải lại nếu đã cũ.
  const summaryEnabled = applied !== null || page !== 1;
  const summaryQuery = useQuery({
    queryKey: ["public-ledger", null, 1],
    queryFn: () => fetchAnchors(null, 1),
    enabled: summaryEnabled,
    staleTime: SUMMARY_STALE_MS,
  });

  const meta = query.data?.meta;
  const summary = summaryQuery.data ?? (summaryEnabled ? undefined : query.data);
  const summaryLatest = summary?.data?.[0];
  const activeLabel =
    applied?.blockNumber !== undefined
      ? `số khối ${formatInt(applied.blockNumber)}`
      : applied?.txHash
        ? `mã giao dịch ${shortHash(applied.txHash)}`
        : null;

  function handleSubmit(e: FormEvent<HTMLFormElement>): void {
    e.preventDefault();
    const raw = draft.trim();
    if (raw === "") {
      setQueryError(null);
      setApplied(null);
      setPage(1);
      return;
    }
    const parsed = parseLedgerQuery(raw);
    if (!parsed) {
      setQueryError(QUERY_ERROR);
      return;
    }
    setQueryError(null);
    setApplied(parsed);
    setPage(1);
  }

  function clearSearch(): void {
    setDraft("");
    setQueryError(null);
    setApplied(null);
    setPage(1);
  }

  function changePage(next: number): void {
    setSelected(null);
    setPage(next);
  }

  function refresh(): void {
    void query.refetch();
    if (summaryEnabled) void summaryQuery.refetch();
  }

  return (
    <div className="p-narrow lg-page">
      <header className="p-head lg-head">
        <div>
          <h1 className="c-page-title">Sổ cái minh bạch</h1>
          <p className="p-lead">
            Bằng chứng kỹ thuật của các lô đã ghi mốc và xác nhận trên mạng Besu thử nghiệm: số khối, thời gian, mã giao
            dịch, gốc Merkle, số bản ghi và chain ID. Trang không hiển thị nội dung hồ sơ, thông tin cá nhân hay người
            thực hiện; kết quả tra cứu không phải giá trị pháp lý của giao dịch.
          </p>
        </div>
        <div className="lg-actions">
          <Button
            variant="secondary"
            icon={<RefreshCw size={15} aria-hidden="true" />}
            onClick={refresh}
            disabled={query.isFetching || summaryQuery.isFetching}
          >
            Làm mới
          </Button>
          {explorerHome ? (
            <a className="btn btn--secondary" href={explorerHome} target="_blank" rel="noopener noreferrer">
              Mở Blockscout
              <ExternalLink size={15} aria-hidden="true" />
            </a>
          ) : null}
        </div>
      </header>

      <section className="lg-stats" aria-label="Tổng hợp toàn sổ cái">
        <div className="cd lg-stat">
          <span className="lb">Số lô đã ghi</span>
          <strong className="lg-stat__value tn">{summary?.meta ? formatInt(summary.meta.total_items) : "—"}</strong>
        </div>
        <div className="cd lg-stat">
          <span className="lb">Lô gần nhất</span>
          <strong className="lg-stat__value tn">{summaryLatest ? formatInt(summaryLatest.block_number) : "—"}</strong>
        </div>
        <div className="cd lg-stat">
          <span className="lb">Thời điểm cập nhật</span>
          <strong className="lg-stat__value tn">
            {summaryLatest ? formatDateTime(summaryLatest.confirmed_at) : "—"}
          </strong>
        </div>
      </section>

      <form className="cd lg-search" role="search" onSubmit={handleSubmit} noValidate aria-label="Tìm lô sổ cái">
        <div className="field">
          <label className="field__label" htmlFor="lg-q">
            Mã giao dịch hoặc số khối
          </label>
          <div className="lg-search__row">
            <input
              id="lg-q"
              className="field__control mono"
              value={draft}
              onChange={(e) => {
                setDraft(e.target.value);
                if (queryError) setQueryError(null);
              }}
              placeholder="Ví dụ: 42 hoặc 0x…"
              autoComplete="off"
              spellCheck={false}
              aria-invalid={queryError ? true : undefined}
              aria-describedby={queryError ? "lg-q-err lg-q-hint" : "lg-q-hint"}
            />
            <Button type="submit" icon={<Search size={15} aria-hidden="true" />}>
              Tìm
            </Button>
          </div>
          <span id="lg-q-hint" className="field__hint">
            Số khối là số nguyên không âm; mã giao dịch gồm &quot;0x&quot; và 64 chữ số hex.
          </span>
          {queryError ? (
            <span id="lg-q-err" className="field__error" role="alert">
              {queryError}
            </span>
          ) : null}
        </div>
        {activeLabel ? (
          <p className="lg-filter" aria-live="polite">
            Đang lọc theo {activeLabel}.
            <button type="button" className="link-btn" onClick={clearSearch}>
              Xoá lọc
            </button>
          </p>
        ) : null}
      </form>

      <section className="cd lg-panel" aria-labelledby="lg-list-title">
        <div className="lg-panel__head">
          <h2 id="lg-list-title" className="sec">
            Các lô đã xác nhận trên Besu <MockNote />
          </h2>
          {meta ? <span className="lg-panel__count tn">{formatInt(meta.total_items)} lô</span> : null}
        </div>
        <QueryBlock
          query={query}
          blockName="Sổ cái minh bạch"
          isEmpty={(data) => (data.data ?? []).length === 0}
          empty={{
            title: "Chưa có bản ghi nào",
            reason:
              "Chưa có lô nào được xác nhận trên mạng Besu thử nghiệm. Quay lại sau khi có giao dịch được ghi mốc.",
          }}
        >
          {(data) => {
            const items = data.data ?? [];
            return (
              <>
                <div className="table-wrap">
                  <table className="table lg-table">
                    <caption className="sr-only">Danh sách lô đã xác nhận trên mạng Besu</caption>
                    <thead>
                      <tr>
                        <th scope="col">Khối</th>
                        <th scope="col">Thời gian</th>
                        <th scope="col">Mã giao dịch</th>
                        <th scope="col">Gốc Merkle</th>
                        <th scope="col" className="num">
                          Số bản ghi
                        </th>
                        {explorerHome ? <th scope="col">Blockscout</th> : null}
                      </tr>
                    </thead>
                    <tbody>
                      {items.map((row) => {
                        const txUrl = explorerTxUrl(explorerBase, row.tx_hash);
                        return (
                          <tr key={row.tx_hash} className="tr lg-row" onClick={() => setSelected(row)}>
                            <td className="tn" data-label="Khối">
                              <button
                                type="button"
                                className="link-btn tn"
                                onClick={(e) => {
                                  e.stopPropagation();
                                  setSelected(row);
                                }}
                                aria-label={`Xem chi tiết lô khối ${row.block_number}`}
                              >
                                #{formatInt(row.block_number)}
                              </button>
                            </td>
                            <td className="tn" data-label="Thời gian">
                              {formatDateTime(row.confirmed_at)}
                            </td>
                            <td data-label="Mã giao dịch">
                              <span className="lg-hash">
                                <span className="mono" title={row.tx_hash}>
                                  {shortHash(row.tx_hash)}
                                </span>
                                <CopyButton value={row.tx_hash} label="mã giao dịch" />
                              </span>
                            </td>
                            <td data-label="Gốc Merkle">
                              <span className="lg-hash">
                                <span className="mono" title={row.merkle_root}>
                                  {shortHash(row.merkle_root)}
                                </span>
                                <CopyButton value={row.merkle_root} label="gốc Merkle" />
                              </span>
                            </td>
                            <td className="num tn" data-label="Số bản ghi">
                              {formatInt(row.event_count)}
                            </td>
                            {explorerHome ? (
                              <td data-label="Blockscout">
                                {txUrl ? (
                                  <a
                                    className="lg-ext-link"
                                    href={txUrl}
                                    target="_blank"
                                    rel="noopener noreferrer"
                                    onClick={(e) => e.stopPropagation()}
                                    aria-label={`Mở giao dịch khối ${row.block_number} trên Blockscout`}
                                  >
                                    Blockscout
                                    <ExternalLink size={13} aria-hidden="true" />
                                  </a>
                                ) : null}
                              </td>
                            ) : null}
                          </tr>
                        );
                      })}
                    </tbody>
                  </table>
                </div>
                <div className="lg-panel__foot">
                  <span className="table__foot lg-panel__summary tn">
                    Hiển thị {formatInt(items.length)} / {formatInt(data.meta?.total_items ?? items.length)} lô
                  </span>
                  <Pagination
                    page={page}
                    totalPages={data.meta?.total_pages ?? 0}
                    onChange={changePage}
                    label="Phân trang sổ cái"
                  />
                </div>
              </>
            );
          }}
        </QueryBlock>
      </section>

      {selected ? (
        <DetailDrawer anchor={selected} explorerBase={explorerBase} onClose={() => setSelected(null)} />
      ) : null}
    </div>
  );
}
