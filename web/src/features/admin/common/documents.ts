// Danh sách hồ sơ đính kèm ở A-03, A-04 (docs/07 A-04 "Danh sách hồ sơ đính kèm không có giấy tờ nhân thân").
// Giấy tờ nhân thân lấy từ VNeID (CLAUDE.md ràng buộc 8, BR-004): không hiển thị dòng, không cho tải chứng minh nhân
// dân, căn cước, hộ khẩu. Danh mục document_type không có loại này; lọc thêm ở giao diện phòng khi dữ liệu trả về sai
// (artboard OfficerVerify.dc.html có dòng "CMND_chu_so_huu.pdf" là lỗi artboard, P5-22).

const IDENTITY_PAPER = [
  /\bcmnd\b/i,
  /\bcccd\b/i,
  /can[\s_-]*cuoc/i,
  /căn[\s_-]*cước/i,
  /chung[\s_-]*minh[\s_-]*nhan[\s_-]*dan/i,
  /chứng[\s_-]*minh[\s_-]*nhân[\s_-]*dân/i,
  /ho[\s_-]*khau/i,
  /hộ[\s_-]*khẩu/i,
  /identity[\s_-]*card/i,
  /national[\s_-]*id/i,
];

/** Chuẩn hoá để `\b` nhận ra "CMND_chu_so_huu.pdf": coi `_`, `.` và `-` là ranh giới từ. */
function normalise(value: string): string {
  return value.replace(/[_.\-]/g, " ");
}

export interface DocumentLike {
  file_name?: string | null;
  document_type?: { code?: string | null; name?: string | null } | null;
}

/** Tệp là giấy tờ nhân thân (theo mã loại, tên loại hoặc tên tệp). */
export function isIdentityPaper(doc: DocumentLike): boolean {
  const fields = [doc.document_type?.code, doc.document_type?.name, doc.file_name].filter((x): x is string => Boolean(x));
  return fields.some((f) => IDENTITY_PAPER.some((re) => re.test(f) || re.test(normalise(f))));
}

/** Giấy tờ được phép hiển thị ở danh sách đính kèm của cán bộ. */
export function visibleCaseDocuments<T extends DocumentLike>(docs: readonly T[] | null | undefined): T[] {
  return (docs ?? []).filter((d) => !isIdentityPaper(d));
}
