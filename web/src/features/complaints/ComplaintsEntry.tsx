"use client";

import { useQuery } from "@tanstack/react-query";
import Link from "next/link";
import { api } from "@/api/client";
import { unwrap } from "@/api/errors";
import { useCan } from "@/features/admin/common/useCan";
import { formatInt } from "@/lib/format";

/**
 * Lối vào A-22 Xử lý phản ánh, kiến nghị, khiếu nại, tố cáo (/admin/phan-anh). Theo docs/07 A-22 (đề xuất của tài liệu,
 * task T4.C3; CẦN CHỐT: CC-236): màn không có mục trên thanh điều hướng, vào từ A-01 (số văn bản quá hạn trả lời) và
 * từ A-03 (hồ sơ có văn bản phản ánh, khiếu nại gắn với hồ sơ). Chỉ hiện với tài khoản có complaint.handle.
 */
export const ADMIN_COMPLAINTS_HREF = "/admin/phan-anh";

/** Số văn bản đang chờ trả lời mà hồ sơ có gắn; lọc theo hồ sơ trên trang đầu vì hợp đồng chưa có tham số case. */
const CASE_SCAN_PAGE_SIZE = 100;

/** A-01: dòng việc cần làm — số văn bản quá hạn trả lời trong phạm vi, kèm liên kết sang A-22. */
export function OverdueComplaintsEntry() {
  const can = useCan();
  const allowed = can("complaint.handle");
  const q = useQuery({
    queryKey: ["admin", "complaints", "overdue-count"],
    queryFn: () => unwrap(api.transaction.GET("/admin/complaints", { params: { query: { overdue: true, page: 1, page_size: 1 } } })),
    enabled: allowed,
  });
  if (!allowed) return null;
  const total = q.data?.meta?.total_items;
  let text = "Đang tải số văn bản quá hạn trả lời…";
  if (q.isError) text = "Không tải được số văn bản quá hạn trả lời.";
  else if (total !== undefined) text = total === 0 ? "Không có văn bản nào quá hạn trả lời." : `${formatInt(total)} văn bản quá hạn trả lời.`;
  return (
    <section className="cd a-block" aria-labelledby="a-kn-title">
      <div className="a-block__head">
        <h2 id="a-kn-title" className="sec">
          Phản ánh, kiến nghị, khiếu nại, tố cáo
        </h2>
        <Link href={ADMIN_COMPLAINTS_HREF} className="a-link">
          Mở danh sách xử lý
        </Link>
      </div>
      <p className={q.isError ? "a-block__body a-text-e" : "a-block__body tn"} role={q.isError ? "alert" : undefined}>
        {text}
      </p>
    </section>
  );
}

/** A-03: ghi chú khi hồ sơ có văn bản phản ánh, khiếu nại đang chờ trả lời, kèm liên kết sang A-22. */
export function CaseComplaintsNote({ caseCode }: { caseCode: string | undefined }) {
  const can = useCan();
  const allowed = can("complaint.handle") && Boolean(caseCode);
  const q = useQuery({
    queryKey: ["admin", "complaints", "open-for-case-scan"],
    queryFn: () =>
      unwrap(
        api.transaction.GET("/admin/complaints", {
          params: { query: { status: ["submitted", "processing"], page: 1, page_size: CASE_SCAN_PAGE_SIZE } },
        }),
      ),
    enabled: allowed,
  });
  if (!allowed) return null;
  const n = (q.data?.data ?? []).filter((c) => c.case_code === caseCode).length;
  if (n === 0) return null;
  return (
    <p className="a-hint">
      Hồ sơ có {formatInt(n)} văn bản phản ánh, khiếu nại đang chờ trả lời.{" "}
      <Link href={ADMIN_COMPLAINTS_HREF} className="a-link">
        Mở xử lý phản ánh, khiếu nại
      </Link>
    </p>
  );
}
