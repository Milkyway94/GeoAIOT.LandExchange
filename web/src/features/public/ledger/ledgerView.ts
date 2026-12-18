/**
 * Logic hiển thị của màn C-23 "Sổ cái minh bạch" (docs/07, docs/04 mục 3.13b).
 * Chỉ xử lý bộ bảy trường công khai của PublicLedgerAnchor; không có trường nội bộ hay PII.
 */

export interface LedgerQuery {
  blockNumber?: number;
  txHash?: string;
}

const BLOCK_NUMBER = /^\d+$/;
const TX_HASH = /^0x[0-9a-fA-F]{64}$/;

/**
 * URL gốc Blockscout đã bỏ khoảng trắng và dấu "/" cuối; rỗng hoặc không phải http(s) thì null
 * để không bao giờ render liên kết rỗng hay URL lỗi.
 */
export function explorerHomeUrl(baseUrl: string | undefined): string | null {
  if (!baseUrl) return null;
  const trimmed = baseUrl.trim().replace(/\/+$/, "");
  if (trimmed === "") return null;
  try {
    const parsed = new URL(trimmed);
    if (parsed.protocol !== "http:" && parsed.protocol !== "https:") return null;
  } catch {
    return null;
  }
  return trimmed;
}

/** URL giao dịch trên Blockscout: `${base}/tx/${txHash}`, hoặc null khi chưa cấu hình base. */
export function explorerTxUrl(baseUrl: string | undefined, txHash: string): string | null {
  const base = explorerHomeUrl(baseUrl);
  return base ? `${base}/tx/${txHash}` : null;
}

/** Rút gọn mã băm: 6 ký tự đầu, dấu lửng và 4 ký tự cuối; chuỗi ngắn giữ nguyên. */
export function shortHash(value: string): string {
  if (value.length <= 10) return value;
  return `${value.slice(0, 6)}…${value.slice(-4)}`;
}

/**
 * Đọc ô tìm của C-23: số nguyên không âm là số khối; hex 0x + đúng 64 chữ số hex là mã giao dịch.
 * Trả null khi rỗng hoặc không hợp lệ; nơi gọi tự phân biệt rỗng (bỏ lọc) với sai dạng (báo lỗi).
 */
export function parseLedgerQuery(raw: string): LedgerQuery | null {
  const value = raw.trim();
  if (value === "") return null;
  if (BLOCK_NUMBER.test(value)) {
    const blockNumber = Number(value);
    return Number.isSafeInteger(blockNumber) ? { blockNumber } : null;
  }
  if (TX_HASH.test(value)) return { txHash: value };
  return null;
}
