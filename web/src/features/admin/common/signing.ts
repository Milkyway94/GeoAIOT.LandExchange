// Bước ký số cá nhân của hộp thoại UI-11. Duyệt, từ chối, sửa dữ liệu pháp lý, gỡ chặn bắt buộc có
// chữ ký số; không chấp nhận xác nhận bằng mật khẩu (QT-AC7).
//
// CẦN CHỐT: T2.9-SIGNER (docs/05 mục 5.16) — hình thức ký (USB token tại máy cán bộ hay ký từ xa qua
// CA) và đường lấy signature_id, certificate_serial chưa có trong hợp đồng contracts/openapi. Tới khi
// chốt: chạy với MSW dùng bộ ký giả lập trong src/mocks; bản triển khai thật báo chưa cấu hình và
// không đổi trạng thái hồ sơ (hộp thoại giữ nguyên nội dung cán bộ đã nhập).
import type { Signature } from "./decisions";
import { isMockingEnabled } from "@/lib/env";

export class SigningError extends Error {
  constructor(message: string) {
    super(message);
    this.name = "SigningError";
  }
}

export async function signDecision(summary: string): Promise<Signature> {
  if (!isMockingEnabled()) {
    throw new SigningError(
      "Chưa cấu hình phương thức ký số cá nhân cho cổng quản trị. Hồ sơ chưa thay đổi trạng thái; liên hệ quản trị hệ thống.",
    );
  }
  const { mockSign } = await import("@/mocks/fixtures-admin");
  return mockSign(summary);
}
