// SHA-256 của tệp tính ngay tại trình duyệt (Web Crypto), không gửi tệp đi. Dùng cho căn cứ đóng tranh chấp tiền cọc
// (QT-F17: document_sha256 hệ 16 chữ thường). Cách đưa chính tệp văn bản lên sàn: CC-202.

export function toHex(buf: ArrayBuffer): string {
  return Array.from(new Uint8Array(buf), (b) => b.toString(16).padStart(2, "0")).join("");
}

/** Đọc nội dung Blob thành ArrayBuffer; jsdom cũ không có Blob.arrayBuffer nên dùng FileReader dự phòng. */
function readBytes(blob: Blob): Promise<ArrayBuffer> {
  if (typeof blob.arrayBuffer === "function") return blob.arrayBuffer();
  return new Promise((resolve, reject) => {
    const r = new FileReader();
    r.onload = () => resolve(r.result as ArrayBuffer);
    r.onerror = () => reject(r.error ?? new Error("Không đọc được tệp."));
    r.readAsArrayBuffer(blob);
  });
}

export async function sha256Hex(blob: Blob): Promise<string> {
  const subtle = globalThis.crypto?.subtle;
  if (!subtle) throw new Error("Trình duyệt không hỗ trợ tính mã băm SHA-256.");
  return toHex(await subtle.digest("SHA-256", await readBytes(blob)));
}

export const SHA256_HEX = /^[0-9a-f]{64}$/;
