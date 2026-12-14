// Bước ký số cá nhân của hộp thoại UI-11 (A-03..A-07). Duyệt, từ chối, sửa dữ liệu pháp lý, gỡ chặn bắt buộc có
// chữ ký số; không chấp nhận xác nhận bằng mật khẩu (QT-AC7).
//
// Từ task T2.13d: ký từ xa qua /admin/signing-requests (docs/04 mục 3.6a, QT-SR9; đề xuất mặc định đang áp,
// CẦN CHỐT: CC-169, CC-176). Không có bộ ký giả trong mã sản phẩm: chạy với MSW thì MSW đóng vai nhà cung cấp.
import { buildSignedObject, type Signature } from "@/features/signing/remoteSigning";
import { officerSigningTransport } from "@/features/signing/transport";
import { useRemoteSigning, type RemoteSigning } from "@/features/signing/useRemoteSigning";

export interface OfficerAction<B extends Record<string, unknown>> {
  /** Mã thao tác theo QT-SIG1, ví dụ case.reject, restriction.release. */
  actionCode: string;
  // Đối tượng được ký theo docs/09 mục 9.4a (T3.C2): transaction_case cho thao tác trên hồ sơ; escrow_deposit (id khoản cọc
  // của đường dẫn) cho escrow.dispute_close (target_version là If-Match) và escrow.movement_record (target_version null).
  targetType: "transaction_case" | "parcel_restriction" | "escrow_deposit";
  targetId: string;
  /** Giá trị If-Match gửi kèm thao tác; null khi thao tác không dùng khoá lạc quan. */
  ifMatch: string | null;
  /** Thân yêu cầu nghiệp vụ chưa có khối signature. */
  body: B;
  /** Câu hiện trên ứng dụng ký số, ví dụ "Từ chối hồ sơ CT-...". Không chứa họ tên, số định danh. */
  displayText: string;
}

/** Hook ký của cán bộ. */
export function useOfficerSigning(): RemoteSigning {
  return useRemoteSigning(officerSigningTransport);
}

/**
 * Ký đúng đối tượng của thao tác rồi trả thân gửi đi: đúng `body` đã ký cộng khối `signature`
 * (gửi khác thân đã ký thì máy chủ trả digest_mismatch).
 */
export async function signOfficerAction<B extends Record<string, unknown>>(
  signing: RemoteSigning,
  action: OfficerAction<B>,
): Promise<B & { signature: Signature }> {
  const signed = buildSignedObject({
    actionCode: action.actionCode,
    targetType: action.targetType,
    targetId: action.targetId,
    ifMatch: action.ifMatch,
    body: action.body,
  });
  const signature = await signing.sign({ signed_object: signed, display_text: action.displayText.slice(0, 200) });
  return { ...(signed.body as B), signature };
}
